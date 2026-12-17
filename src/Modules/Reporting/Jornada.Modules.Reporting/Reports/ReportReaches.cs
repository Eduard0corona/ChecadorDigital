using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// Builds the <see cref="ReportReach"/> of a scope over some dates (RF-REP-011, S6, D54 DD-1 with the rules of D63): the managers of its team, its
/// departments with those under them and the memberships of its teams. The reports on screen (<see cref="GetReportHandler"/>) and "Mi equipo hoy" of a
/// past date (<see cref="Dashboards.TeamTodayReader"/>) read the same reach, so a row of a past date is seen on the structure of its date in both.
/// </summary>
/// <remarks>
/// At most one read for the chain under the manager (only with the whole chain), one for the subtree of each department of the scope and one for the
/// memberships (only with a team to match): never one per worker or per row.
/// </remarks>
internal sealed class ReportReaches(IEmployeeScopeFilter scopeFilter, IReportStructure structure)
{
    /// <summary>What <paramref name="scope"/> reaches on the date of each row of <paramref name="dates"/>.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="within">The workers the scope reaches today; null for the whole tenant.</param>
    /// <param name="dates">The dates of the rows, both ends included.</param>
    /// <param name="filterTeam">A team whose memberships a filter also matches (07 <c>teamId</c>); null without one.</param>
    /// <param name="everyTeam">Whether the memberships of every team of the tenant are read (to group by team).</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public async Task<ReportReach> OfAsync(
        EmployeeScope scope, IReadOnlyCollection<EmployeeId>? within, DateInterval dates, Guid? filterTeam, bool everyTeam, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(dates);
        HashSet<EmployeeId> managers = [];
        if (scope.IncludesTeam && scope.Employee is { } person)
        {
            managers.Add(person);
            if (scope.TeamReach == ManagerReach.WholeChain)
            {
                managers.UnionWith(await scopeFilter.EmployeesAsync(EmployeeScope.TeamOf(person, ManagerReach.WholeChain), cancellationToken).ConfigureAwait(false));
            }
        }

        HashSet<Guid> departments = [];
        foreach (var unit in scope.Units.Where(static unit => unit.Type == AssignmentScope.Department))
        {
            departments.UnionWith(await structure.GetDepartmentSubtreeAsync(unit.Id, cancellationToken).ConfigureAwait(false));
        }

        // The memberships of the teams of the scope and of the filter; of every team to group by team.
        List<Guid> teams = [.. scope.Units.Where(static unit => unit.Type == AssignmentScope.Team).Select(static unit => unit.Id)];
        if (filterTeam is { } team)
        {
            teams.Add(team);
        }

        var memberships = everyTeam || teams.Count > 0
            ? new TeamMemberships(await structure.ListTeamMembershipsAsync(everyTeam ? null : teams, dates, cancellationToken).ConfigureAwait(false))
            : TeamMemberships.None;
        return new ReportReach(scope, within is null ? null : within.ToHashSet(), managers, departments, memberships);
    }
}
