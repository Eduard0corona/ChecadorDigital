using System.Buffers.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The body of <c>POST /corrections</c> (07 API-Corrections): the change (as <see cref="CorrectionSimulationRequest"/>), and its reason of the catalogue and
/// its text.
/// </summary>
/// <param name="EmployeeId">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Kind">What it changes.</param>
/// <param name="TargetPunchId">The punch it corrects; null only to add one.</param>
/// <param name="Proposed">The proposed values.</param>
/// <param name="ReasonCode">The reason of the catalogue (<see cref="CorrectionReason"/>).</param>
/// <param name="ReasonText">The reason in the words of the one who proposes, required (RN-160), at most 1,000 characters.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CorrectionProposalRequest(
    Guid? EmployeeId,
    string? WorkdayDate,
    string? Kind,
    Guid? TargetPunchId,
    ProposedValues? Proposed,
    string? ReasonCode,
    string? ReasonText)
{
    /// <summary>The change it proposes, as the simulation reads it.</summary>
    public CorrectionSimulationRequest ToChange() => new(EmployeeId, WorkdayDate, Kind, TargetPunchId, Proposed);
}

/// <summary>The proposed time in the reference zone of the workday (07 <c>proposedLocal</c>).</summary>
/// <param name="ReferenceTime">07 <c>OffsetDateTime</c>: <c>2027-01-14T18:05:00.000-06:00</c>.</param>
internal sealed record ProposedLocalTime(string ReferenceTime);

/// <summary>The answer of <c>POST /corrections</c> (07 API-Corrections, <c>201</c>).</summary>
/// <param name="CorrectionId">The new correction.</param>
/// <param name="Status">Its status: <c>PendingEmployee</c> for a proposal of the employer, <c>PendingApproval</c> for a request of the worker.</param>
/// <param name="ResponseDueAt">Until when the worker may answer a proposal (RN-163; 07 <c>Instant</c>); null for a request, which waits for no answer of theirs.</param>
/// <param name="ContentSha256">
/// The SHA-256 of its canonical content, in base64url without padding: what the worker accepts of a proposal (RN-161), and what the approver approves of a
/// request.
/// </param>
/// <param name="ProposedLocal">The proposed time in the reference zone of the workday; null for a kind that proposes none.</param>
internal sealed record CorrectionProposalResult(Guid CorrectionId, string Status, string? ResponseDueAt, string ContentSha256, ProposedLocalTime? ProposedLocal);

/// <summary>
/// A person of the employer proposes a correction to the record of a worker, or the worker requests one of their own (07 <c>POST /corrections</c>; RN-160,
/// RN-161, RN-166, RN-187; RF-COR-002).
/// </summary>
/// <param name="Person">The authenticated person who proposes or requests it.</param>
/// <param name="Scope">Whom they propose corrections to, and whether they request them of their own record (<see cref="ProposerScope"/>).</param>
/// <param name="Request">The body.</param>
internal sealed record ProposeCorrectionCommand(UserId Person, ProposerScope Scope, CorrectionProposalRequest Request) : ICommand<CorrectionProposalResult>;

/// <summary>The body of <c>POST /punches/{punchId}/request-invalidation</c> (07 API-PunchReviews): the reason of the proposal, as in <c>POST /corrections</c>.</summary>
/// <param name="ReasonCode">The reason of the catalogue (<see cref="CorrectionReason"/>).</param>
/// <param name="ReasonText">The reason in the words of the one who proposes, required (RN-160), at most 1,000 characters.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchInvalidationRequest(string? ReasonCode, string? ReasonText);

/// <summary>
/// The shortcut of the review inbox (07 <c>POST /punches/{punchId}/request-invalidation</c>; RN-170): a person who reviews proposes to the worker the
/// correction <c>InvalidatePunch</c> of a punch under review. The punch stays <c>UnderReview</c>, and counts, until the worker answers.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the shortcut is a proposal of the employer, so it asks for <c>Correction.Propose</c> and its reach (RN-161: the manager only if
/// <c>Correction.manager_can_propose</c> lets them), not <c>PunchReview.Resolve</c>. Everything else is <c>POST /corrections</c>: the conflict of interest,
/// the replacement of an open correction (RN-160), the chain, the outbox and the audit log.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> it is only for a punch under review, read under the lock of the worker: a punch in any other status is 409
/// <c>InvalidStateTransition</c>, and its invalidation is proposed with <c>POST /corrections</c>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the workday of the correction is the one a correction already gave the punch (<c>PunchView.WorkdayDate</c>) or else the date of its time
/// in force in its reference zone, as the inbox reads it for <c>from</c> and <c>to</c>. An exit after midnight falls on the day after its workday, which
/// RN-160 admits (a punch of the workday, the day before or the day after).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> 07 gives no body nor answer: the body is the reason of <c>POST /corrections</c> (its code and its text), and the answer is its 201 with
/// <c>Location</c>.
/// </para>
/// </remarks>
/// <param name="Person">The authenticated person who proposes it.</param>
/// <param name="Scope">Whom they propose corrections to (<see cref="ProposerScope"/>).</param>
/// <param name="PunchId">The punch under review.</param>
/// <param name="Request">The body.</param>
internal sealed record RequestPunchInvalidationCommand(UserId Person, ProposerScope Scope, Guid PunchId, PunchInvalidationRequest Request)
    : ICommand<CorrectionProposalResult>;

/// <summary>The reason of the shortcut, as the one of a proposal (<see cref="ProposeCorrectionValidator.ReasonErrors"/>).</summary>
internal sealed class RequestPunchInvalidationValidator : IValidator<RequestPunchInvalidationCommand>
{
    public IReadOnlyList<Error> Validate(RequestPunchInvalidationCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return [.. ProposeCorrectionValidator.ReasonErrors(instance.Request.ReasonCode, instance.Request.ReasonText)];
    }
}

/// <summary>
/// The form of the change (<see cref="CorrectionProposals"/>, with the trusted clock for the proposed time) and of its reason: a code of the catalogue and a
/// text that is not blank, of at most 1,000 characters and well formed. The messages are in es-MX and never carry the value sent.
/// </summary>
internal sealed class ProposeCorrectionValidator(IClock clock) : IValidator<ProposeCorrectionCommand>
{
    /// <summary>The name of the reason of the catalogue in the body of 07.</summary>
    public const string ReasonCodeField = "reasonCode";

    /// <summary>The name of the text of the reason in the body of 07.</summary>
    public const string ReasonTextField = "reasonText";

    public IReadOnlyList<Error> Validate(ProposeCorrectionCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var request = instance.Request;
        var errors = CorrectionProposals.Read(request.ToChange(), clock.GetCurrentInstant()).Errors.ToList();
        errors.AddRange(ReasonErrors(request.ReasonCode, request.ReasonText));
        return errors;
    }

    /// <summary>The errors of the reason of a proposal: a code of the catalogue, and a text that is not blank, of at most 1,000 characters and well formed.</summary>
    public static IEnumerable<Error> ReasonErrors(string? code, string? text)
    {
        if (ReasonOf(code) is null)
        {
            yield return CorrectionProposals.Invalid(ReasonCodeField, "Indica el motivo: ForgotToPunch, NoSignal, AppFailure, KioskFailure u Other.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            yield return CorrectionProposals.Invalid(ReasonTextField, "Escribe el motivo de la corrección.");
        }
        else if (text.Length > PunchNoteKinds.TextMaxLength)
        {
            // 06 ENT-PunchNote: nvc(1000), so 1,000 UTF-16 code units, as the column counts them.
            yield return CorrectionProposals.Invalid(ReasonTextField, "El texto tiene más de 1,000 caracteres.");
        }
        else if (!PunchNotes.IsWellFormed(text))
        {
            // A lone surrogate has no UTF-8: the commitment could not prove the text the column keeps.
            yield return CorrectionProposals.Invalid(ReasonTextField, "El texto tiene caracteres que no son válidos.");
        }
    }

    /// <summary>The reason of the catalogue named exactly by <paramref name="code"/>; null for any other text, a number among them.</summary>
    public static CorrectionReason? ReasonOf(string? code) =>
        code is not null && Enum.GetNames<CorrectionReason>().Contains(code, StringComparer.Ordinal) ? Enum.Parse<CorrectionReason>(code) : null;
}

/// <summary>
/// Keeps the proposal of a person of the employer in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>), so a
/// punch, a change of status and a correction of the same worker take turns and the sequence it simulates is the one it is saved on:
/// <list type="number">
/// <item>the reads of <see cref="CorrectionWindow"/> (reach and origin, the punch, the day, the punches in force) and the simulation of RN-160: a sequence
/// it leaves out of order is 422 <see cref="CorrectionInvalidSequence"/>;</item>
/// <item>the corrections of the same punch that still wait for an answer or for HR (<c>PendingEmployee</c>, <c>PendingApproval</c>, <c>Rejected</c>,
/// <c>NoResponse</c>): the new one takes their place (<see cref="CorrectionAction.Supersede"/>, each one <c>Withdrawn</c> with its event and its entry
/// <c>CorrectionResponded</c>) when the machine of RN-187 lets the person, and otherwise 409 <see cref="CorrectionAlreadyOpen"/>;</item>
/// <item>the reason (<c>time.PunchNote</c>, kind <c>CorrectionReason</c>) with its salt and its commitment;</item>
/// <item>the entry <c>CorrectionProposed</c> in the chain of the worker, under the employer of the record, with the commitment of the reason and never its
/// text;</item>
/// <item>the correction <c>PendingEmployee</c> with its <c>ContentSha256</c> and its <c>ResponseDueAtUtc</c>, and its first event <c>Proposed</c>; or, for a
/// request of the worker (origin <c>Employee</c>, inside the window of RN-166), the correction <c>PendingApproval</c> without a time to answer, and its first
/// event <c>Requested</c>;</item>
/// <item><c>time.PunchView.OpenCorrectionId</c> of the punch it corrects;</item>
/// <item><see cref="CorrectionRespondedV1"/> for each one it replaced, with <see cref="CancelApprovalV1"/> for each one that waited for approval, and
/// <see cref="CorrectionProposedV1"/>, with <see cref="OpenApprovalV1"/> for a request (ADR-020: the port opens its step in the inbox of its approver);</item>
/// <item>and its entries in the audit log of the tenant (08 §4.7: "correcciones"), last.</item>
/// </list>
/// Nothing changes the punch (P-1) nor the value in force (RN-165): an open correction is only a proposal.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> nobody proposes from the route of the employer a correction of their own record (RN-201 (1)): HR or a manager who forgot their own exit
/// requests it as a worker (origin <c>Employee</c>, <see cref="ProposerScope.Self"/>) and someone else approves it. A person who cannot request as a worker
/// gets 403 <see cref="ConflictOfInterest"/>. The proposal would otherwise agree with no counterpart, since the same person would propose and accept it
/// (RN-161).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the window of RN-166 counts back from today in the reference zone of the workday (the one of <see cref="CorrectionWindow"/>): a workday
/// before <c>today − Correction.employee_request_window_days</c> is 422 <see cref="CorrectionWindowExpired"/>. Tenants have no closed periods yet (they
/// arrive with BLK-F3-001), so no request is <c>IsExtemporaneous</c> and none is routed to HR for that reason; nor does any come from an objection to the
/// weekly summary (RN-169, BLK-F2-005), which RN-166 admits outside the window.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a request commits with its command <see cref="OpenApprovalV1"/> in the outbox, so its step is opened at least once even if the process
/// stops right after the commit; the date the route is decided on is the workday it corrects. A request that a new one replaces, or that HR replaces with a
/// proposal, commits with <see cref="CancelApprovalV1"/>, so its step leaves the inbox.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the corrections that the new one replaces are the open ones of the punch and those <c>Rejected</c> or <c>NoResponse</c> of the
/// employer, which still wait for HR (RN-164: withdraw, propose again or resolve). A request of the worker that its approver rejected waits for nobody
/// (RN-164 resolves only a proposal of the employer): it neither blocks a new correction of the punch nor is replaced by it (part 19h-3b). RN-187 gives
/// "nueva propuesta" from those two statuses to HR alone, so a manager who finds one gets <see cref="CorrectionAlreadyOpen"/> as for an open one that is
/// not theirs: the code of 07 for "ya hay una corrección" on the punch. The new one is linked to the latest of them (<c>ParentCorrectionId</c>), so the
/// history shows what it replaced.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the time to answer counts from the proposal (<c>ResponseDueAtUtc</c> by <see cref="CorrectionDeadline.ResponseDue"/> in the reference
/// zone of the workday). RN-163 counts it from the delivery of the notification, which arrives with BLK-F1-021 and can move it (the column is a projection,
/// 06 §5.2); until then the notice in the app is the delivery.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the first event and the entry <c>CorrectionResponded</c> of a replacement carry no device nor address (<c>DeviceId</c>,
/// <c>IpCommitment</c> null): RN-161 asks for them as the evidence of an acceptance (part 19d), the web has no device, and a commitment of an address needs
/// a salt the event has nowhere to keep. The person acts in their own name (<c>OnBehalfOfUserId</c> null): the delegations come with their block. The
/// evidence of RF-COR-002 ("evidencia opcional") is an attachment, which arrives with BLK-F2-010.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the body does not take the <c>objectionCaseId</c> of 07 yet: the cases of an objection to the weekly summary (RN-169, D29) arrive with
/// BLK-F2-005, and an id that cannot exist is not published (the body refuses it as any member it does not know). It is added then, nullable, without
/// breaking a client.
/// </para>
/// </remarks>
internal sealed class ProposeCorrectionHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IIntegrityLedger ledger,
    ICanonicalJson canonical,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<ProposeCorrectionCommand, CorrectionProposalResult>, ICommandHandler<RequestPunchInvalidationCommand, CorrectionProposalResult>
{
    /// <summary>The action of 06 ENT-AuditEntry for a proposal.</summary>
    public const string ProposedAction = "CorrectionProposed";

    /// <summary>The action of 06 ENT-AuditEntry for a correction a new one replaced.</summary>
    public const string WithdrawnAction = "CorrectionWithdrawn";

    /// <summary>07 §1.3: the simulation of RN-022 with the proposed value leaves the sequence invalid (RN-160).</summary>
    public const string CorrectionInvalidSequence = "CorrectionInvalidSequence";

    /// <summary>07 §1.3: the punch already has a correction the person cannot replace (RN-160).</summary>
    public const string CorrectionAlreadyOpen = "CorrectionAlreadyOpen";

    /// <summary>07 §1.3: proposing something of the own record (RN-201 (1)).</summary>
    public const string ConflictOfInterest = "ConflictOfInterest";

    /// <summary>07 §1.3: the worker requests a correction of a workday outside <c>employee_request_window_days</c> (RN-166).</summary>
    public const string CorrectionWindowExpired = "CorrectionWindowExpired";

    /// <summary>The action of 06 ENT-AuditEntry for a request of the worker.</summary>
    public const string RequestedAction = "CorrectionRequested";

    private const string RejectedStatus = nameof(CorrectionStatus.Rejected);

    private const string EmployeeOrigin = nameof(CorrectionOrigin.Employee);

    /// <summary>
    /// The statuses in which a correction still waits for an answer or for HR, so a new one of its punch replaces it or is refused; a rejected request of
    /// the worker waits for nobody.
    /// </summary>
    private static readonly string[] UnsettledStatuses =
        [nameof(CorrectionStatus.PendingEmployee), nameof(CorrectionStatus.PendingApproval), nameof(CorrectionStatus.Rejected), nameof(CorrectionStatus.NoResponse)];

    /// <summary>07 §1: the punch is not under review, so its review inbox has nothing to invalidate (RN-170).</summary>
    public const string NotUnderReviewMessage = "El marcaje ya no está en revisión: propón su invalidación como una corrección del marcaje.";

    private const string PunchNotFoundMessage = "No hay un marcaje con ese id a tu alcance.";

    public Task<Result<CorrectionProposalResult>> Handle(ProposeCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ProposeAsync(command.Person, command.Scope, command.Request, requiredStatus: null, cancellationToken);
    }

    /// <summary>
    /// The shortcut of the review inbox (<see cref="RequestPunchInvalidationCommand"/>): the proposal <c>InvalidatePunch</c> of a punch under review, on its
    /// workday, kept as any other proposal.
    /// </summary>
    public async Task<Result<CorrectionProposalResult>> Handle(RequestPunchInvalidationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var punch = await (
                from canonical in context.Punches.AsNoTracking()
                join view in context.PunchViews.AsNoTracking() on canonical.Id equals view.PunchId
                where canonical.Id == command.PunchId && canonical.LedgerSeq != null
                select new { canonical.EmployeeId, canonical.ReferenceTimeZone, view.EffectiveOccurredAtUtc, view.WorkdayDate })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (punch?.ReferenceTimeZone is not { } zone)
        {
            return Error.NotFound(ErrorCodes.NotFound, PunchNotFoundMessage);
        }

        var workday = punch.WorkdayDate is { } assigned
            ? LocalDate.FromDateOnly(assigned)
            : Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.EffectiveOccurredAtUtc, DateTimeKind.Utc)).InZone(JornadaTzdb.Provider[zone]).Date;
        var request = new CorrectionProposalRequest(
            punch.EmployeeId.Value,
            LocalDatePattern.Iso.Format(workday),
            nameof(CorrectionKind.InvalidatePunch),
            command.PunchId,
            Proposed: null,
            command.Request.ReasonCode,
            command.Request.ReasonText);
        var result = await ProposeAsync(command.Person, command.Scope, request, PunchStatus.UnderReview, cancellationToken).ConfigureAwait(false);

        // The worker is not part of the body: a punch out of reach is a punch that does not exist for the person, as in the other routes of the inbox.
        return result.IsFailure && result.Error!.Code == ErrorCodes.NotFound ? Error.NotFound(ErrorCodes.NotFound, PunchNotFoundMessage) : result;
    }

    private async Task<Result<CorrectionProposalResult>> ProposeAsync(
        UserId person, ProposerScope scope, CorrectionProposalRequest request, PunchStatus? requiredStatus, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var now = clock.GetCurrentInstant();
        var (target, errors) = CorrectionProposals.Read(request.ToChange(), now);
        var reason = ProposeCorrectionValidator.ReasonOf(request.ReasonCode);
        if (target is null || reason is null || request.ReasonText is not { } reasonText)
        {
            throw new InvalidOperationException($"The validator admitted a body with {errors.Count} errors in its change or without its reason.");
        }

        var employee = target.Employee;
        var change = target.Change;
        if (scope.Self != employee && await members.GetEmployeeAsync(person, cancellationToken).ConfigureAwait(false) == employee)
        {
            return Error.Forbidden(ConflictOfInterest, "No puedes proponer correcciones a tu propio registro: solicítala como trabajador.");
        }

        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var read = await CorrectionWindow.ReadAsync(context, organization, scopeFilter, scope, target, cancellationToken).ConfigureAwait(false);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var window = read.Value;
        if (requiredStatus is { } required && window.Punch?.Status != required)
        {
            return Error.Conflict(CorrectionWindow.InvalidStateTransition, NotUnderReviewMessage);
        }

        if (await organization.GetCorrectionPoliciesAsync(employee, change.WorkdayDate, cancellationToken).ConfigureAwait(false) is not { } policies)
        {
            return CorrectionProposals.Invalid(CorrectionProposals.WorkdayDateField, "El trabajador no tenía relación laboral vigente en esa jornada.");
        }

        var requesting = window.Origin == CorrectionOrigin.Employee;
        if (requesting && change.WorkdayDate < now.InZone(window.Zone).Date.PlusDays(-policies.EmployeeRequestWindowDays))
        {
            return Error.BusinessRule(
                CorrectionWindowExpired, "La jornada ya está fuera del plazo para solicitar correcciones (RN-166): pídele a RH que la revise.");
        }

        if (!CorrectionSequence.Simulate(window.InForce, change, now, window.OpenWorkdayMax).IsValid)
        {
            return Error.BusinessRule(
                CorrectionInvalidSequence, "La corrección deja fuera de secuencia un marcaje de la jornada (RN-022). Simúlala para ver cuál.");
        }

        var replaced = new List<(PunchCorrection Correction, CorrectionTransition Row)>();
        if (change.TargetPunchId is { } punchId)
        {
            var unsettled = await context.PunchCorrections
                .Where(row => row.TargetPunchId == punchId
                    && UnsettledStatuses.Contains(row.Status)
                    && !(row.Status == RejectedStatus && row.Origin == EmployeeOrigin))
                .OrderBy(static row => row.ProposedAtUtc).ThenBy(static row => row.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var previous in unsettled)
            {
                var status = Enum.Parse<CorrectionStatus>(previous.Status);
                var actors = (window.Origin == CorrectionOrigin.Hr ? CorrectionActors.Hr : CorrectionActors.None)
                    | (previous.ProposedByUserId == person ? CorrectionActors.Proposer : CorrectionActors.None);
                var decision = CorrectionMachine.Decide(status, Enum.Parse<CorrectionOrigin>(previous.Origin), CorrectionAction.Supersede, actors);
                if (decision.Transition is not { } row)
                {
                    return Error.Conflict(
                        CorrectionAlreadyOpen,
                        (CorrectionStatuses.IsOpen(status), requesting) switch
                        {
                            (true, true) => "El marcaje ya tiene una corrección que te propusieron: respóndela en lugar de solicitar otra.",
                            (true, false) => "El marcaje ya tiene una corrección abierta: solo quien la propuso o RH pueden reemplazarla.",
                            _ => "El marcaje tiene una corrección rechazada o sin respuesta: solo RH puede proponer de nuevo.",
                        });
                }

                replaced.Add((previous, row));
            }
        }

        var stamp = now.ToDateTimeUtc();
        var recordedAt = new DateTime(stamp.Ticks - (stamp.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var withdrawals = await WithdrawAsync(replaced, window.EmployerId, person, recordedAt, cancellationToken).ConfigureAwait(false);

        var start = CorrectionMachine.Start(window.Origin);
        var correctionId = Guid.CreateVersion7(timeProvider.GetUtcNow());
        var note = PunchNotes.New(PunchNoteKinds.CorrectionReason, employee, correctionId, reasonText, person, recordedAt, timeProvider);

        // RN-163: only a proposal waits for the worker; a request waits for its approver, whose step has its own date of escalation (ADR-020).
        Instant? due = start.Status == CorrectionStatus.PendingEmployee
            ? CorrectionDeadline.ResponseDue(Instant.FromDateTimeUtc(recordedAt), window.Zone, policies.EmployeeResponseDays)
            : null;
        var correction = new PunchCorrection
        {
            Id = correctionId,
            EmployeeId = employee,
            WorkdayDate = change.WorkdayDate.ToDateOnly(),
            Kind = change.Kind.ToString(),
            TargetPunchId = change.TargetPunchId,
            ProposedPunchType = change.Type?.ToString(),
            ProposedOccurredAtUtc = change.OccurredAt?.ToDateTimeUtc(),
            ProposedWorkdayDate = change.ProposedWorkdayDate?.ToDateOnly(),
            ReasonCode = reason.Value.ToString(),
            ReasonNoteId = note.Id,
            Origin = window.Origin.ToString(),
            ProposedByUserId = person,
            ProposedAtUtc = recordedAt,
            ParentCorrectionId = replaced.Count > 0 ? replaced[^1].Correction.Id : null,
            BatchId = null,
            ObjectionCaseId = null,
            IsExtemporaneous = false,
            Status = start.Status.ToString(),
            StatusChangedAtUtc = recordedAt,
            ResponseDueAtUtc = due?.ToDateTimeUtc(),
            AppliedAtUtc = null,
            CreatedPunchId = null,
        };
        correction.ContentSha256 = canonical.Sha256(CorrectionLedger.Content(correction, note.Commitment));
        var first = new PunchCorrectionEvent
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            CorrectionId = correctionId,
            EmployeeId = employee,
            EventType = start.Event.ToString(),
            FromStatus = null,
            ToStatus = start.Status.ToString(),
            ActorRole = CorrectionVocabulary.ProposerRole,
            ContentSha256 = correction.ContentSha256,
            RecordedAtUtc = recordedAt,
            ActorUserId = person,
            ActorKind = PunchVocabulary.UserActor,
            OnBehalfOfUserId = null,
        };

        // 05 §5.5: the entry first, so the event carries its seq; the note, the entry, the correction, its event and the view commit together or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, window.EmployerId, LedgerEntryTypes.CorrectionProposed, first.Id, CorrectionLedger.ProposedBody(correction, note.Commitment)),
            cancellationToken).ConfigureAwait(false);
        first.LedgerSeq = entry.Seq;
        context.PunchNotes.Add(note);
        context.PunchCorrections.Add(correction);
        context.PunchCorrectionEvents.Add(first);
        if (change.TargetPunchId is { } corrected)
        {
            var view = await context.PunchViews.SingleAsync(row => row.PunchId == corrected, cancellationToken).ConfigureAwait(false);
            view.OpenCorrectionId = correctionId;
            view.UpdatedAtUtc = recordedAt;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var (withdrawn, from) in withdrawals.Zip(replaced, static (row, pair) => (row, pair.Row.From)))
        {
            outbox.Add(new CorrectionRespondedV1(withdrawn.Id, employee, LocalDate.FromDateOnly(withdrawn.WorkdayDate), CorrectionStatusCode.Withdrawn));
            if (from == CorrectionStatus.PendingApproval)
            {
                outbox.Add(new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, withdrawn.Id, ApprovalCancelReason.Superseded));
            }
        }

        outbox.Add(new CorrectionProposedV1(correctionId, employee, change.WorkdayDate, CorrectionLedger.CodeOf(start.Status)));
        if (requesting)
        {
            outbox.Add(new OpenApprovalV1(
                ApprovalSubjectModule.TimeTracking,
                ApprovalSubjectType.PunchCorrection,
                correctionId,
                employee,
                ApprovalSubjectKind.PunchCorrection,
                person,
                change.WorkdayDate,
                EffectiveTo: null));
        }

        // IAuditTrail: last, after the facts chained for the worker. The reason stays in its note, never in the audit log (free text).
        foreach (var (withdrawn, from) in withdrawals.Zip(replaced, static (row, pair) => (row, pair.Row.From)))
        {
            await audit.RecordAsync(
                new AuditRecord(WithdrawnAction, nameof(PunchCorrection), withdrawn.Id.ToString("D"))
                {
                    Scope = new JsonObject { ["supersededBy"] = correctionId.ToString("D") },
                    Changes = [AuditChange.Plain("Status", from.ToString(), nameof(CorrectionStatus.Withdrawn))],
                },
                cancellationToken).ConfigureAwait(false);
        }

        await audit.RecordAsync(
            new AuditRecord(requesting ? RequestedAction : ProposedAction, nameof(PunchCorrection), correctionId.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["employeeId"] = employee.Value.ToString("D"),
                    ["targetPunchId"] = change.TargetPunchId?.ToString("D"),
                    ["kind"] = correction.Kind,
                },
                Changes = [AuditChange.Plain("Status", null, correction.Status)],
            },
            cancellationToken).ConfigureAwait(false);

        return new CorrectionProposalResult(
            correctionId,
            correction.Status,
            due is { } dueAt ? PunchViews.InstantText.Format(dueAt) : null,
            Base64Url.EncodeToString(correction.ContentSha256),
            change.OccurredAt is { } at ? new ProposedLocalTime(PunchViews.OffsetText.Format(at.InZone(window.Zone).ToOffsetDateTime())) : null);
    }

    /// <summary>
    /// Withdraws the corrections the new one replaces (RN-160, RN-187), before the new one is saved, since an open one holds the punch
    /// (<c>UQ_PunchCorrection_OpenPerPunch</c>): each one its event <c>Withdrawn</c> by the part its row asks for, with the content the person replaced, and
    /// its entry <c>CorrectionResponded</c>.
    /// </summary>
    private async Task<IReadOnlyList<PunchCorrection>> WithdrawAsync(
        List<(PunchCorrection Correction, CorrectionTransition Row)> replaced,
        Guid employerId,
        UserId person,
        DateTime recordedAt,
        CancellationToken cancellationToken)
    {
        if (replaced.Count == 0)
        {
            return [];
        }

        foreach (var (previous, row) in replaced)
        {
            var withdrawn = new PunchCorrectionEvent
            {
                Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
                CorrectionId = previous.Id,
                EmployeeId = previous.EmployeeId,
                EventType = row.Event.ToString(),
                FromStatus = previous.Status,
                ToStatus = row.To.ToString(),
                ActorRole = row.Actor.ToString(),
                ContentSha256 = previous.ContentSha256,
                RecordedAtUtc = recordedAt,
                ActorUserId = person,
                ActorKind = PunchVocabulary.UserActor,
                OnBehalfOfUserId = null,
            };
            var entry = await ledger.AppendAsync(
                new LedgerFact(previous.EmployeeId, employerId, LedgerEntryTypes.CorrectionResponded, withdrawn.Id, CorrectionLedger.RespondedBody(withdrawn, noteCommitment: null)),
                cancellationToken).ConfigureAwait(false);
            withdrawn.LedgerSeq = entry.Seq;
            context.PunchCorrectionEvents.Add(withdrawn);
            previous.Status = row.To.ToString();
            previous.StatusChangedAtUtc = recordedAt;
        }

        // Saved apart from the new one: an open correction of the punch must be withdrawn in the database before the new one takes its place.
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return [.. replaced.Select(static pair => pair.Correction)];
    }
}
