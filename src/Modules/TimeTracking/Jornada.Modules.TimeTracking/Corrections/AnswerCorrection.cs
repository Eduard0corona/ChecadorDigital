using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The body of <c>POST /corrections/{correctionId}/reject</c> (07 API-Corrections): the comment of the worker, required (RN-187), at most 1,000 characters,
/// and the counterproposal, optional.
/// </summary>
/// <param name="Comment">Why the worker does not accept the proposal, in their words.</param>
/// <param name="CounterProposal">
/// The values the worker proposes instead (RN-187: "contrapropuesta opcional"), with the shape of the <c>proposed</c> of <c>POST /corrections</c> for the
/// kind of the proposal; null or absent for a rejection alone.
/// </param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CorrectionRejectionRequest(string? Comment, ProposedValues? CounterProposal = null);

/// <summary>The answer of <c>reject</c>: the step of the rejection and the counterproposal it opened, if any.</summary>
/// <param name="CorrectionId">The correction rejected.</param>
/// <param name="EventId">The <c>PunchCorrectionEvent</c> <c>Rejected</c>; also the source of its entry <c>CorrectionResponded</c> in the chain of the worker.</param>
/// <param name="FromStatus">The status it had (<c>PendingEmployee</c>).</param>
/// <param name="Status">The status it has now (<c>Rejected</c>).</param>
/// <param name="RecordedAt">When it changed, by the trusted clock of the server (RFC 3339 UTC with milliseconds).</param>
/// <param name="CounterProposalId">The counterproposal of the worker, a correction of its own that waits for approval (<c>PendingApproval</c>); null without one.</param>
internal sealed record CorrectionRejection(Guid CorrectionId, Guid EventId, string FromStatus, string Status, string RecordedAt, Guid? CounterProposalId);

/// <summary>A step of a correction that a person took (RN-187), as the answer of <c>reject</c> and <c>withdraw</c>.</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EventId">The <c>PunchCorrectionEvent</c>; also the source of its entry <c>CorrectionResponded</c> in the chain of the worker.</param>
/// <param name="FromStatus">The status it had.</param>
/// <param name="Status">The status it has now.</param>
/// <param name="RecordedAt">When it changed, by the trusted clock of the server (RFC 3339 UTC with milliseconds).</param>
internal sealed record CorrectionAnswer(Guid CorrectionId, Guid EventId, string FromStatus, string Status, string RecordedAt);

/// <summary>The worker rejects a proposal of the employer about their record (07 <c>POST /corrections/{correctionId}/reject</c>; RN-187).</summary>
/// <param name="Person">The authenticated person who rejects it: the worker whose record it corrects.</param>
/// <param name="CorrectionId">The correction.</param>
/// <param name="Comment">Why, required.</param>
/// <param name="CounterProposal">The values the worker proposes instead, if any.</param>
internal sealed record RejectCorrectionCommand(UserId Person, Guid CorrectionId, string? Comment, ProposedValues? CounterProposal = null) : ICommand<CorrectionRejection>;

/// <summary>The proposer or HR withdraws a correction (07 <c>POST /corrections/{correctionId}/withdraw</c>; RN-187, RN-164).</summary>
/// <param name="Person">The authenticated person who withdraws it.</param>
/// <param name="Granted">Their reach for <c>Correction.Propose</c> without a condition: HR in its scope and the administrator.</param>
/// <param name="CorrectionId">The correction.</param>
internal sealed record WithdrawCorrectionCommand(UserId Person, EmployeeScope Granted, Guid CorrectionId) : ICommand<CorrectionAnswer>;

/// <summary>The shape of the comment of a rejection; never its text in the messages.</summary>
internal sealed class RejectCorrectionValidator : IValidator<RejectCorrectionCommand>
{
    /// <summary>The name of the comment in the body.</summary>
    public const string CommentField = "comment";

    /// <summary>The name of the counterproposal in the body.</summary>
    public const string CounterProposalField = "counterProposal";

    public IReadOnlyList<Error> Validate(RejectCorrectionCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (string.IsNullOrWhiteSpace(instance.Comment))
        {
            return [CorrectionProposals.Invalid(CommentField, "Escribe por qué rechazas la corrección.")];
        }

        // 06 ENT-PunchNote: nvc(1000), so 1,000 UTF-16 code units, as the column counts them.
        if (instance.Comment.Length > PunchNoteKinds.TextMaxLength)
        {
            return [CorrectionProposals.Invalid(CommentField, "El texto tiene más de 1,000 caracteres.")];
        }

        // A lone surrogate has no UTF-8: the commitment could not prove the text the column keeps.
        return PunchNotes.IsWellFormed(instance.Comment) ? [] : [CorrectionProposals.Invalid(CommentField, "El texto tiene caracteres que no son válidos.")];
    }
}

/// <summary>
/// Keeps the rejection of the worker in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>), so a proposal that
/// replaces this one and the answer take turns: the comment (<c>time.PunchNote</c>, kind <c>CorrectionResponse</c>) with its salt and its commitment, the
/// entry <c>CorrectionResponded</c> in the chain of the worker with the commitment of the comment and never its text, the event <c>Rejected</c> and the
/// status of the correction, the punch freed for another correction (<c>PunchView.OpenCorrectionId</c>), <see cref="CorrectionRespondedV1"/>, and the
/// entry of the audit log, last. Nothing changes the punch nor the value in force (RN-165): the proposal now waits for HR (RN-164). With a counterproposal
/// (part 19h-4), the same transaction adds it as a request of the worker linked to the rejection (RN-187: "Rejected (+ PendingApproval ligada)",
/// <see cref="CorrectionCounterProposals"/>), with <see cref="CorrectionProposedV1"/> and <see cref="OpenApprovalV1"/>, so its approver finds it in the
/// inbox as any request (ADR-020).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the worker sees only their own corrections: one of another worker, or one that does not exist, is 404 (07 §2.3), never 403, so the
/// answer does not say it exists.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the time to answer ends at <c>ResponseDueAtUtc</c> even while <c>CorrectionDeadlineJob</c> (part 19f) has not recorded
/// <c>NoResponse</c> yet: RN-163 says that at the deadline the correction is <c>NoResponse</c>, so a later answer is 409
/// <see cref="CorrectionWindow.InvalidStateTransition"/>, as for any status from which RN-187 has no answer of the worker.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the counterproposal (<c>counterProposal</c>, the shape of <c>proposed</c>) keeps the kind, the punch and the workday of the proposal
/// and changes only its values, as the counterproposal of an approver (part 19h-3a): one for an <c>InvalidatePunch</c>, which has no value to propose,
/// or equal to the proposal (it is an acceptance) is 400; one that <c>POST /corrections</c> would refuse is refused the same way, with its fields under
/// <c>counterProposal</c>, before anything is written. Its sequence is replayed with the punches in force now, as for a request.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the counterproposal answers within the time of RN-163, so it takes no window of RN-166 (<c>employee_request_window_days</c>): the
/// worker could not have requested that value before the employer proposed its own. Its reason is the code of the proposal and the comment of the
/// rejection, in a note of its own (<c>CorrectionReason</c>); its approver is the one of any request of the worker (RN-200, part 19h-2).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the proposal rejected still waits for HR (RN-164) while the counterproposal waits for approval: an approval of the counterproposal
/// applies it, and then HR can only withdraw the proposal; a rejection of the counterproposal leaves HR to withdraw or resolve the proposal (CP-26: HR
/// rejects the counterproposal and resolves the original).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the event of a rejection carries no device nor address (<c>DeviceId</c>, <c>IpCommitment</c> null), as the events of 19c-2: RN-161 asks
/// for them as the evidence of an acceptance (part 19e), and the comment, the person and the trusted time are the evidence of a rejection.
/// </para>
/// </remarks>
internal sealed class RejectCorrectionHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    IIntegrityLedger ledger,
    ICanonicalJson canonical,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<RejectCorrectionCommand, CorrectionRejection>
{
    /// <summary>The action of 06 ENT-AuditEntry for a rejection of the worker.</summary>
    public const string RejectedAction = "CorrectionRejected";

    public async Task<Result<CorrectionRejection>> Handle(RejectCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var comment = command.Comment ?? throw new InvalidOperationException("The validator admitted a rejection without its comment.");
        if (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return CorrectionAnswers.NotFound();
        }

        if (!await CorrectionAnswers.ExistsAsync(context, command.CorrectionId, employee, cancellationToken).ConfigureAwait(false))
        {
            return CorrectionAnswers.NotFound();
        }

        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var correction = await context.PunchCorrections.SingleAsync(row => row.Id == command.CorrectionId, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        var from = Enum.Parse<CorrectionStatus>(correction.Status);
        if (from == CorrectionStatus.PendingEmployee && correction.ResponseDueAtUtc is { } due && Instant.FromDateTimeUtc(DateTime.SpecifyKind(due, DateTimeKind.Utc)) < now)
        {
            return Error.Conflict(CorrectionWindow.InvalidStateTransition, "El plazo para responder la corrección ya venció (RN-163).");
        }

        var decision = CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(correction.Origin), CorrectionAction.Reject, CorrectionActors.AffectedEmployee);
        if (decision.Transition is not { } row)
        {
            return CorrectionAnswers.Refused(decision.Verdict);
        }

        // Everything the counterproposal needs, before anything is written.
        CheckedCounterProposal? counter = null;
        if (command.CounterProposal is { } proposed)
        {
            var read = await CounterProposalAsync(correction, proposed, now, cancellationToken).ConfigureAwait(false);
            if (read.IsFailure)
            {
                return read.Error!;
            }

            counter = read.Value;
        }

        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var note = PunchNotes.New(PunchNoteKinds.CorrectionResponse, employee, correction.Id, comment, command.Person, recordedAt, timeProvider);
        var answer = CorrectionAnswers.Event(correction, row, command.Person, recordedAt, timeProvider);
        answer.NoteId = note.Id;
        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);

        // 05 §5.5: the entry first, so the event carries its seq; the note, the event, the status and the view commit together or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.CorrectionResponded, answer.Id, CorrectionLedger.RespondedBody(answer, note.Commitment)),
            cancellationToken).ConfigureAwait(false);
        answer.LedgerSeq = entry.Seq;
        context.PunchNotes.Add(note);
        await CorrectionAnswers.ApplyAsync(context, correction, answer, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // The rejection freed the punch (saved above); the counterproposal takes it (UQ_PunchCorrection_OpenPerPunch).
        var added = counter is null
            ? null
            : await CorrectionCounterProposals.AddAsync(
                context,
                ledger,
                canonical,
                timeProvider,
                new CounterProposal(correction, counter.Change, CorrectionOrigin.Employee, command.Person, comment, command.Person, counter.EmployerId, recordedAt, ResponseDue: null),
                cancellationToken).ConfigureAwait(false);

        outbox.Add(new CorrectionRespondedV1(correction.Id, employee, LocalDate.FromDateOnly(correction.WorkdayDate), CorrectionLedger.CodeOf(row.To)));
        if (added is not null && counter is not null)
        {
            var workday = counter.Change.WorkdayDate;
            outbox.Add(new CorrectionProposedV1(added.Id, employee, workday, CorrectionLedger.CodeOf(Enum.Parse<CorrectionStatus>(added.Status))));
            outbox.Add(new OpenApprovalV1(
                ApprovalSubjectModule.TimeTracking,
                ApprovalSubjectType.PunchCorrection,
                added.Id,
                employee,
                ApprovalSubjectKind.PunchCorrection,
                command.Person,
                workday,
                EffectiveTo: null));
        }

        // IAuditTrail: last, after the facts chained for the worker. The comment stays in its note, never in the audit log (free text).
        await audit.RecordAsync(
            new AuditRecord(RejectedAction, nameof(PunchCorrection), correction.Id.ToString("D"))
            {
                Scope = added is null ? null : new JsonObject { ["counterProposalId"] = added.Id.ToString("D") },
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
            },
            cancellationToken).ConfigureAwait(false);
        if (added is not null)
        {
            await audit.RecordAsync(
                new AuditRecord(ProposeCorrectionHandler.RequestedAction, nameof(PunchCorrection), added.Id.ToString("D"))
                {
                    Scope = new JsonObject
                    {
                        ["employeeId"] = employee.Value.ToString("D"),
                        ["targetPunchId"] = added.TargetPunchId?.ToString("D"),
                        ["kind"] = added.Kind,
                        ["parentCorrectionId"] = correction.Id.ToString("D"),
                    },
                    Changes = [AuditChange.Plain("Status", null, added.Status)],
                },
                cancellationToken).ConfigureAwait(false);
        }

        var step = CorrectionAnswers.Answer(correction, answer, row, recordedAt);
        return new CorrectionRejection(step.CorrectionId, step.EventId, step.FromStatus, step.Status, step.RecordedAt, added?.Id);
    }

    /// <summary>
    /// The counterproposal as a request of <c>POST /corrections</c> for the punch and the workday of <paramref name="correction"/>: the shape of its kind, a
    /// change of the value in force and a valid sequence (RN-160, RN-022), with its errors under <c>counterProposal</c>.
    /// </summary>
    private async Task<Result<CheckedCounterProposal>> CounterProposalAsync(
        PunchCorrection correction, ProposedValues proposed, Instant now, CancellationToken cancellationToken)
    {
        const string field = RejectCorrectionValidator.CounterProposalField;
        if (correction.Kind == nameof(CorrectionKind.InvalidatePunch))
        {
            return Error.InvalidField(field, ErrorCodes.ValidationFailed, "Una invalidación no lleva valores: recházala sin contrapropuesta.");
        }

        var (target, errors) = CorrectionProposals.Read(CorrectionApprovalValidator.SimulationOf(correction, proposed), now);
        if (target is null)
        {
            return CorrectionApprovalValidator.Relabel(errors, field);
        }

        if (CorrectionApprovalValidator.SameAsRequested(target.Change, correction))
        {
            return Error.InvalidField(field, ErrorCodes.ValidationFailed, "La contrapropuesta es igual a la corrección que te propusieron: acéptala.");
        }

        var read = await CorrectionWindow.ReadAsync(context, organization, scopeFilter, CorrectionApprovalValidator.Approver, target, cancellationToken)
            .ConfigureAwait(false);
        if (read.IsFailure)
        {
            return read.Error!.Type == ErrorType.Validation ? CorrectionApprovalValidator.Relabel([read.Error], field) : read.Error;
        }

        var window = read.Value;
        return CorrectionSequence.Simulate(window.InForce, target.Change, now, window.OpenWorkdayMax).IsValid
            ? new CheckedCounterProposal(target.Change, window.EmployerId)
            : Error.BusinessRule(
                ProposeCorrectionHandler.CorrectionInvalidSequence,
                "La contrapropuesta deja fuera de secuencia un marcaje de la jornada (RN-022). Simúlala para ver cuál.");
    }

    /// <summary>A counterproposal checked: its change and the employer of the records of its workday (05 §5.4).</summary>
    private sealed record CheckedCounterProposal(ProposedChange Change, Guid EmployerId);
}

/// <summary>
/// Keeps the withdrawal of a correction in one transaction, with the lock of the sequence of its worker: the entry <c>CorrectionResponded</c> in the chain
/// of the worker, the event <c>Withdrawn</c> by the part its row of RN-187 asks for and the status of the correction, the punch freed for another
/// correction, <see cref="CorrectionRespondedV1"/>, and the entry of the audit log, last. Nothing changes the punch nor the value in force.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the correction is visible to its proposer and to HR whose reach without a condition holds the worker (the administrator, HR in its
/// scope); to anyone else it is 404 (07 §2.3), so a manager who did not propose it does not learn it exists. A visible correction from whose status the
/// person may not withdraw it is 403 <see cref="ErrorCodes.Forbidden"/> (RN-187: from <c>PendingEmployee</c> the proposer; from <c>Rejected</c> and
/// <c>NoResponse</c> HR alone), and 409 <see cref="CorrectionWindow.InvalidStateTransition"/> from a status without a withdrawal.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a withdrawal follows the status the row keeps: a proposal <c>PendingEmployee</c> whose time ran out and that
/// <c>CorrectionDeadlineJob</c> (part 19f) has not marked <c>NoResponse</c> yet can still be withdrawn by its proposer. A withdrawal changes no value and
/// leaves the same <c>Withdrawn</c> that HR would choose from <c>NoResponse</c> (RN-164).
/// </para>
/// </remarks>
internal sealed class WithdrawCorrectionHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<WithdrawCorrectionCommand, CorrectionAnswer>
{
    public async Task<Result<CorrectionAnswer>> Handle(WithdrawCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var found = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.Id == command.CorrectionId)
            .Select(static row => new { row.EmployeeId, row.ProposedByUserId })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (found is null)
        {
            return CorrectionAnswers.NotFound();
        }

        var employee = found.EmployeeId;
        var actors = (found.ProposedByUserId == command.Person ? CorrectionActors.Proposer : CorrectionActors.None)
            | (await command.Granted.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false) ? CorrectionActors.Hr : CorrectionActors.None);
        if (actors == CorrectionActors.None)
        {
            return CorrectionAnswers.NotFound();
        }

        if (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) == employee)
        {
            actors |= CorrectionActors.AffectedEmployee;
        }

        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var correction = await context.PunchCorrections.SingleAsync(row => row.Id == command.CorrectionId, cancellationToken).ConfigureAwait(false);
        var from = Enum.Parse<CorrectionStatus>(correction.Status);
        var decision = CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(correction.Origin), CorrectionAction.Withdraw, actors);
        if (decision.Transition is not { } row)
        {
            return CorrectionAnswers.Refused(decision.Verdict);
        }

        var recordedAt = CorrectionAnswers.Milliseconds(clock.GetCurrentInstant());
        var withdrawn = CorrectionAnswers.Event(correction, row, command.Person, recordedAt, timeProvider);
        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.CorrectionResponded, withdrawn.Id, CorrectionLedger.RespondedBody(withdrawn, noteCommitment: null)),
            cancellationToken).ConfigureAwait(false);
        withdrawn.LedgerSeq = entry.Seq;
        await CorrectionAnswers.ApplyAsync(context, correction, withdrawn, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new CorrectionRespondedV1(correction.Id, employee, LocalDate.FromDateOnly(correction.WorkdayDate), CorrectionLedger.CodeOf(row.To)));
        await audit.RecordAsync(
            new AuditRecord(ProposeCorrectionHandler.WithdrawnAction, nameof(PunchCorrection), correction.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
            },
            cancellationToken).ConfigureAwait(false);
        return CorrectionAnswers.Answer(correction, withdrawn, row, recordedAt);
    }
}

/// <summary>What a rejection and a withdrawal share: the read of the correction, the event of the step, its effect on the row and on the punch, and the answer.</summary>
internal static class CorrectionAnswers
{
    /// <summary>07 §2.3: a correction out of reach, or that does not exist, is not found.</summary>
    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay una corrección con ese id a tu alcance.");

    /// <summary>Whether <paramref name="correction"/> is of <paramref name="employee"/>.</summary>
    public static Task<bool> ExistsAsync(TimeTrackingDbContext context, Guid correction, EmployeeId employee, CancellationToken cancellationToken) =>
        context.PunchCorrections.AsNoTracking().AnyAsync(row => row.Id == correction && row.EmployeeId == employee, cancellationToken);

    /// <summary>The answer of 07 for a step that the machine of RN-187 refused.</summary>
    public static Error Refused(CorrectionVerdict verdict) => verdict switch
    {
        CorrectionVerdict.InvalidStateTransition =>
            Error.Conflict(CorrectionWindow.InvalidStateTransition, "La corrección ya no está en un estado que lo permita."),
        CorrectionVerdict.Forbidden => Error.Forbidden(ErrorCodes.Forbidden, "No te corresponde este paso de la corrección."),
        CorrectionVerdict.ConflictOfInterest =>
            Error.Forbidden(ProposeCorrectionHandler.ConflictOfInterest, "No puedes decidir sobre una corrección de tu propio registro."),
        _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "A refusal of the machine."),
    };

    /// <summary>The trusted time of a step, to the millisecond the columns keep (06: <c>datetime2(3)</c>).</summary>
    public static DateTime Milliseconds(Instant now)
    {
        var stamp = now.ToDateTimeUtc();
        return new DateTime(stamp.Ticks - (stamp.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
    }

    /// <summary>The event of a person who follows <paramref name="row"/>, with the content they answered (RN-161: "hash del contenido").</summary>
    public static PunchCorrectionEvent Event(PunchCorrection correction, CorrectionTransition row, UserId person, DateTime recordedAt, TimeProvider timeProvider) => new()
    {
        Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
        CorrectionId = correction.Id,
        EmployeeId = correction.EmployeeId,
        EventType = row.Event.ToString(),
        FromStatus = row.From.ToString(),
        ToStatus = row.To.ToString(),
        ActorRole = row.Actor.ToString(),
        ContentSha256 = correction.ContentSha256,
        RecordedAtUtc = recordedAt,
        ActorUserId = person,
        ActorKind = PunchVocabulary.UserActor,
        OnBehalfOfUserId = null,
    };

    /// <summary>
    /// Adds <paramref name="step"/>, moves the row to its status and frees the punch it held (<c>PunchView.OpenCorrectionId</c>, RN-160) when the status is no
    /// longer open. The row is tracked, so its <c>RowVersion</c> refuses a change that came in between.
    /// </summary>
    public static async Task ApplyAsync(
        TimeTrackingDbContext context, PunchCorrection correction, PunchCorrectionEvent step, CorrectionTransition row, DateTime recordedAt, CancellationToken cancellationToken)
    {
        context.PunchCorrectionEvents.Add(step);
        correction.Status = row.To.ToString();
        correction.StatusChangedAtUtc = recordedAt;
        if (CorrectionStatuses.IsOpen(row.To) || correction.TargetPunchId is not { } punch)
        {
            return;
        }

        var view = await context.PunchViews.SingleOrDefaultAsync(view => view.PunchId == punch && view.OpenCorrectionId == correction.Id, cancellationToken).ConfigureAwait(false);
        if (view is not null)
        {
            view.OpenCorrectionId = null;
            view.UpdatedAtUtc = recordedAt;
        }
    }

    /// <summary>
    /// The employer whose records the correction belongs to (05 §5.4: a leaf of its daily root): the one its first step was chained with (the entry
    /// <c>CorrectionProposed</c>), so every step of a correction lands in the same daily root. It is never derived again from the structure in force: a
    /// termination or a change of employer dated back would move it, or leave an added punch without one (review of part 19d).
    /// </summary>
    /// <exception cref="InvalidOperationException">The first step is not in the chain of the worker: an integrity incident.</exception>
    public static async Task<Guid> EmployerAsync(TimeTrackingDbContext context, IIntegrityLedger ledger, PunchCorrection correction, CancellationToken cancellationToken)
    {
        var first = await context.PunchCorrectionEvents.AsNoTracking()
            .Where(step => step.CorrectionId == correction.Id)
            .OrderBy(static step => step.LedgerSeq)
            .Select(static step => new { step.Id, step.LedgerSeq })
            .FirstAsync(cancellationToken)
            .ConfigureAwait(false);
        var fact = await ledger.GetFactAsync(correction.EmployeeId, first.LedgerSeq, cancellationToken).ConfigureAwait(false);
        if (fact is null || fact.Type != LedgerEntryTypes.CorrectionProposed || fact.SourceId != first.Id)
        {
            throw new InvalidOperationException("The first step of a correction is chained as its proposal.");
        }

        return fact.EmployerId;
    }

    /// <summary>The answer of a step.</summary>
    public static CorrectionAnswer Answer(PunchCorrection correction, PunchCorrectionEvent step, CorrectionTransition row, DateTime recordedAt) =>
        new(correction.Id, step.Id, row.From.ToString(), row.To.ToString(), PunchViews.InstantText.Format(Instant.FromDateTimeUtc(recordedAt)));
}
