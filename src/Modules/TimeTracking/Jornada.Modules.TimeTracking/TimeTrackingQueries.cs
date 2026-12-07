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
internal sealed class TimeTrackingQueries(TimeTrackingDbContext database) : ITimeTrackingQueries
{
    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken)
    {
        if (!interval.HasStart || !interval.HasEnd)
        {
            throw new ArgumentException("The punches of a worker are read in a bounded interval.", nameof(interval));
        }

        var start = interval.Start.ToDateTimeUtc();
        var end = interval.End.ToDateTimeUtc();

        // The view holds the values in force (06 ENT-PunchView), the workday date a correction gave it among them; the punch, what never changes: when
        // the server received it and the type of break.
        var rows = await (
                from view in database.PunchViews.AsNoTracking()
                join punch in database.Punches.AsNoTracking() on view.PunchId equals punch.Id
                where view.EmployeeId == employee && view.EffectiveOccurredAtUtc >= start && view.EffectiveOccurredAtUtc < end
                orderby view.EffectiveOccurredAtUtc, punch.ReceivedAtUtc, view.PunchId
                select new
                {
                    view.PunchId,
                    view.EffectivePunchType,
                    view.EffectiveOccurredAtUtc,
                    punch.ReceivedAtUtc,
                    view.CurrentStatus,
                    view.IsCorrected,
                    view.IsDisputed,
                    punch.BreakType,
                    view.WorkdayDate,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(static row =>
        {
            // The type of break goes only with a BreakStart in force: a correction that changes the type of a BreakStart (RN-162, BLK-F1-019) leaves the
            // punch without one, so the engine never takes it as a break (RN-026).
            var type = PunchCodes.CodeOf(PunchCodes.TypeOf(row.EffectivePunchType));
            return new PunchInForce(
                row.PunchId,
                type,
                Utc(row.EffectiveOccurredAtUtc),
                Utc(row.ReceivedAtUtc),
                PunchCodes.CodeOf(Enum.Parse<PunchStatus>(row.CurrentStatus)),
                row.IsCorrected,
                row.IsDisputed,
                type == PunchTypeCode.BreakStart && row.BreakType is not null ? PunchCodes.BreakCodeOf(row.BreakType) : null,
                row.WorkdayDate is { } date ? LocalDate.FromDateOnly(date) : null);
        })];
    }

    private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
