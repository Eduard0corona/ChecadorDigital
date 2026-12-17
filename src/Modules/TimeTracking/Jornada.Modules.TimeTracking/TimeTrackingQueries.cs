using Jornada.Infrastructure.Encryption;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking;

/// <summary>
/// The queries of TimeTracking for other modules (<see cref="ITimeTrackingQueries"/>), over the tables of the module in the tenant of the scope (the EF
/// filter and the RLS).
/// </summary>
/// <param name="database">The context of the <c>time</c> schema.</param>
/// <param name="encryptor">Decrypts the coordinates an export asks for.</param>
/// <param name="clock">The clock of the retention of the coordinates.</param>
internal sealed class TimeTrackingQueries(TimeTrackingDbContext database, IFieldEncryptor encryptor, IClock clock) : ITimeTrackingQueries
{
    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken)
    {
        var rows = await InForce(employee, interval)
            .Select(static row => new InForceColumns
            {
                PunchId = row.View.PunchId,
                EffectivePunchType = row.View.EffectivePunchType,
                EffectiveOccurredAtUtc = row.View.EffectiveOccurredAtUtc,
                ReceivedAtUtc = row.Punch.ReceivedAtUtc,
                CurrentStatus = row.View.CurrentStatus,
                IsCorrected = row.View.IsCorrected,
                IsDisputed = row.View.IsDisputed,
                BreakType = row.Punch.BreakType,
                WorkdayDate = row.View.WorkdayDate,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(static row => row.ToPunch())];
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
        EmployeeId employee,
        Interval interval,
        bool withCoordinates,
        CancellationToken cancellationToken)
    {
        var rows = await InForce(employee, interval)
            .Select(static row => new ExportColumns
            {
                InForce = new InForceColumns
                {
                    PunchId = row.View.PunchId,
                    EffectivePunchType = row.View.EffectivePunchType,
                    EffectiveOccurredAtUtc = row.View.EffectiveOccurredAtUtc,
                    ReceivedAtUtc = row.Punch.ReceivedAtUtc,
                    CurrentStatus = row.View.CurrentStatus,
                    IsCorrected = row.View.IsCorrected,
                    IsDisputed = row.View.IsDisputed,
                    BreakType = row.Punch.BreakType,
                    WorkdayDate = row.View.WorkdayDate,
                },
                Folio = row.Punch.Folio,
                EmployerId = row.Punch.EmployerId,
                WorkSiteId = row.Punch.WorkSiteId,
                CaptureTimeZone = row.Punch.CaptureTimeZone,
                ReferenceTimeZone = row.Punch.ReferenceTimeZone,
                DeviceWallClock = row.Punch.DeviceWallClock,
                TrustedTimeSource = row.Punch.TrustedTimeSource,
                TimeEvidenceStatus = row.Punch.TimeEvidenceStatus,
                CapturedOffline = row.Punch.CapturedOffline,
                Channel = row.Punch.Channel,
                VerificationOutcome = row.Punch.VerificationOutcome,
                MunicipalityCode = row.Punch.MunicipalityCode,
                GeofenceResult = row.Punch.GeofenceResult,
                LedgerSeq = row.Punch.LedgerSeq,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // The readings are not even read unless the export asked for them (RF-AUT-002 CA2).
        var readings = withCoordinates ? await ReadingsAsync(employee, interval, cancellationToken).ConfigureAwait(false) : null;
        var punches = new List<PunchForExport>(rows.Count);
        foreach (var row in rows)
        {
            var coordinates = readings is not null && readings.TryGetValue(row.InForce.PunchId, out var reading)
                ? await CoordinatesAsync(row.InForce.PunchId, reading, cancellationToken).ConfigureAwait(false)
                : null;

            // A punch with a view is canonical (CK_Punch_Canonical): its folio, relation, zone, outcome and seq are all filled.
            punches.Add(new PunchForExport(
                row.InForce.ToPunch(),
                Canonical(row.Folio),
                row.EmployerId ?? throw NotCanonical(),
                row.WorkSiteId ?? throw NotCanonical(),
                row.CaptureTimeZone,
                Canonical(row.ReferenceTimeZone),
                row.DeviceWallClock is { } wall ? OffsetDateTime.FromDateTimeOffset(wall) : null,
                row.TrustedTimeSource,
                row.TimeEvidenceStatus,
                row.CapturedOffline,
                row.Channel,
                Canonical(row.VerificationOutcome),
                row.MunicipalityCode,
                row.GeofenceResult,
                row.LedgerSeq ?? throw NotCanonical(),
                coordinates));
        }

        return punches;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesByDateAsync(
        EmployeeId employee,
        IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(punchesByDate);
        List<Guid> ids = [.. punchesByDate.Values.SelectMany(static punches => punches).Distinct()];
        var found = ids.Count == 0
            ? []
            : (await CountedPunches(employee, ids).ToListAsync(cancellationToken).ConfigureAwait(false))
                .Select(static row => row.ToCounted())
                .ToDictionary(static punch => punch.PunchId);
        return PunchTallying.ByDate(punchesByDate, found);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<EmployeePresence>> GetPresenceAsync(
        IReadOnlyCollection<EmployeeId> employees,
        LocalDate day,
        Instant asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employees);
        List<EmployeeId> workers = [.. employees.Distinct()];
        if (workers.Count == 0)
        {
            return [];
        }

        var states = await WorkStates(workers).ToListAsync(cancellationToken).ConfigureAwait(false);
        var punches = await PunchesNear(workers, day).ToListAsync(cancellationToken).ConfigureAwait(false);
        return PunchTallying.Presence(
            workers,
            states.Select(static row => new StoredWorkState(
                row.EmployeeId, Enum.Parse<WorkState>(row.WorkState), row.OpenWorkdayExpiresAtUtc is { } expires ? Utc(expires) : null)),
            punches.Select(static row => new DayPunch(
                row.EmployeeId,
                PunchCodes.TypeOf(row.EffectivePunchType),
                Utc(row.EffectiveOccurredAtUtc),
                Enum.Parse<PunchStatus>(row.CurrentStatus),
                Canonical(row.ReferenceTimeZone))),
            day,
            asOf);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<PunchEvidence>> GetPunchEvidenceAsync(
        EmployeeId employee,
        IReadOnlyCollection<Guid> punchIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(punchIds);
        List<Guid> ids = [.. punchIds.Distinct()];
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await EvidenceOf(employee, ids).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(static row => new PunchEvidence(row.PunchId, EvidenceInForce(row), row.IsCorrected, row.IsDisputed)).OrderBy(static row => row.PunchId)];
    }

    /// <summary>
    /// How certain the time in force of a punch is: that of the punch while its time is the one recorded; once a correction changed it, the time was declared
    /// in the correction and never observed, so it is an estimate without an anchor (RN-007, 07 §4.7), like the time of a punch a correction adds.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> 06 has no evidence of its own for a time changed by a correction; <c>UnanchoredEstimate</c> keeps <c>isEstimated</c> true exactly
    /// when the evidence is not <c>ServerObserved</c> (TST-096 h) and never shows the corrected time as certified. The original time keeps its evidence in
    /// <c>time.Punch</c> and in <c>/me/punches</c>.
    /// </remarks>
    private static string EvidenceInForce(EvidenceColumns row) =>
        row.EffectiveOccurredAtUtc == row.OriginalOccurredAtUtc ? row.TimeEvidenceStatus : PunchVocabulary.UnanchoredEstimate;

    /// <summary>
    /// The punches of <paramref name="employee"/> among <paramref name="ids"/> with how certain their time is (from the punch) and their marks in force
    /// (from the view). The ids go as one parameter (<c>OPENJSON</c>), whatever their number.
    /// </summary>
    internal IQueryable<EvidenceColumns> EvidenceOf(EmployeeId employee, List<Guid> ids) =>
        from view in database.PunchViews.AsNoTracking()
        join punch in database.Punches.AsNoTracking() on view.PunchId equals punch.Id
        where view.EmployeeId == employee && punch.EmployeeId == employee && EF.Parameter(ids).Contains(view.PunchId)
        select new EvidenceColumns
        {
            PunchId = view.PunchId,
            TimeEvidenceStatus = punch.TimeEvidenceStatus,
            OriginalOccurredAtUtc = view.OriginalOccurredAtUtc,
            EffectiveOccurredAtUtc = view.EffectiveOccurredAtUtc,
            IsCorrected = view.IsCorrected,
            IsDisputed = view.IsDisputed,
        };

    /// <summary>
    /// The punches of <paramref name="employee"/> among <paramref name="ids"/> with what the counts read: the status in force from the view and, from the
    /// punch, the initial status and the correction that added it. The ids go as one parameter (<c>OPENJSON</c>), whatever their number.
    /// </summary>
    internal IQueryable<CountedColumns> CountedPunches(EmployeeId employee, List<Guid> ids) =>
        from view in database.PunchViews.AsNoTracking()
        join punch in database.Punches.AsNoTracking() on view.PunchId equals punch.Id
        where view.EmployeeId == employee && EF.Parameter(ids).Contains(view.PunchId)
        select new CountedColumns
        {
            PunchId = view.PunchId,
            CurrentStatus = view.CurrentStatus,
            InitialStatus = punch.InitialStatus,
            CorrectionId = punch.CorrectionId,
        };

    /// <summary>The stored states of work of those of <paramref name="workers"/> that have one; the ids go as one parameter (<c>OPENJSON</c>).</summary>
    internal IQueryable<WorkStateColumns> WorkStates(List<EmployeeId> workers) =>
        database.EmployeePunchStates.AsNoTracking()
            .Where(state => EF.Parameter(workers).Contains(state.EmployeeId))
            .Select(static state => new WorkStateColumns
            {
                EmployeeId = state.EmployeeId,
                WorkState = state.WorkState,
                OpenWorkdayExpiresAtUtc = state.OpenWorkdayExpiresAtUtc,
            });

    /// <summary>
    /// The punches of <paramref name="workers"/> whose time in force can fall on <paramref name="date"/> in some zone (<see cref="PunchTallying.Window"/>),
    /// with the reference zone that tells their date; a seek on <c>IX_PunchView_Effective</c> per worker, the ids as one parameter (<c>OPENJSON</c>).
    /// </summary>
    internal IQueryable<DayPunchColumns> PunchesNear(List<EmployeeId> workers, LocalDate date)
    {
        var (start, end) = Bounds(PunchTallying.Window(date));
        return from view in database.PunchViews.AsNoTracking()
               join punch in database.Punches.AsNoTracking() on view.PunchId equals punch.Id
               where EF.Parameter(workers).Contains(view.EmployeeId) && view.EffectiveOccurredAtUtc >= start && view.EffectiveOccurredAtUtc < end
               select new DayPunchColumns
               {
                   EmployeeId = view.EmployeeId,
                   EffectivePunchType = view.EffectivePunchType,
                   EffectiveOccurredAtUtc = view.EffectiveOccurredAtUtc,
                   CurrentStatus = view.CurrentStatus,
                   ReferenceTimeZone = punch.ReferenceTimeZone,
               };
    }

    // The punches whose time in force falls in the interval: the view holds the values in force (06 ENT-PunchView), the workday date a correction gave
    // it among them; the punch, what never changes. In the order of RN-021 by time, then by the instant the server received them, then by id.
    private IQueryable<InForceRow> InForce(EmployeeId employee, Interval interval)
    {
        var (start, end) = Bounds(interval);
        return from view in database.PunchViews.AsNoTracking()
               join punch in database.Punches.AsNoTracking() on view.PunchId equals punch.Id
               where view.EmployeeId == employee && view.EffectiveOccurredAtUtc >= start && view.EffectiveOccurredAtUtc < end
               orderby view.EffectiveOccurredAtUtc, punch.ReceivedAtUtc, view.PunchId
               select new InForceRow { View = view, Punch = punch };
    }

    // The readings of location of those punches that are still kept: not suppressed and before their retention ends (06 ENT-PunchLocation, D34). The
    // retention moves RetainUntilUtc when a dispute, an open review or a legal hold extends it, so the date is the whole rule here.
    private async Task<Dictionary<Guid, StoredReading>> ReadingsAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken)
    {
        var (start, end) = Bounds(interval);
        var now = clock.GetCurrentInstant().ToDateTimeUtc();
        return await (
                from view in database.PunchViews.AsNoTracking()
                join location in database.PunchLocations.AsNoTracking() on view.PunchId equals location.PunchId
                where view.EmployeeId == employee
                    && view.EffectiveOccurredAtUtc >= start
                    && view.EffectiveOccurredAtUtc < end
                    && location.CoordinatesCipher != null
                    && location.SuppressedAtUtc == null
                    && location.RetainUntilUtc > now
                select new StoredReading
                {
                    PunchId = location.PunchId,
                    Cipher = location.CoordinatesCipher!,
                    Mocked = location.IsMocked,
                    Approximate = location.IsApproximate,
                })
            .ToDictionaryAsync(static reading => reading.PunchId, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<PunchCoordinates> CoordinatesAsync(Guid punch, StoredReading stored, CancellationToken cancellationToken)
    {
        var message = await encryptor.DecryptAsync(PunchLocations.CoordinatesColumn, punch, stored.Cipher, cancellationToken).ConfigureAwait(false);
        var reading = LocationReading.FromMessage(message, stored.Mocked, stored.Approximate)
            ?? throw new InvalidOperationException("A stored reading of location is not one: the punch path validated it before encrypting it.");
        return new PunchCoordinates(reading.Latitude, reading.Longitude, reading.AccuracyM, stored.Mocked, stored.Approximate);
    }

    private static (DateTime Start, DateTime End) Bounds(Interval interval) =>
        interval.HasStart && interval.HasEnd
            ? (interval.Start.ToDateTimeUtc(), interval.End.ToDateTimeUtc())
            : throw new ArgumentException("The punches of a worker are read in a bounded interval.", nameof(interval));

    private static string Canonical(string? value) => value ?? throw NotCanonical();

    private static InvalidOperationException NotCanonical() =>
        new("Only a canonical punch has a view: CK_Punch_Canonical makes its columns all filled.");

    private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    private sealed class InForceRow
    {
        public required PunchView View { get; init; }

        public required Punch Punch { get; init; }
    }

    private sealed class InForceColumns
    {
        public required Guid PunchId { get; init; }

        public required string EffectivePunchType { get; init; }

        public required DateTime EffectiveOccurredAtUtc { get; init; }

        public required DateTime ReceivedAtUtc { get; init; }

        public required string CurrentStatus { get; init; }

        public required bool IsCorrected { get; init; }

        public required bool IsDisputed { get; init; }

        public required string? BreakType { get; init; }

        public required DateOnly? WorkdayDate { get; init; }

        public PunchInForce ToPunch()
        {
            // The type of break goes only with a BreakStart in force: a correction that changes the type of a BreakStart (RN-162, BLK-F1-019) leaves the
            // punch without one, so the engine never takes it as a break (RN-026).
            var type = PunchCodes.CodeOf(PunchCodes.TypeOf(EffectivePunchType));
            return new PunchInForce(
                PunchId,
                type,
                Utc(EffectiveOccurredAtUtc),
                Utc(ReceivedAtUtc),
                PunchCodes.CodeOf(Enum.Parse<PunchStatus>(CurrentStatus)),
                IsCorrected,
                IsDisputed,
                type == PunchTypeCode.BreakStart && BreakType is not null ? PunchCodes.BreakCodeOf(BreakType) : null,
                WorkdayDate is { } date ? LocalDate.FromDateOnly(date) : null);
        }
    }

    private sealed class ExportColumns
    {
        public required InForceColumns InForce { get; init; }

        public required string? Folio { get; init; }

        public required Guid? EmployerId { get; init; }

        public required Guid? WorkSiteId { get; init; }

        public required string CaptureTimeZone { get; init; }

        public required string? ReferenceTimeZone { get; init; }

        public required DateTimeOffset? DeviceWallClock { get; init; }

        public required string TrustedTimeSource { get; init; }

        public required string TimeEvidenceStatus { get; init; }

        public required bool CapturedOffline { get; init; }

        public required string Channel { get; init; }

        public required string? VerificationOutcome { get; init; }

        public required string? MunicipalityCode { get; init; }

        public required string? GeofenceResult { get; init; }

        public required long? LedgerSeq { get; init; }
    }

    /// <summary>The columns of a punch the counts read.</summary>
    internal sealed class CountedColumns
    {
        public required Guid PunchId { get; init; }

        public required string CurrentStatus { get; init; }

        public required string? InitialStatus { get; init; }

        public required Guid? CorrectionId { get; init; }

        // A punch with a view is canonical (CK_Punch_Canonical): it has its initial status.
        public CountedPunch ToCounted() => new(
            PunchId, Enum.Parse<PunchStatus>(CurrentStatus), Enum.Parse<PunchStatus>(Canonical(InitialStatus)), CorrectionId is not null);
    }

    /// <summary>The columns of the evidence of the time of a punch.</summary>
    internal sealed class EvidenceColumns
    {
        public required Guid PunchId { get; init; }

        public required string TimeEvidenceStatus { get; init; }

        public required DateTime OriginalOccurredAtUtc { get; init; }

        public required DateTime EffectiveOccurredAtUtc { get; init; }

        public required bool IsCorrected { get; init; }

        public required bool IsDisputed { get; init; }
    }

    /// <summary>The columns of a stored state of work.</summary>
    internal sealed class WorkStateColumns
    {
        public required EmployeeId EmployeeId { get; init; }

        public required string WorkState { get; init; }

        public required DateTime? OpenWorkdayExpiresAtUtc { get; init; }
    }

    /// <summary>The columns of a punch the presence reads.</summary>
    internal sealed class DayPunchColumns
    {
        public required EmployeeId EmployeeId { get; init; }

        public required string EffectivePunchType { get; init; }

        public required DateTime EffectiveOccurredAtUtc { get; init; }

        public required string CurrentStatus { get; init; }

        public required string? ReferenceTimeZone { get; init; }
    }

    private sealed class StoredReading
    {
        public required Guid PunchId { get; init; }

        public required byte[] Cipher { get; init; }

        public required bool Mocked { get; init; }

        public required bool Approximate { get; init; }
    }
}
