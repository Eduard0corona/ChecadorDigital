using Jornada.Application;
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

/// <summary>
/// What an acceptance of the worker (RN-161, part 19e) and a resolution by the employer (RN-164, part 19g) share once the step is decided and chained: the
/// value in force of the punch in <c>time.PunchView</c> (RN-162), the change of status of an invalidation (RN-180 <c>InvalidatedByCorrection</c>) with its
/// own entry <c>PunchStatusChanged</c>, or the new punch of an <c>AddPunch</c> (channel <c>Correction</c>) with its entry <c>PunchRecorded</c>; and what the
/// outbox must hear once it commits. The original punch never changes (P-1, INV-05). It runs inside the transaction and under the lock of the worker of
/// the handler that uses it.
/// </summary>
/// <remarks>
/// A correction resolved by the employer is applied as an accepted one, with <c>EmployerResolved</c> as its status in RN-162, so the value in force it gives is
/// <c>IsDisputed</c> (<see cref="EffectiveValue"/>), and so is the punch an <c>AddPunch</c> resolved creates.
/// </remarks>
internal sealed class CorrectionApplier(TimeTrackingDbContext context, IIntegrityLedger ledger, TimeProvider timeProvider)
{
    /// <summary>
    /// The punch of an <c>AddPunch</c> has nowhere to go: at the proposed time the worker had no labour relation in force with the employer of the proposal.
    /// </summary>
    public const string NotApplicable = "CorrectionNotApplicable";

    /// <summary>
    /// The verification of a punch of the channel <c>Correction</c>: no method, so <c>Pass</c> and <c>[]</c>, as a rule that asks for none. The channel is
    /// not evaluated (04 MET-052): the acceptance of the worker, or the justification and the evidence of HR, is its evidence (RN-161, RN-164).
    /// </summary>
    private static readonly PunchVerification NotEvaluated = new(VerificationOutcome.Pass, []);

    /// <summary>
    /// Where the punch of an <c>AddPunch</c> goes (<see cref="PunchDays"/>): the work site, its zone, the zone of reference and the mode of the day of the
    /// worker at the proposed time; null for every other kind. 409 <see cref="NotApplicable"/> when the worker had no labour relation in force then, or one
    /// with another employer than <paramref name="employer"/>, with <paramref name="refusal"/> as its message (to the worker or to HR). Read before anything
    /// is written, so a refusal leaves nothing behind.
    /// </summary>
    public static async Task<Result<PunchDay?>> PlaceAsync(
        IOrganizationQueries organization, ISchedulingQueries scheduling, PunchCorrection correction, Guid employer, string refusal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(correction);
        if (Enum.Parse<CorrectionKind>(correction.Kind) != CorrectionKind.AddPunch)
        {
            return Result.Success<PunchDay?>(null);
        }

        var at = Utc(correction.ProposedOccurredAtUtc ?? throw new InvalidOperationException("An added punch has its time (CK_PunchCorrection_Kind)."));
        var day = await PunchDays.ReadAsync(organization, scheduling, correction.EmployeeId, at, cancellationToken).ConfigureAwait(false);
        return day is null || day.Where.EmployerId != employer
            ? Error.Conflict(NotApplicable, refusal)
            : day;
    }

    /// <summary>
    /// The punch the correction changes: the one it corrects, or the id the punch of an <c>AddPunch</c> takes, decided before the step that applies it is
    /// chained, so the entry of a resolution names it (06 §5.3 <c>appliedPunchId</c>). Pass it to <see cref="ApplyAsync"/>.
    /// </summary>
    public Guid AppliedPunchId(PunchCorrection correction)
    {
        ArgumentNullException.ThrowIfNull(correction);
        return correction.TargetPunchId ?? Guid.CreateVersion7(timeProvider.GetUtcNow());
    }

    /// <summary>
    /// Applies <paramref name="correction"/>, which reaches <paramref name="status"/> (<c>Accepted</c> or <c>EmployerResolved</c>) at <paramref name="recordedAt"/>:
    /// its <c>AppliedAtUtc</c>, and the punch it creates (<paramref name="day"/>, from <see cref="PlaceAsync"/>, with the id <paramref name="punchId"/> from
    /// <see cref="AppliedPunchId"/>) or the value in force of the punch it corrects. The entry of the step that applies it must be in the chain already
    /// (05 §5.5: the response first, then what it causes).
    /// </summary>
    public Task<CorrectionEffect> ApplyAsync(
        PunchCorrection correction, PunchDay? day, CorrectionStatus status, Guid punchId, Guid employer, UserId person, DateTime recordedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(correction);
        if (status is not (CorrectionStatus.Accepted or CorrectionStatus.EmployerResolved))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Only an accepted or a resolved correction changes the value in force (RN-162).");
        }

        if ((day is null) != (correction.TargetPunchId is not null) || (correction.TargetPunchId is { } target && target != punchId))
        {
            throw new ArgumentException("An added punch is placed and takes a new id; a correction of a punch applies to that punch.", nameof(punchId));
        }

        correction.AppliedAtUtc = recordedAt;
        var employee = correction.EmployeeId;
        return day is not null
            ? AddPunchAsync(correction, day, punchId, status == CorrectionStatus.EmployerResolved, employee, employer, person, recordedAt, cancellationToken)
            : ApplyToPunchAsync(
                correction,
                Enum.Parse<CorrectionKind>(correction.Kind),
                punchId,
                status,
                employee,
                employer,
                person,
                recordedAt,
                cancellationToken);
    }

    /// <summary>
    /// Records the punch of an applied <c>AddPunch</c> (RF-COR-001, RN-162): a <c>time.Punch</c> of the channel <c>Correction</c> that names its correction,
    /// with its entry <c>PunchRecorded</c> under the employer of the proposal, and its view, valid and corrected, and disputed when the employer resolved it
    /// (RN-164). Returns what the outbox must hear once it commits.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO:</c> its time is the proposed one, as an estimate without an anchor (<c>Unverifiable</c>, <c>UnanchoredEstimate</c>; RN-007): the worker and
    /// the employer agreed it (or HR resolved it, RN-164), no clock observed it, so it is shown as "estimada" and never as certified, with a window that ends
    /// at the acceptance (or the resolution) and has no start (07 <c>TimeBound</c>). Its receipt and its persistence are that step, and
    /// <c>SyncDelaySeconds</c> the time between.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> it has no envelope, so <c>EnvelopeSha256</c> is the <c>ContentSha256</c> of the correction that was applied, and its
    /// <c>ClientPunchId</c> is its own id, which no client can have used. <c>RecordedByUserId</c> is the person who applied it: the worker who accepted it,
    /// or HR who resolved it. Its zone of capture is the
    /// zone of its work site, inferred (<c>IsCaptureTimeZoneInferred</c>), because nothing was captured.
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> it is not verified (04 MET-052: the channel <c>Correction</c> is not evaluated): <c>Pass</c> with no method, no signal, risk 0, valid.
    /// Its view is <c>IsCorrected</c>, so its workday carries the flag <c>Corrected</c>; and <c>IsDisputed</c> when HR resolved it, so its workday carries
    /// <c>Disputed</c> (RN-164: the whole punch comes from the resolution). A <c>BreakStart</c> carries no type of break, because a correction
    /// proposes none (06 ENT-PunchCorrection): the calculation does not take it as a break (RN-026).
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> the state of the sequence of the worker (<c>time.EmployeePunchState</c>) does not move, as with every other correction: it follows the
    /// punches of the worker as they arrive, and the open workday closes by its own times (RN-005).
    /// </para>
    /// </remarks>
    private async Task<CorrectionEffect> AddPunchAsync(
        PunchCorrection correction, PunchDay day, Guid id, bool resolved, EmployeeId employee, Guid employer, UserId person, DateTime recordedAt,
        CancellationToken cancellationToken)
    {
        var at = DateTime.SpecifyKind(
            correction.ProposedOccurredAtUtc ?? throw new InvalidOperationException("An added punch has its time (CK_PunchCorrection_Kind)."), DateTimeKind.Utc);
        var type = correction.ProposedPunchType ?? throw new InvalidOperationException("An added punch has its type (CK_PunchCorrection_Kind).");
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
            IsDisputed = resolved,
            HasEvidence = false,
            UpdatedAtUtc = recordedAt,
        });
        correction.CreatedPunchId = punch.Id;
        var trusted = Utc(at);
        var date = trusted.InZone(JornadaTzdb.Provider[day.ReferenceZone]).Date;
        return new CorrectionEffect(date, date, StatusChange: null, new CreatedPunchEffect(punch.Id, PunchCodes.TypeOf(type), trusted));
    }

    /// <summary>
    /// Moves the value in force of the punch (<c>time.PunchView</c>) to the original with every applied correction, this one included (RN-162), and records the
    /// change of status of an invalidation. Returns what the outbox must hear once it commits.
    /// </summary>
    private async Task<CorrectionEffect> ApplyToPunchAsync(
        PunchCorrection correction, CorrectionKind kind, Guid punchId, CorrectionStatus status, EmployeeId employee, Guid employer, UserId person, DateTime recordedAt,
        CancellationToken cancellationToken)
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
                status.ToString(), recordedAt));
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
            return new CorrectionEffect(first, last, StatusChange: null, Created: null);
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
        return new CorrectionEffect(before, after, new StatusChangeEffect(punchId, from, to, view.EffectiveOccurredAtUtc, punch.ReferenceTimeZone), Created: null);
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
    internal sealed record StatusChangeEffect(Guid PunchId, PunchStatus From, PunchStatus To, DateTime EffectiveAtUtc, string? ReferenceTimeZone);

    /// <summary>The punch an <c>AddPunch</c> created, for <see cref="PunchRecordedV1"/>.</summary>
    internal sealed record CreatedPunchEffect(Guid PunchId, PunchType Type, Instant At);

    /// <summary>
    /// What the outbox hears after an acceptance or a resolution: the days whose workdays read the punch, before and after, or the change of status of an
    /// invalidation.
    /// </summary>
    /// <param name="First">
    /// The earliest of the local dates of the value in force before and after and of the workday dates involved (of the new punch, for an <c>AddPunch</c>).
    /// </param>
    /// <param name="Last">The latest one.</param>
    /// <param name="StatusChange">The change of status of an invalidation; null for every other kind.</param>
    /// <param name="Created">The punch an <c>AddPunch</c> created; null for every other kind.</param>
    internal sealed record CorrectionEffect(LocalDate First, LocalDate Last, StatusChangeEffect? StatusChange, CreatedPunchEffect? Created)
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
