using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>What became of a decision of the approver about a correction (<see cref="ApplyCorrectionApprovalCommand"/>).</summary>
internal enum CorrectionApprovalOutcome
{
    /// <summary>The correction took the step of RN-187 the decision asks for.</summary>
    Applied,

    /// <summary>The correction does not exist in the tenant, or no longer waits for approval (a new request or a proposal of HR replaced it meanwhile).</summary>
    NotPending,

    /// <summary>
    /// The decision no longer fits the record: an added punch whose worker had no labour relation in force at its time any more, or a counterproposal that
    /// no longer changes the value in force or whose reason was suppressed.
    /// </summary>
    NotApplicable,

    /// <summary>The person who decided is the worker of the correction (RN-201): Requests never lets them, so it is a fault, not a decision.</summary>
    ConflictOfInterest,
}

/// <summary>
/// The decision of the approver of a request of the worker, as Requests published it (<see cref="ApprovalDecidedV1"/>; ADR-020; BLK-F1-019 part 19h-3b).
/// </summary>
/// <param name="StepId">The step of <c>req.ApprovalStep</c> that was decided.</param>
/// <param name="CorrectionId">The correction it decided.</param>
/// <param name="Decision">Approved or rejected.</param>
/// <param name="DecisionPayloadJson">The <c>changes</c> of an approval (<c>{"proposed":{…}}</c>, a counterproposal); null for none.</param>
/// <param name="DecidedBy">The person who decided.</param>
/// <param name="DecidedByEmployee">Their employee record, as Requests read it when the step was decided; null for a person without one.</param>
/// <param name="DecidedAt">When the step was decided.</param>
internal sealed record ApplyCorrectionApprovalCommand(
    Guid StepId,
    Guid CorrectionId,
    ApprovalDecision Decision,
    string? DecisionPayloadJson,
    UserId DecidedBy,
    EmployeeId? DecidedByEmployee,
    Instant DecidedAt) : ICommand<CorrectionApprovalOutcome>;

/// <summary>
/// Takes <see cref="ApprovalDecidedV1"/> of a correction (ADR-020: "el módulo dueño aplica el resultado a su agregado") and applies it with
/// <see cref="ApplyCorrectionApprovalCommand"/>, whose effect commits with the delivery. The decisions of other subjects belong to their own modules.
/// </summary>
/// <remarks>
/// A decision that cannot be applied any more (<see cref="CorrectionApprovalOutcome"/>) is logged and dropped instead of retried forever: the correction stays
/// as it is, and the worker or HR can replace it. A decision outside the port (an enumeration of a newer sender) is dropped as well. The logs carry only the
/// reason, never the correction or the worker (SEC-047). A busy worker (<see cref="RecordPunchHandler.PunchBusy"/>) fails the delivery, which is retried.
/// <c>SUPUESTO:</c> a decision that is not final (a level before the last one, BLK-F2-004) changes nothing yet; with one level every decision is final.
/// </remarks>
internal sealed partial class ApprovalDecidedConsumer(IDispatcher dispatcher, ILogger<ApprovalDecidedConsumer> logger)
    : IIntegrationEventConsumer<ApprovalDecidedV1>
{
    public async Task HandleAsync(ApprovalDecidedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (integrationEvent.SubjectType != ApprovalSubjectType.PunchCorrection || !integrationEvent.Final)
        {
            return;
        }

        if (!Enum.IsDefined(integrationEvent.Decision))
        {
            LogDropped(logger, CorrectionApprovalDrop.OutsideThePort);
            return;
        }

        var result = await dispatcher.Send(
                new ApplyCorrectionApprovalCommand(
                    integrationEvent.StepId,
                    integrationEvent.SubjectId,
                    integrationEvent.Decision,
                    integrationEvent.DecisionPayloadJson,
                    integrationEvent.DecidedByUserId,
                    integrationEvent.DecidedByEmployeeId,
                    integrationEvent.DecidedAt),
                cancellationToken)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"The decision was not applied ({result.Error!.Code}); the delivery is retried.");
        }

        var drop = result.Value switch
        {
            CorrectionApprovalOutcome.Applied => (CorrectionApprovalDrop?)null,
            CorrectionApprovalOutcome.NotPending => CorrectionApprovalDrop.NotPending,
            CorrectionApprovalOutcome.NotApplicable => CorrectionApprovalDrop.NotApplicable,
            _ => CorrectionApprovalDrop.ConflictOfInterest,
        };
        if (drop is { } reason)
        {
            LogDropped(logger, reason);
        }
    }

    [LoggerMessage(EventId = 1903, Level = LogLevel.Warning, Message = "An ApprovalDecidedV1 of a correction was dropped: {Reason}.")]
    private static partial void LogDropped(ILogger logger, CorrectionApprovalDrop reason);

    /// <summary>Why a decision was dropped; an enumeration, so the log can never carry anything else (SEC-047).</summary>
    internal enum CorrectionApprovalDrop
    {
        /// <summary>A decision of a newer sender, outside the port.</summary>
        OutsideThePort,

        /// <summary><see cref="CorrectionApprovalOutcome.NotPending"/>.</summary>
        NotPending,

        /// <summary><see cref="CorrectionApprovalOutcome.NotApplicable"/>.</summary>
        NotApplicable,

        /// <summary><see cref="CorrectionApprovalOutcome.ConflictOfInterest"/>.</summary>
        ConflictOfInterest,
    }
}

/// <summary>
/// Applies the decision of the approver to the request of the worker (RN-187 from <c>PendingApproval</c>; RN-161, RN-200; ADR-020), in the transaction of
/// the delivery and with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>), as the event <c>ApprovedAsIs</c>, <c>Rejected</c> or
/// <c>ApprovedWithChanges</c> of the part <c>Approver</c>, by the person who decided, with its entry <c>CorrectionResponded</c> in the chain of the worker:
/// <list type="bullet">
/// <item><b>Approved as it was:</b> the correction is agreed and applied as an acceptance of the worker (<see cref="CorrectionApplier"/>, RN-162): the value
/// in force of the punch, the change of status of an invalidation or the punch of an <c>AddPunch</c>, and the recalculation of its days.</item>
/// <item><b>Rejected:</b> the correction is <c>Rejected</c> and frees the punch; nothing changes the value in force (RN-165).</item>
/// <item><b>Approved with changes:</b> the request is <c>Withdrawn</c> and a counterproposal linked to it (<c>ParentCorrectionId</c>) waits for the worker
/// (<c>PendingEmployee</c>, event <c>CounterProposed</c>), with its own time to answer (RN-163) and the punch held for it (RN-160).</item>
/// </list>
/// Then <see cref="CorrectionRespondedV1"/> (and, for the counterproposal, <see cref="CorrectionProposedV1"/>), and the entries of the audit log, last, with
/// the step in their scope.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent by the status of the correction: a step decides one correction once, so a correction that no longer waits for approval (decided already,
/// or replaced by a new request after the decision) is left as it is (<see cref="CorrectionApprovalOutcome.NotPending"/>). Everything a decision needs is
/// read before anything is written, so a decision that no longer fits leaves nothing behind (<see cref="CorrectionApprovalOutcome.NotApplicable"/>).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the step is chained when TimeTracking applies it: its trusted time is the clock of this transaction, seconds after the one of the step
/// (<c>req.ApprovalStep.DecidedAtUtc</c>, ADR-020: eventually consistent), so the events of the correction and the entries of the chain keep their order.
/// The comment of the decision stays with its step (<c>req.RequestNote</c>, part 19h-3a): the event has no note and its entry no
/// <c>noteCommitment</c>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a counterproposal is a proposal of the employer: of origin <c>Manager</c> when the person who decided was the direct manager of the
/// worker when the step was decided (<see cref="ApprovalDecidedV1.DecidedByEmployeeId"/>, read by Requests, since the worker host does not read the
/// identities of the tenant), and <c>Hr</c> otherwise (only HR of the scope or the manager assigned decides, part 19h-3a). Its proposer is that person; its reason is the
/// one of the request (its code and its text, in a note of its own written by the same author), since the comment of the approver stays in Requests. Its
/// sequence was simulated when the step was decided (<see cref="CorrectionApprovalValidator"/>) and is not simulated again, as an acceptance does not
/// simulate it (part 19e-1): the worker accepts or rejects it.
/// </para>
/// </remarks>
internal sealed class ApplyCorrectionApprovalHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    ISchedulingQueries scheduling,
    IIntegrityLedger ledger,
    ICanonicalJson canonical,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<ApplyCorrectionApprovalCommand, CorrectionApprovalOutcome>
{
    /// <summary>The action of 06 ENT-AuditEntry for a request approved as it was.</summary>
    public const string ApprovedAsIsAction = "CorrectionApprovedAsIs";

    /// <summary>The action of 06 ENT-AuditEntry for a request approved with changes (withdrawn for its counterproposal).</summary>
    public const string ApprovedWithChangesAction = "CorrectionApprovedWithChanges";

    public async Task<Result<CorrectionApprovalOutcome>> Handle(ApplyCorrectionApprovalCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var worker = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.Id == command.CorrectionId)
            .Select(static row => (EmployeeId?)row.EmployeeId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (worker is not { } employee)
        {
            return CorrectionApprovalOutcome.NotPending;
        }

        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var correction = await context.PunchCorrections.SingleAsync(row => row.Id == command.CorrectionId, cancellationToken).ConfigureAwait(false);
        var action = command.Decision switch
        {
            ApprovalDecision.Approved when command.DecisionPayloadJson is null => CorrectionAction.ApproveAsIs,
            ApprovalDecision.Approved => CorrectionAction.ApproveWithChanges,
            ApprovalDecision.Rejected => CorrectionAction.RejectRequest,
            _ => throw new ArgumentOutOfRangeException(nameof(command), command.Decision, "A decision of the port."),
        };
        var decider = command.DecidedByEmployee;
        var actors = CorrectionActors.Approver | (decider == employee ? CorrectionActors.AffectedEmployee : CorrectionActors.None);
        var decision = CorrectionMachine.Decide(
            Enum.Parse<CorrectionStatus>(correction.Status), Enum.Parse<CorrectionOrigin>(correction.Origin), action, actors);
        if (decision.Transition is not { } row)
        {
            return decision.Verdict == CorrectionVerdict.ConflictOfInterest ? CorrectionApprovalOutcome.ConflictOfInterest : CorrectionApprovalOutcome.NotPending;
        }

        var now = clock.GetCurrentInstant();
        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);
        return row.Action switch
        {
            CorrectionAction.ApproveAsIs => await ApproveAsync(command, correction, row, employer, now, cancellationToken).ConfigureAwait(false),
            CorrectionAction.RejectRequest => await RejectAsync(command, correction, row, employer, now, cancellationToken).ConfigureAwait(false),
            _ => await CounterProposeAsync(command, correction, row, employer, decider, now, cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task<CorrectionApprovalOutcome> ApproveAsync(
        ApplyCorrectionApprovalCommand command, PunchCorrection correction, CorrectionTransition row, Guid employer, Instant now, CancellationToken cancellationToken)
    {
        var placed = await CorrectionApplier.PlaceAsync(
            organization,
            scheduling,
            correction,
            employer,
            "A la hora solicitada el trabajador ya no tenía relación laboral vigente con ese empleador: la solicitud no se puede aplicar.",
            cancellationToken).ConfigureAwait(false);
        if (placed.IsFailure)
        {
            return CorrectionApprovalOutcome.NotApplicable;
        }

        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var approved = await ChainAsync(command, correction, row, employer, recordedAt, cancellationToken).ConfigureAwait(false);

        // 05 §5.5: the response first, then what it causes; every row commits with its entry or not at all.
        var applier = new CorrectionApplier(context, ledger, timeProvider);
        var effect = await applier
            .ApplyAsync(correction, placed.Value, row.To, applier.AppliedPunchId(correction), employer, command.DecidedBy, recordedAt, cancellationToken)
            .ConfigureAwait(false);
        await CorrectionAnswers.ApplyAsync(context, correction, approved, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(Responded(correction, row));
        effect.Publish(outbox, correction.EmployeeId);
        await AuditAsync(ApprovedAsIsAction, command, correction, row, counterProposal: null, cancellationToken).ConfigureAwait(false);
        return CorrectionApprovalOutcome.Applied;
    }

    private async Task<CorrectionApprovalOutcome> RejectAsync(
        ApplyCorrectionApprovalCommand command, PunchCorrection correction, CorrectionTransition row, Guid employer, Instant now, CancellationToken cancellationToken)
    {
        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var rejected = await ChainAsync(command, correction, row, employer, recordedAt, cancellationToken).ConfigureAwait(false);
        await CorrectionAnswers.ApplyAsync(context, correction, rejected, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(Responded(correction, row));
        await AuditAsync(RejectCorrectionHandler.RejectedAction, command, correction, row, counterProposal: null, cancellationToken).ConfigureAwait(false);
        return CorrectionApprovalOutcome.Applied;
    }

    private async Task<CorrectionApprovalOutcome> CounterProposeAsync(
        ApplyCorrectionApprovalCommand command,
        PunchCorrection correction,
        CorrectionTransition row,
        Guid employer,
        EmployeeId? decider,
        Instant now,
        CancellationToken cancellationToken)
    {
        // Everything the counterproposal needs, before anything is written.
        using var payload = JsonDocument.Parse(command.DecisionPayloadJson ?? throw new ArgumentException("An approval with changes has its changes.", nameof(command)));
        if (CorrectionApprovalValidator.Read(payload.RootElement) is not { } proposed)
        {
            return CorrectionApprovalOutcome.NotApplicable;
        }

        var (target, _) = CorrectionProposals.Read(CorrectionApprovalValidator.SimulationOf(correction, proposed), now);
        if (target is null)
        {
            return CorrectionApprovalOutcome.NotApplicable;
        }

        var read = await CorrectionWindow.ReadAsync(context, organization, scopeFilter, CorrectionApprovalValidator.Approver, target, cancellationToken)
            .ConfigureAwait(false);
        var change = target.Change;
        var employee = correction.EmployeeId;
        var policies = read.IsSuccess
            ? await organization.GetCorrectionPoliciesAsync(employee, change.WorkdayDate, cancellationToken).ConfigureAwait(false)
            : null;
        var reason = await context.PunchNotes.AsNoTracking()
            .Where(note => note.Id == correction.ReasonNoteId)
            .Select(static note => new { note.Text, note.AuthorUserId })
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        if (read.IsFailure || policies is null || reason.Text is not { } reasonText)
        {
            return CorrectionApprovalOutcome.NotApplicable;
        }

        var window = read.Value;
        var manager = decider is null ? null : await organization.GetDirectManagerAsync(employee, command.DecidedAt, cancellationToken).ConfigureAwait(false);
        var origin = decider is { } person && manager == person ? CorrectionOrigin.Manager : CorrectionOrigin.Hr;

        // The request is withdrawn first, and saved apart: it holds the punch (UQ_PunchCorrection_OpenPerPunch) until the counterproposal takes it.
        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var withdrawn = await ChainAsync(command, correction, row, employer, recordedAt, cancellationToken).ConfigureAwait(false);
        await CorrectionAnswers.ApplyAsync(context, correction, withdrawn, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var start = CorrectionMachine.Start(origin, counterProposal: true);
        var counterId = Guid.CreateVersion7(timeProvider.GetUtcNow());
        var note = PunchNotes.New(PunchNoteKinds.CorrectionReason, employee, counterId, reasonText, reason.AuthorUserId, recordedAt, timeProvider);
        var due = CorrectionDeadline.ResponseDue(Instant.FromDateTimeUtc(recordedAt), window.Zone, policies.EmployeeResponseDays);
        var counter = new PunchCorrection
        {
            Id = counterId,
            EmployeeId = employee,
            WorkdayDate = change.WorkdayDate.ToDateOnly(),
            Kind = change.Kind.ToString(),
            TargetPunchId = change.TargetPunchId,
            ProposedPunchType = change.Type?.ToString(),
            ProposedOccurredAtUtc = change.OccurredAt?.ToDateTimeUtc(),
            ProposedWorkdayDate = change.ProposedWorkdayDate?.ToDateOnly(),
            ReasonCode = correction.ReasonCode,
            ReasonNoteId = note.Id,
            Origin = origin.ToString(),
            ProposedByUserId = command.DecidedBy,
            ProposedAtUtc = recordedAt,
            ParentCorrectionId = correction.Id,
            BatchId = null,
            ObjectionCaseId = null,
            IsExtemporaneous = correction.IsExtemporaneous,
            Status = start.Status.ToString(),
            StatusChangedAtUtc = recordedAt,
            ResponseDueAtUtc = due.ToDateTimeUtc(),
            AppliedAtUtc = null,
            CreatedPunchId = null,
        };
        counter.ContentSha256 = canonical.Sha256(CorrectionLedger.Content(counter, note.Commitment));
        var first = new PunchCorrectionEvent
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            CorrectionId = counterId,
            EmployeeId = employee,
            EventType = start.Event.ToString(),
            FromStatus = null,
            ToStatus = start.Status.ToString(),
            ActorRole = CorrectionVocabulary.ProposerRole,
            ContentSha256 = counter.ContentSha256,
            RecordedAtUtc = recordedAt,
            ActorUserId = command.DecidedBy,
            ActorKind = PunchVocabulary.UserActor,
            OnBehalfOfUserId = null,
        };

        // 05 §5.5: after the response that causes it; the note, the entry, the correction, its event and the view commit together or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, window.EmployerId, LedgerEntryTypes.CorrectionProposed, first.Id, CorrectionLedger.ProposedBody(counter, note.Commitment)),
            cancellationToken).ConfigureAwait(false);
        first.LedgerSeq = entry.Seq;
        context.PunchNotes.Add(note);
        context.PunchCorrections.Add(counter);
        context.PunchCorrectionEvents.Add(first);
        if (change.TargetPunchId is { } punch)
        {
            var view = await context.PunchViews.SingleAsync(view => view.PunchId == punch, cancellationToken).ConfigureAwait(false);
            view.OpenCorrectionId = counterId;
            view.UpdatedAtUtc = recordedAt;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(Responded(correction, row));
        outbox.Add(new CorrectionProposedV1(counterId, employee, change.WorkdayDate, CorrectionLedger.CodeOf(start.Status)));
        await AuditAsync(ApprovedWithChangesAction, command, correction, row, counterId, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(
            new AuditRecord(ProposeCorrectionHandler.ProposedAction, nameof(PunchCorrection), counterId.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["employeeId"] = employee.Value.ToString("D"),
                    ["targetPunchId"] = change.TargetPunchId?.ToString("D"),
                    ["kind"] = counter.Kind,
                    ["parentCorrectionId"] = correction.Id.ToString("D"),
                    ["approvalStepId"] = command.StepId.ToString("D"),
                },
                Changes = [AuditChange.Plain("Status", null, counter.Status)],
            },
            cancellationToken).ConfigureAwait(false);
        return CorrectionApprovalOutcome.Applied;
    }

    /// <summary>The event of the approver who follows <paramref name="row"/>, chained in the chain of the worker (<c>CorrectionResponded</c>, no note).</summary>
    private async Task<PunchCorrectionEvent> ChainAsync(
        ApplyCorrectionApprovalCommand command, PunchCorrection correction, CorrectionTransition row, Guid employer, DateTime recordedAt, CancellationToken cancellationToken)
    {
        var step = CorrectionAnswers.Event(correction, row, command.DecidedBy, recordedAt, timeProvider);
        var entry = await ledger.AppendAsync(
            new LedgerFact(correction.EmployeeId, employer, LedgerEntryTypes.CorrectionResponded, step.Id, CorrectionLedger.RespondedBody(step, noteCommitment: null)),
            cancellationToken).ConfigureAwait(false);
        step.LedgerSeq = entry.Seq;
        return step;
    }

    private static CorrectionRespondedV1 Responded(PunchCorrection correction, CorrectionTransition row) =>
        new(correction.Id, correction.EmployeeId, LocalDate.FromDateOnly(correction.WorkdayDate), CorrectionLedger.CodeOf(row.To));

    // IAuditTrail: last, after the facts chained for the worker. The comment stays with its step in Requests, never in the audit log (free text).
    private Task<long> AuditAsync(
        string action, ApplyCorrectionApprovalCommand command, PunchCorrection correction, CorrectionTransition row, Guid? counterProposal, CancellationToken cancellationToken) =>
        audit.RecordAsync(
            new AuditRecord(action, nameof(PunchCorrection), correction.Id.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["approvalStepId"] = command.StepId.ToString("D"),
                    ["decidedBy"] = command.DecidedBy.Value.ToString("D"),
                    ["counterProposalId"] = counterProposal?.ToString("D"),
                },
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
            },
            cancellationToken);
}
