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

    private sealed class StoredReading
    {
        public required Guid PunchId { get; init; }

        public required byte[] Cipher { get; init; }

        public required bool Mocked { get; init; }

        public required bool Approximate { get; init; }
    }
}
