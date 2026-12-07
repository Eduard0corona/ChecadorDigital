using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Scheduling.Contracts;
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
/// <item>for an <c>AddPunch</c>, instead, a new punch of the channel <c>Correction</c> (part 19e-2, RF-COR-001): its entry <c>PunchRecorded</c> after the
/// response, the <c>time.Punch</c> that names its correction, its view and the <c>CreatedPunchId</c> of the correction;</item>
/// <item><see cref="CorrectionRespondedV1"/>, <see cref="PunchRecordedV1"/> for a new punch, and what the days of the punch need to be recalculated
/// (<see cref="WorkdayInputsChangedV1"/>, or the events of a change of status); and the entry of the audit log, last.</item>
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
/// A <c>ReassignWorkdayDate</c> (part 19e-3) leaves the date it gives in <c>PunchView.WorkdayDate</c>, which the calculation follows
/// (<see cref="ITimeTrackingQueries.GetPunchesInForceAsync"/>). <c>SUPUESTO:</c> that column holds only the date a correction gave; the calculation keeps
/// its own in <c>att.WorkdayRecord</c> and never writes it there.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the punch of an <c>AddPunch</c> is placed where the worker was at the proposed time (<see cref="PunchDays"/>: the work site, its zone, the
/// zone of reference and the mode of the day). When the worker had no labour relation in force then, or one with another employer than that of the proposal
/// (a termination or a transfer recorded after it), it is 409 <see cref="NotApplicable"/> and the correction stays <c>PendingEmployee</c>: the worker may
/// still reject it.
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
    ISchedulingQueries scheduling,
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

    /// <summary>
    /// The punch of an <c>AddPunch</c> has nowhere to go: at the proposed time the worker had no labour relation in force with the employer of the proposal.
    /// </summary>
    public const string NotApplicable = "CorrectionNotApplicable";

    /// <summary>
    /// The verification of a punch of the channel <c>Correction</c>: no method, so <c>Pass</c> and <c>[]</c>, as a rule that asks for none. The channel is
    /// not evaluated (04 MET-052): the acceptance of the worker is its evidence (RN-161).
    /// </summary>
    private static readonly PunchVerification NotEvaluated = new(VerificationOutcome.Pass, []);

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
        var policies = await organization.GetCorrectionPoliciesAsync(employee, LocalDate.FromDateOnly(correction.WorkdayDate), cancellationToken).ConfigureAwait(false);
        var reauthRequired = policies is not { ReauthOnAccept: false };
        if (reauthRequired && !RecentAuthenticationWindow.IsRecent(command.AuthenticatedAt, now))
        {
            return Error.Unauthorized(
                ReauthenticationRequired, "Aceptar esta corrección requiere que te hayas autenticado en los últimos 10 minutos: vuelve a autenticarte y repítela.");
        }

        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);
        PunchDay? day = null;
        if (kind == CorrectionKind.AddPunch)
        {
            var at = Utc(correction.ProposedOccurredAtUtc ?? throw new InvalidOperationException("An added punch has its time (CK_PunchCorrection_Kind)."));
            day = await PunchDays.ReadAsync(organization, scheduling, employee, at, cancellationToken).ConfigureAwait(false);
            if (day is null || day.Where.EmployerId != employer)
            {
                return Error.Conflict(
                    NotApplicable, "A la hora propuesta ya no tenías relación laboral vigente con ese empleador: la corrección no se puede aplicar.");
            }
        }

        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var accepted = CorrectionAnswers.Event(correction, row, command.Person, recordedAt, timeProvider);
        var salt = RandomNumberGenerator.GetBytes(PunchNetworks.SaltLength);
        accepted.IpCommitment = actor.Current.IpAddress is { } address ? PunchNetworks.Commitment(salt, address) : null;
        accepted.ReauthAtUtc = reauthRequired && command.AuthenticatedAt is { } authenticatedAt
            ? authenticatedAt.ToDateTimeUtc() is var authenticated && authenticated < recordedAt ? authenticated : recordedAt
            : null;
        accepted.DeviceId = null;

        // 05 §5.5: the response first, then the change of status it causes; every row commits with its entry or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.CorrectionResponded, accepted.Id, CorrectionLedger.RespondedBody(accepted, noteCommitment: null)),
            cancellationToken).ConfigureAwait(false);
        accepted.LedgerSeq = entry.Seq;
        correction.AppliedAtUtc = recordedAt;
        var effect = day is not null
            ? await AddPunchAsync(correction, day, employee, employer, command.Person, recordedAt, cancellationToken).ConfigureAwait(false)
            : await ApplyToPunchAsync(
                correction,
                kind,
                correction.TargetPunchId ?? throw new InvalidOperationException("A correction of a punch names it (CK_PunchCorrection_Kind)."),
                employee,
                employer,
                command.Person,
                recordedAt,
                cancellationToken).ConfigureAwait(false);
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
        return new CorrectionAcceptance(correction.Id, accepted.Id, row.From.ToString(), row.To.ToString(), appliedAt, appliedAt, effect.Created?.PunchId);
    }

    /// <summary>
    /// Records the punch of an accepted <c>AddPunch</c> (RF-COR-001, RN-162): a <c>time.Punch</c> of the channel <c>Correction</c> that names its correction,
    /// with its entry <c>PunchRecorded</c> under the employer of the proposal, and its view, valid and corrected. Returns what the outbox must hear once it
    /// commits.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO:</c> its time is the proposed one, as an estimate without an anchor (<c>Unverifiable</c>, <c>UnanchoredEstimate</c>; RN-007): the worker and
    /// the employer agreed it, no clock observed it, so it is shown as "estimada" and never as certified, with a window that ends at the acceptance and has no
    /// start (07 <c>TimeBound</c>). Its receipt and its persistence are the acceptance, and <c>SyncDelaySeconds</c> the time between.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> it has no envelope, so <c>EnvelopeSha256</c> is the <c>ContentSha256</c> of the correction the worker accepted, and its
    /// <c>ClientPunchId</c> is its own id, which no client can have used. <c>RecordedByUserId</c> is the worker who accepted it. Its zone of capture is the
    /// zone of its work site, inferred (<c>IsCaptureTimeZoneInferred</c>), because nothing was captured.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> it is not verified (04 MET-052: the channel <c>Correction</c> is not evaluated): <c>Pass</c> with no method, no signal, risk 0, valid.
    /// Its view is <c>IsCorrected</c>, so its workday carries the flag <c>Corrected</c>. A <c>BreakStart</c> carries no type of break, because a correction
    /// proposes none (06 ENT-PunchCorrection): the calculation does not take it as a break (RN-026).
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> the state of the sequence of the worker (<c>time.EmployeePunchState</c>) does not move, as with every other correction: it follows the
    /// punches of the worker as they arrive, and the open workday closes by its own times (RN-005).
    /// </para>
    /// </remarks>
    private async Task<PunchEffect> AddPunchAsync(
        PunchCorrection correction, PunchDay day, EmployeeId employee, Guid employer, UserId person, DateTime recordedAt, CancellationToken cancellationToken)
    {
        var at = DateTime.SpecifyKind(
            correction.ProposedOccurredAtUtc ?? throw new InvalidOperationException("An added punch has its time (CK_PunchCorrection_Kind)."), DateTimeKind.Utc);
        var type = correction.ProposedPunchType ?? throw new InvalidOperationException("An added punch has its type (CK_PunchCorrection_Kind).");
        var id = Guid.CreateVersion7(timeProvider.GetUtcNow());
        var punch = new Punch
        {
            Id = id,
            EmployeeId = employee,
            EmployerId = employer,
            WorkSiteId = day.Where.WorkSiteId,
            ClientPunchId = id,
            PunchType = type,
            BreakType = null,
            Channel = PunchVocabulary.CorrectionChannel,
            CapturedOffline = false,
            TrustedOccurredAtUtc = at,
            TrustedTimeSource = PunchVocabulary.Unverifiable,
            ReceivedAtUtc = recordedAt,
            DeviceWallClock = null,
            TimeEvidenceStatus = PunchVocabulary.UnanchoredEstimate,
            CaptureTimeZone = day.Where.TimeZone,
            RecordedByUserId = person,
            AppVersion = null,
            RecordedAtUtc = recordedAt,
            Folio = Folio.Of(id),
            ClockSkewSeconds = null,
            SyncDelaySeconds = checked((int)((recordedAt - at).Ticks / TimeSpan.TicksPerSecond)),
            IsCaptureTimeZoneInferred = true,
            ReferenceTimeZone = day.ReferenceZone,
            WorkMode = day.Mode.ToString(),
            VerificationOutcome = NotEvaluated.Outcome.ToString(),
            MethodResultsJson = NotEvaluated.Json(),
            InitialStatus = nameof(PunchStatus.Valid),
            InitialRiskScore = 0,
            JustificationRequired = false,
            EnvelopeSha256 = correction.ContentSha256,
            CorrectionId = correction.Id,
        };

        // 05 §5.5: after the response that causes it, so the punch carries its seq; everything commits together or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.PunchRecorded, punch.Id, PunchLedger.PunchRecordedBody(punch, NotEvaluated, [], ipCheck: null)),
            cancellationToken).ConfigureAwait(false);
        punch.LedgerSeq = entry.Seq;
        context.Punches.Add(punch);
        context.PunchViews.Add(new PunchView
        {
            PunchId = punch.Id,
            EmployeeId = employee,
            OriginalOccurredAtUtc = at,
            EffectiveOccurredAtUtc = at,
            EffectivePunchType = type,
            WorkdayDate = null,
            CurrentStatus = nameof(PunchStatus.Valid),
            StatusReasonCode = null,
            RiskScore = 0,
            MaxSeverity = null,
            IsCorrected = true,
            IsDisputed = false,
            HasEvidence = false,
            UpdatedAtUtc = recordedAt,
        });
        correction.CreatedPunchId = punch.Id;
        var trusted = Utc(at);
        var date = trusted.InZone(JornadaTzdb.Provider[day.ReferenceZone]).Date;
        return new PunchEffect(date, date, StatusChange: null, new CreatedPunchEffect(punch.Id, PunchCodes.TypeOf(type), trusted));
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

        // The workdays the punch leaves and reaches: those of its local dates before and after and, for a date a correction gave it, those of the date it
        // had, the one it gets and the workday it was proposed on (RN-004, RN-160).
        LocalDate?[] dates = [before, after, view.WorkdayDate is { } had ? LocalDate.FromDateOnly(had) : null, effective.Value.WorkdayDate,
            kind == CorrectionKind.ReassignWorkdayDate ? LocalDate.FromDateOnly(correction.WorkdayDate) : null];
        var first = dates.OfType<LocalDate>().Min();
        var last = dates.OfType<LocalDate>().Max();
        view.EffectiveOccurredAtUtc = effective.Value.At.ToDateTimeUtc();
        view.EffectivePunchType = effective.Value.Type.ToString();
        view.WorkdayDate = effective.Value.WorkdayDate?.ToDateOnly();
        view.IsCorrected = effective.Corrected;
        view.IsDisputed = effective.Disputed;
        view.UpdatedAtUtc = recordedAt;
        if (kind != CorrectionKind.InvalidatePunch)
        {
            return new PunchEffect(first, last, StatusChange: null, Created: null);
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
        return new PunchEffect(before, after, new StatusChangeEffect(punchId, from, to, view.EffectiveOccurredAtUtc, punch.ReferenceTimeZone), Created: null);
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

    /// <summary>A change of status that an invalidation caused, for <see cref="PunchStatusEvents"/>.</summary>
    private sealed record StatusChangeEffect(Guid PunchId, PunchStatus From, PunchStatus To, DateTime EffectiveAtUtc, string? ReferenceTimeZone);

    /// <summary>The punch an <c>AddPunch</c> created, for <see cref="PunchRecordedV1"/>.</summary>
    private sealed record CreatedPunchEffect(Guid PunchId, PunchType Type, Instant At);

    /// <summary>What the outbox hears after an acceptance: the days whose workdays read the punch, before and after, or the change of status of an invalidation.</summary>
    /// <param name="First">
    /// The earliest of the local dates of the value in force before and after and of the workday dates involved (of the new punch, for an <c>AddPunch</c>).
    /// </param>
    /// <param name="Last">The latest one.</param>
    /// <param name="StatusChange">The change of status of an invalidation; null for every other kind.</param>
    /// <param name="Created">The punch an <c>AddPunch</c> created; null for every other kind.</param>
    private sealed record PunchEffect(LocalDate First, LocalDate Last, StatusChangeEffect? StatusChange, CreatedPunchEffect? Created)
    {
        /// <summary>
        /// A change of status publishes what every change of status publishes (<see cref="PunchStatusEvents"/>: the days of the punch around its time). A change
        /// of time, type or workday date publishes <see cref="WorkdayInputsChange.CorrectionApplied"/> for the days of the old and the new value (and of the
        /// old and the new workday date), and the day before and after each (RN-004), so the workday it leaves and the one it reaches are recalculated. A new punch publishes <see cref="PunchRecordedV1"/> (channel
        /// <c>Correction</c>, valid, online) first, then the same for its day.
        /// </summary>
        public void Publish(IOutbox outbox, EmployeeId employee)
        {
            if (StatusChange is { } change)
            {
                PunchStatusEvents.Add(
                    outbox, change.PunchId, employee, change.From, change.To, PunchStatusChangeReason.InvalidatedByCorrection, change.EffectiveAtUtc, change.ReferenceTimeZone);
                return;
            }

            if (Created is { } created)
            {
                outbox.Add(new PunchRecordedV1(
                    created.PunchId, employee, PunchCodes.CodeOf(created.Type), created.At, PunchCodes.CodeOf(PunchStatus.Valid), PunchChannelCode.Correction, Offline: false));
            }

            outbox.Add(new WorkdayInputsChangedV1(employee, First.PlusDays(-1), Last.PlusDays(1), WorkdayInputsChange.CorrectionApplied));
        }
    }
}
