using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// The workers under 18 that a level of the structure reaches (<see cref="IMinorWorkers"/>, BLK-F2-003 part 3i), over the tables of the module in the tenant
/// of the request (row-level security and the tenant filter of EF): first the workers under 18 on the first date asked (a worker under 18 on a later date
/// is under 18 on the first one too), then the periods in which the level reaches them, and then <see cref="MinorReach.Select"/>.
/// </summary>
internal sealed class MinorWorkerQueries(OrganizationDbContext context) : IMinorWorkers
{
    public async ValueTask<IReadOnlyList<MinorWorker>> ListAsync(WorkerReach level, Guid? target, DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        if ((level == WorkerReach.Tenant) != (target is null))
        {
            throw new ArgumentException("The whole tenant has no target, and every other level has one.", nameof(target));
        }

        var start = dates.Start.ToDateOnly();
        var end = dates.End.ToDateOnly();
        var workers = context.Employees.AsNoTracking()
            .Where(row => (row.MajorityDate != null && row.MajorityDate > start) || (row.Age16Date != null && row.Age16Date > start));
        if (level == WorkerReach.Employee)
        {
            workers = workers.Where(row => row.Id == target);
        }

        var minors = await workers
            .Select(static row => new MinorRow(row.Id, row.Age16Date, row.MajorityDate))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (minors.Count == 0)
        {
            return [];
        }

        if (level == WorkerReach.Employee)
        {
            return MinorReach.Select(minors, null, dates);
        }

        var ids = minors.Select(static minor => minor.Id).ToList();
        var periods = level switch
        {
            WorkerReach.PolicyGroup => await context.PolicyGroupMemberships.AsNoTracking()
                .Where(row => row.PolicyGroupId == target && ids.Contains(row.EmployeeId) && row.ValidFrom <= end && (row.ValidTo == null || row.ValidTo > start))
                .Select(static row => new ReachRow(row.EmployeeId, row.ValidFrom, row.ValidTo))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            WorkerReach.Team => await context.TeamMemberships.AsNoTracking()
                .Where(row => row.TeamId == target && ids.Contains(row.EmployeeId) && row.ValidFrom <= end && (row.ValidTo == null || row.ValidTo > start))
                .Select(static row => new ReachRow(row.EmployeeId, row.ValidFrom, row.ValidTo))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            WorkerReach.WorkSite => await context.EmployeeAssignments.AsNoTracking()
                .Where(row => row.WorkSiteId == target && ids.Contains(row.EmployeeId) && row.ValidFrom <= end && (row.ValidTo == null || row.ValidTo > start))
                .Select(static row => new ReachRow(row.EmployeeId, row.ValidFrom, row.ValidTo))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            WorkerReach.Employer or WorkerReach.Tenant => (await context.Employments.AsNoTracking()
                    .Where(row => (target == null || row.EmployerId == target) && ids.Contains(row.EmployeeId)
                        && row.HireDate <= end && (row.TerminationDate == null || row.TerminationDate >= start))
                    .Select(static row => new { row.EmployeeId, row.HireDate, row.TerminationDate })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .Select(static row => MinorReach.EmploymentPeriod(row.EmployeeId, row.HireDate, row.TerminationDate))
                .ToList(),
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "A level of the structure without its workers."),
        };
        return MinorReach.Select(minors, periods, dates);
    }
}

/// <summary>A worker with the dates of RN-051 as Organization stores them.</summary>
/// <param name="Id">The worker.</param>
/// <param name="Age16Date">The day they turn 16, or null.</param>
/// <param name="MajorityDate">The day they turn 18, or null.</param>
internal sealed record MinorRow(Guid Id, DateOnly? Age16Date, DateOnly? MajorityDate);

/// <summary>A period in which a level reaches a worker, <c>[From, To)</c>; <c>To</c> null when it has no end.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="From">The first day.</param>
/// <param name="To">The first day it no longer reaches them, or null.</param>
internal sealed record ReachRow(Guid EmployeeId, DateOnly From, DateOnly? To);

/// <summary>Who of the workers read is under 18 on a date of the dates asked on which the level reaches them (<see cref="IMinorWorkers.ListAsync"/>).</summary>
internal static class MinorReach
{
    /// <summary>
    /// The period in which a labour relation reaches its worker: <c>[HireDate, TerminationDate + 1)</c>, because the day of the termination is the last
    /// day worked and is included (RF-ADM-015 CA1); without a termination, no end.
    /// </summary>
    /// <param name="employeeId">The worker.</param>
    /// <param name="hireDate">The first day of the relation (<c>org.Employment.HireDate</c>).</param>
    /// <param name="terminationDate">Its last day (<c>org.Employment.TerminationDate</c>), or null.</param>
    public static ReachRow EmploymentPeriod(Guid employeeId, DateOnly hireDate, DateOnly? terminationDate) =>
        new(employeeId, hireDate, terminationDate?.AddDays(1));

    /// <summary>
    /// The workers of <paramref name="workers"/> under 18 (<see cref="MinorWorker.IsUnder18"/>) on some date of <paramref name="dates"/> within a period of
    /// <paramref name="periods"/> of theirs, by id; with no periods (one worker named by the level), on some date of <paramref name="dates"/>. The day they
    /// turn 16 is given only when it is after the first date asked (D36: nothing the rules do not read).
    /// </summary>
    /// <param name="workers">The workers read, each once.</param>
    /// <param name="periods">The periods in which the level reaches them; null when it reaches them on every date.</param>
    /// <param name="dates">The dates asked, both ends included.</param>
    public static IReadOnlyList<MinorWorker> Select(IEnumerable<MinorRow> workers, IReadOnlyList<ReachRow>? periods, DateInterval dates)
    {
        ArgumentNullException.ThrowIfNull(workers);
        ArgumentNullException.ThrowIfNull(dates);
        var byWorker = periods?.ToLookup(static period => period.EmployeeId);
        List<MinorWorker> minors = [];
        foreach (var worker in workers.OrderBy(static worker => worker.Id))
        {
            var sixteen = worker.Age16Date is { } age16 ? LocalDate.FromDateOnly(age16) : (LocalDate?)null;
            var minor = new MinorWorker(
                EmployeeId.From(worker.Id),
                sixteen > dates.Start ? sixteen : null,
                worker.MajorityDate is { } majority ? LocalDate.FromDateOnly(majority) : null);

            // The first day they are no longer under 18 (RN-051, and under 16 is under 18 too); none for a worker without either date.
            if (Max(minor.MajorityDate, sixteen) is not { } adult)
            {
                continue;
            }

            IEnumerable<(LocalDate From, LocalDate? To)> reached = byWorker is null
                ? [(dates.Start, null)]
                : byWorker[worker.Id].Select(static period =>
                    (LocalDate.FromDateOnly(period.From), period.To is { } to ? LocalDate.FromDateOnly(to) : (LocalDate?)null));
            if (reached.Any(period => Overlaps(period, dates, adult)))
            {
                minors.Add(minor);
            }
        }

        return minors;
    }

    /// <summary>Whether a day of <c>[From, To)</c> falls within <paramref name="dates"/> before <paramref name="adult"/>.</summary>
    private static bool Overlaps((LocalDate From, LocalDate? To) period, DateInterval dates, LocalDate adult)
    {
        var first = LocalDate.Max(period.From, dates.Start);
        var end = LocalDate.Min(dates.End.PlusDays(1), adult);
        return first < (period.To is { } to ? LocalDate.Min(to, end) : end);
    }

    private static LocalDate? Max(LocalDate? left, LocalDate? right) =>
        left is { } a && right is { } b ? LocalDate.Max(a, b) : left ?? right;
}
