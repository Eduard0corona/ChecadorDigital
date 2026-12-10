using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The periods of a report: <paramref name="Granularity"/> over <c>[From, To]</c>, each clipped to the range, so the first and the last may be shorter.
/// </summary>
/// <param name="From">The first date of the report.</param>
/// <param name="To">The last date of the report.</param>
/// <param name="Granularity">How the range is split.</param>
/// <param name="WeekStart">The first day of the week (<c>week_start_day</c> of the catalogue, RN-006); only weeks use it.</param>
internal sealed record ReportPeriods(LocalDate From, LocalDate To, ReportGranularity Granularity, IsoDayOfWeek WeekStart)
{
    /// <summary>The period of <paramref name="date"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The date is outside the range.</exception>
    public DateInterval Of(LocalDate date)
    {
        if (date < From || date > To)
        {
            throw new ArgumentOutOfRangeException(nameof(date), date, "The date is outside the range of the report.");
        }

        var week = date.With(DateAdjusters.PreviousOrSame(WeekStart));
        var (start, end) = Granularity switch
        {
            ReportGranularity.Day => (date, date),
            ReportGranularity.Week => (week, week.PlusDays(6)),
            ReportGranularity.Month => (date.With(DateAdjusters.StartOfMonth), date.With(DateAdjusters.EndOfMonth)),
            _ => (From, To),
        };
        return new DateInterval(LocalDate.Max(start, From), LocalDate.Min(end, To));
    }
}

/// <summary>The memberships of teams of a report, by worker (<see cref="IReportStructure.ListTeamMembershipsAsync"/>).</summary>
internal sealed class TeamMemberships
{
    private readonly ILookup<EmployeeId, TeamMembershipPeriod> byEmployee;

    public TeamMemberships(IEnumerable<TeamMembershipPeriod> memberships)
    {
        ArgumentNullException.ThrowIfNull(memberships);
        byEmployee = memberships.ToLookup(static membership => membership.Employee);
    }

    /// <summary>No membership.</summary>
    public static TeamMemberships None { get; } = new([]);

    /// <summary>Whether <paramref name="employee"/> is in <paramref name="team"/> on <paramref name="date"/>.</summary>
    public bool Covers(Guid team, EmployeeId employee, LocalDate date) =>
        byEmployee[employee].Any(membership => membership.TeamId == team && membership.Covers(date));

    /// <summary>The teams <paramref name="employee"/> is in on <paramref name="date"/>, each once, in the order of their ids.</summary>
    public IReadOnlyList<Guid> TeamsOf(EmployeeId employee, LocalDate date) =>
        [.. byEmployee[employee].Where(membership => membership.Covers(date)).Select(static membership => membership.TeamId).Distinct().Order()];
}

/// <summary>
/// The rows a person sees in a report (RF-REP-011, SUPUESTO S6, DD-1): those of a worker their scope reaches today, whose structure on the date of the row
/// also falls in the scope (the unit, or the manager, of the date). The intersection of both readings never shows more than either: a worker who moved
/// into the scope shows only the dates since, and one who moved out, none.
/// </summary>
/// <param name="Scope">The scope of <c>Report.View</c> of the caller.</param>
/// <param name="Within">The workers the scope reaches today; null for the whole tenant.</param>
/// <param name="Managers">
/// The managers of the team of the scope: the person, and with <see cref="ManagerReach.WholeChain"/> everyone under them today. A row is of the team
/// when its manager of the date is one of them.
/// </param>
/// <param name="Departments">The departments of the scope with every department under them in the tree of today (S15).</param>
/// <param name="Memberships">The memberships of the teams of the scope.</param>
/// <remarks>
/// SUPUESTO: a row without a manager (written before part 32b-1) is never of a team. A unit of the scope is matched against the unit of the date of the row:
/// the employer of its labour relation, its work site, its department (with those under it) or a team whose membership covers the date.
/// </remarks>
internal sealed record ReportReach(
    EmployeeScope Scope,
    IReadOnlySet<EmployeeId>? Within,
    IReadOnlySet<EmployeeId> Managers,
    IReadOnlySet<Guid> Departments,
    TeamMemberships Memberships)
{
    /// <summary>Whether the caller sees <paramref name="row"/>.</summary>
    public bool Reaches(FactRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (Within is not null && !Within.Contains(row.Employee))
        {
            return false;
        }

        if (Scope.IsWholeTenant
            || (Scope.IncludesOwnRecords && row.Employee == Scope.Employee)
            || (Scope.IncludesTeam && row.ManagerEmployeeId is { } manager && Managers.Contains(manager)))
        {
            return true;
        }

        return Scope.Units.Any(unit => unit.Type switch
        {
            AssignmentScope.Employer => row.EmployerId == unit.Id,
            AssignmentScope.WorkSite => row.WorkSiteId == unit.Id,
            AssignmentScope.Department => row.DepartmentId is { } department && Departments.Contains(department),
            AssignmentScope.Team => Memberships.Covers(unit.Id, row.Employee, row.Date),
            _ => false,
        });
    }
}

/// <summary>
/// The filters of a report (07 <c>GET /reports/{reportCode}?…</c>), each against the structure of the date of the row: a filter narrows what the caller
/// sees, never widens it. Null is no filter.
/// </summary>
/// <param name="EmployerId">The employer of the labour relation of the date.</param>
/// <param name="WorkSiteId">The work site of the date.</param>
/// <param name="Departments">The department asked for with every department under it today (S15).</param>
/// <param name="TeamId">A team whose membership covers the date.</param>
/// <param name="Managers">The manager asked for, with everyone under them today for <c>managerReach=chain</c>: the manager of the date is one of them.</param>
/// <param name="Employee">The worker.</param>
/// <param name="WorkMode">The effective work mode of the date (RN-140; RF-REP-006 CA2).</param>
internal sealed record ReportFilter(
    Guid? EmployerId,
    Guid? WorkSiteId,
    IReadOnlySet<Guid>? Departments,
    Guid? TeamId,
    IReadOnlySet<EmployeeId>? Managers,
    EmployeeId? Employee,
    WorkMode? WorkMode)
{
    /// <summary>No filter.</summary>
    public static ReportFilter None { get; } = new(null, null, null, null, null, null, null);

    /// <summary>Whether <paramref name="row"/> passes every filter.</summary>
    public bool Matches(FactRow row, TeamMemberships memberships)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(memberships);
        return (EmployerId is not { } employer || row.EmployerId == employer)
            && (WorkSiteId is not { } site || row.WorkSiteId == site)
            && (Departments is null || (row.DepartmentId is { } department && Departments.Contains(department)))
            && (TeamId is not { } team || memberships.Covers(team, row.Employee, row.Date))
            && (Managers is null || (row.ManagerEmployeeId is { } manager && Managers.Contains(manager)))
            && (Employee is not { } employee || row.Employee == employee)
            && (WorkMode is not { } mode || row.WorkMode == mode);
    }
}
