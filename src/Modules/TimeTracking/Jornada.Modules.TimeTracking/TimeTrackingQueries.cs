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
        return
        [
            .. rows
                .Select(static row => new PunchEvidence(
                    row.PunchId,
                    Instant.FromDateTimeUtc(DateTime.SpecifyKind(row.OriginalOccurredAtUtc, DateTimeKind.Utc)),
                    row.TimeEvidenceStatus,
                    row.IsCorrected,
                    row.IsDisputed))
                .OrderBy(static row => row.PunchId),
        ];
    }

    /// <inheritdoc />
    public async ValueTask<DayRecord> GetDayRecordAsync(
        EmployeeId employee,
        LocalDate workdayDate,
        IReadOnlyCollection<Guid> punchIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(punchIds);
        List<Guid> ids = [.. punchIds.Distinct()];
        var punches = ids.Count == 0 ? [] : await PunchesOfDay(employee, ids).ToListAsync(cancellationToken).ConfigureAwait(false);
        var corrections = await CorrectionsOfDay(employee, workdayDate, ids).ToListAsync(cancellationToken).ConfigureAwait(false);
        List<Guid> correctionIds = [.. corrections.Select(static row => row.Id)];
        var steps = correctionIds.Count == 0
            ? []
            : await StepsOf(employee, correctionIds).ToListAsync(cancellationToken).ConfigureAwait(false);
        var annotations = ids.Count == 0 ? [] : await AnnotationsOf(employee, ids).ToListAsync(cancellationToken).ConfigureAwait(false);

        var stepsByCorrection = steps.ToLookup(static step => step.CorrectionId);
        return new DayRecord(
            [.. punches.Select(static row => row.ToPunch())],
            [.. corrections.Select(row => CorrectionOf(row, stepsByCorrection[row.Id]))],
            [.. annotations.Select(static row => new AnnotationOfDay(row.AnnotationId, row.PunchId, row.Text, Utc(row.RecordedAtUtc)))]);
    }

    /// <summary>
    /// The punches of <paramref name="employee"/> among <paramref name="ids"/> as they were recorded (the punch, and the original time of its view) and as
    /// they are in force (the view), in the order of RN-021. The ids go as one parameter (<c>OPENJSON</c>), whatever their number.
    /// </summary>
    internal IQueryable<DayPunchRecordColumns> PunchesOfDay(EmployeeId employee, List<Guid> ids) =>
        from view in database.PunchViews.AsNoTracking()
        join punch in database.Punches.AsNoTracking() on view.PunchId equals punch.Id
        where view.EmployeeId == employee && punch.EmployeeId == employee && EF.Parameter(ids).Contains(view.PunchId)
        orderby view.EffectiveOccurredAtUtc, punch.ReceivedAtUtc, view.PunchId
        select new DayPunchRecordColumns
        {
            InForce = new InForceColumns
            {
                PunchId = view.PunchId,
                EffectivePunchType = view.EffectivePunchType,
                EffectiveOccurredAtUtc = view.EffectiveOccurredAtUtc,
                ReceivedAtUtc = punch.ReceivedAtUtc,
                CurrentStatus = view.CurrentStatus,
                IsCorrected = view.IsCorrected,
                IsDisputed = view.IsDisputed,
                BreakType = punch.BreakType,
                WorkdayDate = view.WorkdayDate,
            },
            PunchType = punch.PunchType,
            OriginalOccurredAtUtc = view.OriginalOccurredAtUtc,
            TimeEvidenceStatus = punch.TimeEvidenceStatus,
            TrustedTimeSource = punch.TrustedTimeSource,
            Folio = punch.Folio,
            Channel = punch.Channel,
            CaptureTimeZone = punch.CaptureTimeZone,
            ReferenceTimeZone = punch.ReferenceTimeZone,
        };

    /// <summary>
    /// The corrections of <paramref name="employee"/> that touch <paramref name="date"/>: their workday or their proposed workday is that date, or the punch
    /// they correct or created is one of <paramref name="ids"/>; by when they were proposed and their id. Without their texts.
    /// </summary>
    internal IQueryable<PunchCorrection> CorrectionsOfDay(EmployeeId employee, LocalDate date, List<Guid> ids)
    {
        var day = date.ToDateOnly();
        return database.PunchCorrections.AsNoTracking()
            .Where(row => row.EmployeeId == employee
                && (row.WorkdayDate == day
                    || row.ProposedWorkdayDate == day
                    || (row.TargetPunchId != null && EF.Parameter(ids).Contains(row.TargetPunchId.Value))
                    || (row.CreatedPunchId != null && EF.Parameter(ids).Contains(row.CreatedPunchId.Value))))
            .OrderBy(static row => row.ProposedAtUtc)
            .ThenBy(static row => row.Id);
    }

    /// <summary>The steps of the corrections <paramref name="ids"/> of <paramref name="employee"/>, by their <c>seq</c>; without their notes.</summary>
    internal IQueryable<StepColumns> StepsOf(EmployeeId employee, List<Guid> ids) =>
        database.PunchCorrectionEvents.AsNoTracking()
            .Where(row => row.EmployeeId == employee && EF.Parameter(ids).Contains(row.CorrectionId))
            .OrderBy(static row => row.LedgerSeq)
            .Select(static row => new StepColumns
            {
                EventId = row.Id,
                CorrectionId = row.CorrectionId,
                EventType = row.EventType,
                FromStatus = row.FromStatus,
                ToStatus = row.ToStatus,
                ActorRole = row.ActorRole,
                ActorKind = row.ActorKind,
                ActorUserId = row.ActorUserId,
                RecordedAtUtc = row.RecordedAtUtc,
            });

    /// <summary>The notes of <paramref name="employee"/> about the punches <paramref name="ids"/> (D30), oldest first.</summary>
    internal IQueryable<AnnotationColumns> AnnotationsOf(EmployeeId employee, List<Guid> ids) =>
        from annotation in database.PunchAnnotations.AsNoTracking()
        join note in database.PunchNotes.AsNoTracking() on annotation.NoteId equals note.Id
        where annotation.EmployeeId == employee && note.EmployeeId == employee && EF.Parameter(ids).Contains(annotation.PunchId)
        orderby annotation.RecordedAtUtc, annotation.Id
        select new AnnotationColumns
        {
            AnnotationId = annotation.Id,
            PunchId = annotation.PunchId,
            Text = note.Text,
            RecordedAtUtc = annotation.RecordedAtUtc,
        };

    /// <summary>
    /// The punches of <paramref name="employee"/> among <paramref name="ids"/> with the time they recorded and their marks in force (from the view) and how
    /// certain that time is (from the punch). The ids go as one parameter (<c>OPENJSON</c>), whatever their number.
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

    // A correction without its texts (its reason, its answers): the detail of the correction shows them under Correction.View.
    private static CorrectionOfDay CorrectionOf(PunchCorrection row, IEnumerable<StepColumns> steps) => new(
        row.Id,
        LocalDate.FromDateOnly(row.WorkdayDate),
        row.Kind,
        row.Origin,
        row.Status,
        row.TargetPunchId,
        row.CreatedPunchId,
        row.ParentCorrectionId,
        row.ProposedPunchType is { } type ? PunchCodes.CodeOf(PunchCodes.TypeOf(type)) : null,
        row.ProposedOccurredAtUtc is { } at ? Utc(at) : null,
        row.ProposedWorkdayDate is { } date ? LocalDate.FromDateOnly(date) : null,
        row.ProposedByUserId,
        Utc(row.ProposedAtUtc),
        Utc(row.StatusChangedAtUtc),
        row.ResponseDueAtUtc is { } due ? Utc(due) : null,
        row.AppliedAtUtc is { } applied ? Utc(applied) : null,
        [.. steps.Select(static step => step.ToStep())]);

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

    /// <summary>The columns of a punch in force the calculation, the export and the detail of the day read.</summary>
    internal sealed class InForceColumns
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

        public required bool IsCorrected { get; init; }

        public required bool IsDisputed { get; init; }
    }

    /// <summary>The columns of a punch the detail of the day reads: as it was recorded and as it is in force.</summary>
    internal sealed class DayPunchRecordColumns
    {
        public required InForceColumns InForce { get; init; }

        public required string PunchType { get; init; }

        public required DateTime OriginalOccurredAtUtc { get; init; }

        public required string TimeEvidenceStatus { get; init; }

        public required string TrustedTimeSource { get; init; }

        public required string? Folio { get; init; }

        public required string Channel { get; init; }

        public required string CaptureTimeZone { get; init; }

        public required string? ReferenceTimeZone { get; init; }

        // A punch with a view is canonical (CK_Punch_Canonical): its folio and its reference zone are filled. Its break type as recorded goes only with a
        // BreakStart as recorded.
        public PunchOfDay ToPunch()
        {
            var recordedType = PunchCodes.CodeOf(PunchCodes.TypeOf(PunchType));
            var receivedAt = Utc(InForce.ReceivedAtUtc);
            return new PunchOfDay(
                InForce.ToPunch(),
                recordedType,
                recordedType == PunchTypeCode.BreakStart && InForce.BreakType is not null ? PunchCodes.BreakCodeOf(InForce.BreakType) : null,
                Utc(OriginalOccurredAtUtc),
                TimeEvidenceStatus,
                TrustedTimeSource,
                PunchViews.NotBefore(TimeEvidenceStatus, receivedAt),
                Canonical(Folio),
                Channel,
                CaptureTimeZone,
                Canonical(ReferenceTimeZone));
        }
    }

    /// <summary>The columns of a step of a correction the detail of the day reads.</summary>
    internal sealed class StepColumns
    {
        public required Guid EventId { get; init; }

        public required Guid CorrectionId { get; init; }

        public required string EventType { get; init; }

        public required string? FromStatus { get; init; }

        public required string ToStatus { get; init; }

        public required string ActorRole { get; init; }

        public required string ActorKind { get; init; }

        public required UserId? ActorUserId { get; init; }

        public required DateTime RecordedAtUtc { get; init; }

        public CorrectionStepOfDay ToStep() =>
            new(EventId, EventType, FromStatus, ToStatus, ActorRole, ActorKind, ActorUserId, Utc(RecordedAtUtc));
    }

    /// <summary>The columns of a note of the worker the detail of the day reads.</summary>
    internal sealed class AnnotationColumns
    {
        public required Guid AnnotationId { get; init; }

        public required Guid PunchId { get; init; }

        public required string? Text { get; init; }

        public required DateTime RecordedAtUtc { get; init; }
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
