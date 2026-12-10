using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// The reads the boards of today share (BLK-F1-032 parts 32c-1 and 32c-2): who the scope reaches, their rows of the daily fact between two dates, and their
/// presence live from TimeTracking. Whatever the number of workers, one read of the rows (a seek on the clustered key by date, with the ids as one
/// parameter) and two of the presence per date.
/// </summary>
internal static class DashboardRows
{
    /// <summary>
    /// Who the scope reaches, narrowed to the team when there is one: null for the whole tenant, empty for nobody (<c>EmployeesAsync</c>).
    /// </summary>
    public static async Task<IReadOnlyCollection<EmployeeId>?> WithinAsync(
        EmployeeScope scope, EmployeeScope? team, IEmployeeScopeFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var reached = await scope.EmployeesAsync(filter, cancellationToken).ConfigureAwait(false);
        return team is null ? reached : TodayBoard.Intersect(reached, await team.EmployeesAsync(filter, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The rows from <paramref name="from"/> to <paramref name="to"/> of the workers <paramref name="within"/> (null: all of the tenant). The ids go as one
    /// parameter (<c>OPENJSON</c>), never one per worker: a scope may hold thousands, past the limit of 2,100 parameters of SQL Server.
    /// </summary>
    public static IQueryable<DailyEmployeeFact> Between(ReportingDbContext context, LocalDate from, LocalDate to, IReadOnlyCollection<EmployeeId>? within)
    {
        ArgumentNullException.ThrowIfNull(context);
        var first = from.ToDateOnly();
        var last = to.ToDateOnly();
        var rows = context.DailyEmployeeFacts.AsNoTracking().Where(row => row.WorkdayDate >= first && row.WorkdayDate <= last);
        if (within is null)
        {
            return rows;
        }

        List<EmployeeId> ids = [.. within];
        return rows.Where(row => EF.Parameter(ids).Contains(row.EmployeeId));
    }

    /// <summary>The presence of the workers of <paramref name="rows"/>, each on the date of their row, at <paramref name="now"/>.</summary>
    public static async Task<IReadOnlyDictionary<EmployeeId, EmployeePresence>> PresenceAsync(
        ITimeTrackingQueries timeTracking, IEnumerable<DailyEmployeeFact> rows, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeTracking);
        ArgumentNullException.ThrowIfNull(rows);
        var presence = new Dictionary<EmployeeId, EmployeePresence>();
        foreach (var day in rows.GroupBy(static row => row.WorkdayDate))
        {
            var people = await timeTracking.GetPresenceAsync([.. day.Select(static row => row.EmployeeId)], LocalDate.FromDateOnly(day.Key), now, cancellationToken)
                .ConfigureAwait(false);
            foreach (var person in people)
            {
                presence[person.Employee] = person;
            }
        }

        return presence;
    }
}
