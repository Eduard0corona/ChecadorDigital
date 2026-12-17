using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// The reads the boards of today share (BLK-F1-032 parts 32c-1 and 32c-2): who the scope reaches, their rows of the daily fact between two dates, the rows
/// of a past date the caller sees on the structure of their date (D54 DD-1), and their presence live from TimeTracking. Whatever the number of workers, one
/// read of the rows (a seek on the clustered key by date, with the ids as one parameter) and two of the presence per date.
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

    /// <summary>
    /// Whether <paramref name="row"/> is of a date already past for its worker at <paramref name="now"/>: before today in its reference zone (RN-002, S7),
    /// the zone of its work site, where the scope of today also reads today (<c>IEmployeeScopeFilter</c>).
    /// </summary>
    public static bool IsPast(DailyEmployeeFact row, Instant now)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LocalDate.FromDateOnly(row.WorkdayDate) < now.InZone(DailyFactRows.ZoneOf(row.ReferenceTimeZone)).Date;
    }

    /// <summary>
    /// The rows of <paramref name="rows"/> the caller sees at <paramref name="now"/> (D54 DD-1, D63): a row of today by the scope of today alone, since the
    /// structure of today is the scope itself (S6 for today) and a row written before a transfer of today must not hide the worker from their new manager;
    /// a row of a past date only when the scope on that date (<paramref name="scope"/>) also takes it, and the team on that date (<paramref name="team"/>,
    /// the manager of the date) when the caller narrowed to it: the intersection of the scope of today and the one of the date. A filter narrows, never
    /// widens.
    /// </summary>
    /// <param name="rows">The rows read within the scope of today.</param>
    /// <param name="now">The instant of the board.</param>
    /// <param name="scope">What the scope of the permission reaches on the date of each row.</param>
    /// <param name="team">What the team of the caller reaches on the date of each row; null when they did not narrow to it.</param>
    public static IReadOnlyList<DailyEmployeeFact> OnTheirDate(IEnumerable<DailyEmployeeFact> rows, Instant now, ReportReach scope, ReportReach? team)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(scope);
        return [.. rows.Where(row => !IsPast(row, now) || Reaches(row.ToFactRow()))];

        bool Reaches(FactRow row) => scope.Reaches(row) && (team is null || team.Reaches(row));
    }

    /// <summary>
    /// <see cref="OnTheirDate"/> with the reach of <paramref name="scope"/> and of <paramref name="team"/> over the dates of the past rows, built once for
    /// all of them (<see cref="ReportReaches"/>, as the reports on screen do). Without a past row it reads nothing and gives the rows as they are.
    /// </summary>
    /// <param name="rows">The rows read within the scope of today.</param>
    /// <param name="scope">The scope of <c>Team.View</c> of the caller.</param>
    /// <param name="team">The team of the caller (<c>scope=direct|chain</c>); null for the whole scope of the permission.</param>
    /// <param name="within">Who both reach today (<see cref="WithinAsync"/>); null for the whole tenant.</param>
    /// <param name="now">The instant of the board.</param>
    /// <param name="reaches">Builds the reaches.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public static async Task<IReadOnlyList<DailyEmployeeFact>> OnTheirDateAsync(
        IReadOnlyList<DailyEmployeeFact> rows,
        EmployeeScope scope,
        EmployeeScope? team,
        IReadOnlyCollection<EmployeeId>? within,
        Instant now,
        ReportReaches reaches,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reaches);
        List<LocalDate> past = [.. rows.Where(row => IsPast(row, now)).Select(static row => LocalDate.FromDateOnly(row.WorkdayDate))];
        if (past.Count == 0)
        {
            return rows;
        }

        var dates = new DateInterval(past.Min(), past.Max());
        var ofScope = await reaches.OfAsync(scope, within, dates, filterTeam: null, everyTeam: false, cancellationToken).ConfigureAwait(false);
        var ofTeam = team is null
            ? null
            : await reaches.OfAsync(team, within, dates, filterTeam: null, everyTeam: false, cancellationToken).ConfigureAwait(false);
        return OnTheirDate(rows, now, ofScope, ofTeam);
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
