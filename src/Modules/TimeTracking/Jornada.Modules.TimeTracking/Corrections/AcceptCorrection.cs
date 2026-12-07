using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>The body of <c>POST /corrections/{correctionId}/accept</c> (07 API-Corrections): the <c>contentSha256</c> of the version the worker saw (RN-161).</summary>
/// <param name="ContentSha256">The SHA-256 of the canonical content of the correction, in base64url without padding, as <c>POST /corrections</c> gave it.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CorrectionAcceptanceRequest(string? ContentSha256);

/// <summary>The acceptance of a correction (07: "corrección <c>Accepted</c> con <c>appliedAt</c> y, para <c>AddPunch</c>, <c>createdPunchId</c>").</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EventId">The <c>PunchCorrectionEvent</c> <c>Accepted</c>; also the source of its entry <c>CorrectionResponded</c> in the chain of the worker.</param>
/// <param name="FromStatus">The status it had: <c>PendingEmployee</c>.</param>
/// <param name="Status">The status it has now: <c>Accepted</c>.</param>
/// <param name="RecordedAt">When the worker accepted it, by the trusted clock of the server (RFC 3339 UTC with milliseconds).</param>
/// <param name="AppliedAt">When it took effect in the value in force of the punch (RN-162): the same instant, because accepting applies it.</param>
/// <param name="CreatedPunchId">The punch an <c>AddPunch</c> created (channel <c>Correction</c>); null for every other kind.</param>
internal sealed record CorrectionAcceptance(
    Guid CorrectionId, Guid EventId, string FromStatus, string Status, string RecordedAt, string AppliedAt, Guid? CreatedPunchId);

/// <summary>The worker accepts a proposal of the employer about their record (07 <c>POST /corrections/{correctionId}/accept</c>; RN-161, RN-187).</summary>
/// <param name="Person">The authenticated person who accepts it: the worker whose record it corrects.</param>
/// <param name="CorrectionId">The correction.</param>
/// <param name="ContentSha256">The <c>contentSha256</c> of the version they saw, as it came in the body.</param>
/// <param name="AuthenticatedAt">When the person authenticated (<c>auth_time</c>), for <c>Correction.reauth_on_accept</c>; null when the session does not say.</param>
internal sealed record AcceptCorrectionCommand(UserId Person, Guid CorrectionId, string? ContentSha256, Instant? AuthenticatedAt) : ICommand<CorrectionAcceptance>;

/// <summary>The shape of the <c>contentSha256</c> of an acceptance: 32 bytes in base64url without padding, in its only form.</summary>
internal sealed class AcceptCorrectionValidator : IValidator<AcceptCorrectionCommand>
{
    /// <summary>The name of the hash in the body.</summary>
    public const string ContentField = "contentSha256";

    public IReadOnlyList<Error> Validate(AcceptCorrectionCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (string.IsNullOrWhiteSpace(instance.ContentSha256))
        {
            return [CorrectionProposals.Invalid(ContentField, "Indica el contentSha256 de la versión de la corrección que aceptas.")];
        }

        return Sha256Of(instance.ContentSha256) is null
            ? [CorrectionProposals.Invalid(ContentField, "Debe ser un SHA-256 en base64url sin relleno, como lo dio la corrección.")]
            : [];
    }

    /// <summary>
    /// The 32 bytes of <paramref name="text"/>; null unless it is their base64url without padding, in the one form an encoder writes (43 characters, without
    /// spaces, and the last one without stray bits), so the same hash has one text.
    /// </summary>
    public static byte[]? Sha256Of(string? text)
    {
        if (text is not { Length: 43 })
        {
            return null;
        }

        // The overload with a status: the one with "Try" throws on a character outside the alphabet.
        var bytes = new byte[SHA256.HashSizeInBytes];
        return Base64Url.DecodeFromChars(text, bytes, out var consumed, out var written) == OperationStatus.Done
            && consumed == text.Length && written == bytes.Length
            && string.Equals(Base64Url.EncodeToString(bytes), text, StringComparison.Ordinal)
                ? bytes
                : null;
    }
}

/// <summary>
/// Keeps the acceptance of the worker in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>):
/// <list type="number">
/// <item>the evidence of RN-161: the event <c>Accepted</c> with the <c>contentSha256</c> the worker saw, the trusted time, the commitment to the address
/// they accepted from (<c>IpCommitment</c>, with the same salt as the entry of the audit log, which keeps the address for a year) and, when
/// <c>Correction.reauth_on_accept</c> asked for it, the time of their recent authentication (<c>ReauthAtUtc</c>);</item>
/// <item>the entry <c>CorrectionResponded</c> in the chain of the worker, and the correction <c>Accepted</c> with its <c>AppliedAtUtc</c>;</item>
/// <item>the value in force of the punch in <c>time.PunchView</c> (RN-162): its effective time and type, <c>IsCorrected</c> and <c>IsDisputed</c>, from the
/// original and every applied correction; an <c>InvalidatePunch</c> also changes its status (RN-180 <c>InvalidatedByCorrection</c>), with its
/// <c>PunchStatusChange</c> and its own entry <c>PunchStatusChanged</c>, after the response;</item>
/// <item><see cref="CorrectionRespondedV1"/>, and what the days of the punch need to be recalculated (<see cref="WorkdayInputsChangedV1"/>, or the events
/// of a change of status); and the entry of the audit log, last.</item>
/// </list>
/// The original punch never changes (P-1, INV-05): only the projection of its value in force does.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> as for a rejection, a correction of another worker, or one that does not exist, is 404 (07 §2.3); a time to answer that ran out is 409
/// <see cref="CorrectionWindow.InvalidStateTransition"/> even before <c>CorrectionDeadlineJob</c> (part 19f) records <c>NoResponse</c>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the order of the answers is the state first (409 when the correction no longer waits for the worker), then the content (409
/// <see cref="ContentMismatch"/>), then the kind, then the recent authentication (401 <see cref="ReauthenticationRequired"/>): an authentication asked for
/// only when it is the one thing missing.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an <c>AddPunch</c> and a <c>ReassignWorkdayDate</c> are not accepted yet: 409 <see cref="KindNotYetApplicable"/>, and the correction stays
/// <c>PendingEmployee</c>. The punch an <c>AddPunch</c> creates, with its channel <c>Correction</c> and its entry <c>PunchRecorded</c>, is part 19e-2, and
/// the workday a <c>ReassignWorkdayDate</c> gives is read by the calculation from part 19e-3: until then accepting them would record a value that the
/// calculation does not follow.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a policy that cannot be read (the worker is not placed on the date of the workday any more) asks for the recent authentication: the check
/// fails closed. The web carries no device id, so <c>DeviceId</c> is null; the mobile app will send its own once it answers corrections.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an <c>auth_time</c> ahead of the clock of the API, within <see cref="RecentAuthenticationWindow.ClockSkew"/>, counts as recent and is
/// kept as the time of the acceptance: the evidence never dates the authentication after the act it allows (<c>CK_PunchCorrectionEvent_ReauthAtUtc</c>),
/// and the trusted time is the one of the API.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an acceptance does not touch <c>time.EmployeePunchState</c>: the punch path keeps reading the last punch as it was recorded (type and
/// trusted time, its step of RN-022 and its open workday of RN-005). Putting the value in force there needs the sequence of the worker played again, with
/// the schedule and the policies of each day, under this lock. Until then a correction of the last punch can give the next punch an <c>OutOfSequence</c>
/// or a <c>NearDuplicate</c> it would not have against the value in force: a signal, never a punch lost (D18), and the calculation groups the values in
/// force (RN-162).
/// </para>
/// </remarks>
internal sealed class AcceptCorrectionHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IOrganizationQueries organization,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IAuditActorAccessor actor,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<AcceptCorrectionCommand, CorrectionAcceptance>
{
    /// <summary>The action of 06 ENT-AuditEntry for an acceptance of the worker.</summary>
    public const string AcceptedAction = "CorrectionAccepted";

    /// <summary>07 §1.3: the <c>contentSha256</c> sent is not that of the version in force (what the worker saw changed).</summary>
    public const string ContentMismatch = "CorrectionContentMismatch";

    /// <summary>A kind of correction whose effect this version does not apply yet (<c>AddPunch</c>, <c>ReassignWorkdayDate</c>).</summary>
    public const string KindNotYetApplicable = "CorrectionKindNotYetApplicable";

    /// <summary>07 §1.3, §2.2: the policy asks for an authentication within the last 10 minutes (05 §8.3).</summary>
    public const string ReauthenticationRequired = "ReauthenticationRequired";

    public async Task<Result<CorrectionAcceptance>> Handle(AcceptCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var seen = AcceptCorrectionValidator.Sha256Of(command.ContentSha256)
            ?? throw new InvalidOperationException("The validator admitted an acceptance without a valid contentSha256.");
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

        var actors = CorrectionActors.AffectedEmployee | (correction.ProposedByUserId == command.Person ? CorrectionActors.Proposer : CorrectionActors.None);
        var decision = CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(correction.Origin), CorrectionAction.Accept, actors);
        if (decision.Transition is not { } row)
        {
            return CorrectionAnswers.Refused(decision.Verdict);
        }

        if (!CryptographicOperations.FixedTimeEquals(seen, correction.ContentSha256))
        {
            return Error.Conflict(ContentMismatch, "La corrección cambió desde que la consultaste: revisa la versión vigente antes de aceptarla.");
        }

        var kind = Enum.Parse<CorrectionKind>(correction.Kind);
        if (kind is not (CorrectionKind.ChangeTime or CorrectionKind.ChangeType or CorrectionKind.InvalidatePunch) || correction.TargetPunchId is not { } punchId)
        {
            return Error.Conflict(KindNotYetApplicable, "Este tipo de corrección todavía no se puede aceptar.");
        }

        var policies = await organization.GetCorrectionPoliciesAsync(employee, LocalDate.FromDateOnly(correction.WorkdayDate), cancellationToken).ConfigureAwait(false);
        var reauthRequired = policies is not { ReauthOnAccept: false };
        if (reauthRequired && !RecentAuthenticationWindow.IsRecent(command.AuthenticatedAt, now))
        {
            return Error.Unauthorized(
                ReauthenticationRequired, "Aceptar esta corrección requiere que te hayas autenticado en los últimos 10 minutos: vuelve a autenticarte y repítela.");
        }

        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var accepted = CorrectionAnswers.Event(correction, row, command.Person, recordedAt, timeProvider);
        var salt = RandomNumberGenerator.GetBytes(PunchNetworks.SaltLength);
        accepted.IpCommitment = actor.Current.IpAddress is { } address ? PunchNetworks.Commitment(salt, address) : null;
        accepted.ReauthAtUtc = reauthRequired && command.AuthenticatedAt is { } authenticatedAt
            ? authenticatedAt.ToDateTimeUtc() is var at && at < recordedAt ? at : recordedAt
            : null;
        accepted.DeviceId = null;
        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);

        // 05 §5.5: the response first, then the change of status it causes; every row commits with its entry or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.CorrectionResponded, accepted.Id, CorrectionLedger.RespondedBody(accepted, noteCommitment: null)),
            cancellationToken).ConfigureAwait(false);
        accepted.LedgerSeq = entry.Seq;
        correction.AppliedAtUtc = recordedAt;
        var effect = await ApplyToPunchAsync(correction, kind, punchId, employee, employer, command.Person, recordedAt, cancellationToken).ConfigureAwait(false);
        await CorrectionAnswers.ApplyAsync(context, correction, accepted, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new CorrectionRespondedV1(correction.Id, employee, LocalDate.FromDateOnly(correction.WorkdayDate), CorrectionLedger.CodeOf(row.To)));
        effect.Publish(outbox, employee);

        // IAuditTrail: last, after the facts chained for the worker, with the salt of the commitment of the event (RN-161).
        await audit.RecordAsync(
            new AuditRecord(AcceptedAction, nameof(PunchCorrection), correction.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
                IpSalt = salt,
            },
            cancellationToken).ConfigureAwait(false);
        var appliedAt = PunchViews.InstantText.Format(Instant.FromDateTimeUtc(recordedAt));
        return new CorrectionAcceptance(correction.Id, accepted.Id, row.From.ToString(), row.To.ToString(), appliedAt, appliedAt, CreatedPunchId: null);
    }

    /// <summary>
    /// Moves the value in force of the punch (<c>time.PunchView</c>) to the original with every applied correction, this one included (RN-162), and records the
    /// change of status of an invalidation. Returns what the outbox must hear once it commits.
    /// </summary>
    private async Task<PunchEffect> ApplyToPunchAsync(
        PunchCorrection correction, CorrectionKind kind, Guid punchId, EmployeeId employee, Guid employer, UserId person, DateTime recordedAt, CancellationToken cancellationToken)
    {
        var punch = await context.Punches.AsNoTracking()
            .Where(row => row.Id == punchId && row.LedgerSeq != null)
            .Select(static row => new { row.PunchType, row.TrustedOccurredAtUtc, row.ReferenceTimeZone })
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        var view = await context.PunchViews.SingleAsync(row => row.PunchId == punchId, cancellationToken).ConfigureAwait(false);
        var others = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.TargetPunchId == punchId && row.AppliedAtUtc != null && row.Id != correction.Id)
            .Select(static row => new { row.Id, row.Kind, row.ProposedPunchType, row.ProposedOccurredAtUtc, row.ProposedWorkdayDate, row.Status, row.AppliedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var applied = others
            .Select(static other => Applied(other.Id, other.Kind, other.ProposedPunchType, other.ProposedOccurredAtUtc, other.ProposedWorkdayDate, other.Status, other.AppliedAtUtc!.Value))
            .Append(Applied(
                correction.Id, correction.Kind, correction.ProposedPunchType, correction.ProposedOccurredAtUtc, correction.ProposedWorkdayDate,
                CorrectionStatus.Accepted.ToString(), recordedAt));
        var original = new PunchValue(Enum.Parse<PunchType>(punch.PunchType), Utc(punch.TrustedOccurredAtUtc), WorkdayDate: null, Invalidated: false);
        var effective = EffectiveValue.Of(original, applied);

        var zone = JornadaTzdb.Provider[punch.ReferenceTimeZone ?? throw new InvalidOperationException("A canonical punch has its reference zone.")];
        var before = Utc(view.EffectiveOccurredAtUtc).InZone(zone).Date;
        var after = effective.Value.At.InZone(zone).Date;
        view.EffectiveOccurredAtUtc = effective.Value.At.ToDateTimeUtc();
        view.EffectivePunchType = effective.Value.Type.ToString();
        view.WorkdayDate = effective.Value.WorkdayDate?.ToDateOnly();
        view.IsCorrected = effective.Corrected;
        view.IsDisputed = effective.Disputed;
        view.UpdatedAtUtc = recordedAt;
        if (kind != CorrectionKind.InvalidatePunch)
        {
            return new PunchEffect(Earliest(before, after), Latest(before, after), StatusChange: null);
        }

        var from = Enum.Parse<PunchStatus>(view.CurrentStatus);
        var to = PunchStatusMachine.Next(from, PunchStatusChangeReason.InvalidatedByCorrection)
            ?? throw new InvalidOperationException("A punch with an open correction is not invalidated: a proposal on an invalidated punch is refused.");
        var change = new PunchStatusChange
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            PunchId = punchId,
            EmployeeId = employee,
            FromStatus = from.ToString(),
            ToStatus = to.ToString(),
            Reason = PunchStatusChangeReason.InvalidatedByCorrection.ToString(),
            ReferenceId = correction.Id,
            NoteId = null,
            RecordedAtUtc = recordedAt,
            ActorUserId = person,
            ActorKind = PunchVocabulary.UserActor,
            OnBehalfOfUserId = null,
        };
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.PunchStatusChanged, change.Id, PunchLedger.PunchStatusChangedBody(change, noteCommitment: null)),
            cancellationToken).ConfigureAwait(false);
        change.LedgerSeq = entry.Seq;
        context.PunchStatusChanges.Add(change);
        view.CurrentStatus = to.ToString();
        view.StatusReasonCode = null;
        return new PunchEffect(before, after, new StatusChangeEffect(punchId, from, to, view.EffectiveOccurredAtUtc, punch.ReferenceTimeZone));
    }

    private static AppliedCorrection Applied(
        Guid id, string kind, string? type, DateTime? occurredAtUtc, DateOnly? workdayDate, string status, DateTime appliedAtUtc) =>
        new(
            id,
            Enum.Parse<CorrectionKind>(kind),
            type is null ? null : Enum.Parse<PunchType>(type),
            occurredAtUtc is { } at ? Utc(at) : null,
            workdayDate is { } date ? LocalDate.FromDateOnly(date) : null,
            EmployerResolved: string.Equals(status, nameof(CorrectionStatus.EmployerResolved), StringComparison.Ordinal),
            Utc(appliedAtUtc));

    private static Instant Utc(DateTime value) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static LocalDate Earliest(LocalDate one, LocalDate other) => one <= other ? one : other;

    private static LocalDate Latest(LocalDate one, LocalDate other) => one >= other ? one : other;

    /// <summary>A change of status that an invalidation caused, for <see cref="PunchStatusEvents"/>.</summary>
    private sealed record StatusChangeEffect(Guid PunchId, PunchStatus From, PunchStatus To, DateTime EffectiveAtUtc, string? ReferenceTimeZone);

    /// <summary>What the outbox hears after an acceptance: the days whose workdays read the punch, before and after, or the change of status of an invalidation.</summary>
    /// <param name="First">The local date of the value in force before or after, the earlier.</param>
    /// <param name="Last">The later one.</param>
    /// <param name="StatusChange">The change of status of an invalidation; null for a change of time or type.</param>
    private sealed record PunchEffect(LocalDate First, LocalDate Last, StatusChangeEffect? StatusChange)
    {
        /// <summary>
        /// A change of status publishes what every change of status publishes (<see cref="PunchStatusEvents"/>: the days of the punch around its time). A change
        /// of time or type publishes <see cref="WorkdayInputsChange.CorrectionApplied"/> for the days of the old and the new value, and the day before and after
        /// each (RN-004), so the workday it leaves and the one it reaches are recalculated.
        /// </summary>
        public void Publish(IOutbox outbox, EmployeeId employee)
        {
            if (StatusChange is { } change)
            {
                PunchStatusEvents.Add(
                    outbox, change.PunchId, employee, change.From, change.To, PunchStatusChangeReason.InvalidatedByCorrection, change.EffectiveAtUtc, change.ReferenceTimeZone);
                return;
            }

            outbox.Add(new WorkdayInputsChangedV1(employee, First.PlusDays(-1), Last.PlusDays(1), WorkdayInputsChange.CorrectionApplied));
        }
    }
}
