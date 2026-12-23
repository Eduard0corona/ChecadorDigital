using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The workdays of one worker a person sees with <c>Punch.View</c> (07 <c>GET /employees/{employeeId}/workdays</c>; D54 DD-1 with the rules of D63): the
/// scope must reach the worker today (otherwise the read is a 404), and each workday is seen when the structure of its date also falls in the scope: the
/// manager of its date (the team of the person), its employer, its work site, its department (with those under it) or a team the worker was in that day.
/// The intersection of both readings never shows more than either: a manager who receives a transferred worker sees them from the date of the transfer,
/// and the former manager sees nothing (D63).
/// </summary>
/// <param name="Scope">The scope of <c>Punch.View</c> of the caller.</param>
/// <param name="Placements">Where the worker was placed over time (their manager and their teams of each date).</param>
/// <param name="Managers">
/// The managers of the team of the scope: the person, and with <see cref="ManagerReach.WholeChain"/> everyone under them today. A workday is of the team
/// when the manager of its date is one of them.
/// </param>
/// <param name="Departments">The departments of the scope with every department under them in the tree of today.</param>
/// <remarks>
/// SUPUESTO: as the reports on screen (BLK-F1-032, <c>ReportReach</c> of Reporting) read it; the employer, the work site and the department of the date
/// are those the calculation kept in the row (06 ENT-WorkdayRecord), the manager and the teams those of Organization for the date.
/// </remarks>
internal sealed record WorkdayReach(EmployeeScope Scope, EmployeePlacements Placements, IReadOnlySet<EmployeeId> Managers, IReadOnlySet<Guid> Departments)
{
    /// <summary>Whether the caller sees the workday of <paramref name="date"/> kept under that employer, work site and department.</summary>
    public bool Reaches(LocalDate date, Guid employerId, Guid workSiteId, Guid? departmentId) => Matches(date, employerId, workSiteId, departmentId);

    /// <summary>
    /// Whether the caller reaches the worker on <paramref name="date"/> by the structure Organization has for that date: the labour relation, the
    /// adscription (its work site and department), the manager and the teams in force on it. For a record that keeps no structure of its own, such as a
    /// weekly summary (BLK-F1-028 part 28f-1a).
    /// </summary>
    public bool ReachesOn(LocalDate date)
    {
        var adscription = Placements.AdscriptionOn(date);
        return Matches(date, Placements.EmploymentOn(date)?.EmployerId, adscription?.WorkSiteId, adscription?.DepartmentId);
    }

    /// <summary>
    /// The reach of <paramref name="scope"/> for any worker: the chain under the manager and the subtrees of the departments are read once, and each worker
    /// adds their placements. For a read of many workers, such as the progress of a week.
    /// </summary>
    public static async Task<Func<EmployeePlacements, WorkdayReach>> ForScopeAsync(
        EmployeeScope scope, IEmployeeScopeFilter scopeFilter, IReportStructure structure, CancellationToken cancellationToken)
    {
        var (managers, departments) = await SetsAsync(scope, scopeFilter, structure, cancellationToken).ConfigureAwait(false);
        return placements => new WorkdayReach(scope, placements, managers, departments);
    }

    private bool Matches(LocalDate date, Guid? employerId, Guid? workSiteId, Guid? departmentId)
    {
        if (Scope.IsWholeTenant
            || (Scope.IncludesOwnRecords && Scope.Employee == Placements.Employee)
            || (Scope.IncludesTeam && Placements.ManagerOn(date) is { } manager && Managers.Contains(manager)))
        {
            return true;
        }

        return Scope.Units.Any(unit => unit.Type switch
        {
            AssignmentScope.Employer => employerId is { } employer && employer == unit.Id,
            AssignmentScope.WorkSite => workSiteId is { } site && site == unit.Id,
            AssignmentScope.Department => departmentId is { } department && Departments.Contains(department),
            AssignmentScope.Team => Placements.TeamsOn(date).Any(team => team.TeamId == unit.Id),
            _ => false,
        });
    }

    /// <summary>
    /// The reach of <paramref name="scope"/> over the workdays of the worker of <paramref name="placements"/>: one read for the chain under the manager
    /// (only with the whole chain) and one for the subtree of each department of the scope; nothing for the whole tenant.
    /// </summary>
    public static async Task<WorkdayReach> OfAsync(
        EmployeeScope scope, EmployeePlacements placements, IEmployeeScopeFilter scopeFilter, IReportStructure structure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placements);
        var (managers, departments) = await SetsAsync(scope, scopeFilter, structure, cancellationToken).ConfigureAwait(false);
        return new WorkdayReach(scope, placements, managers, departments);
    }

    private static async Task<(HashSet<EmployeeId> Managers, HashSet<Guid> Departments)> SetsAsync(
        EmployeeScope scope, IEmployeeScopeFilter scopeFilter, IReportStructure structure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(scopeFilter);
        ArgumentNullException.ThrowIfNull(structure);
        HashSet<EmployeeId> managers = [];
        HashSet<Guid> departments = [];
        if (scope.IsWholeTenant)
        {
            return (managers, departments);
        }

        if (scope.IncludesTeam && scope.Employee is { } person)
        {
            managers.Add(person);
            if (scope.TeamReach == ManagerReach.WholeChain)
            {
                managers.UnionWith(await scopeFilter.EmployeesAsync(EmployeeScope.TeamOf(person, ManagerReach.WholeChain), cancellationToken).ConfigureAwait(false));
            }
        }

        foreach (var unit in scope.Units.Where(static unit => unit.Type == AssignmentScope.Department))
        {
            departments.UnionWith(await structure.GetDepartmentSubtreeAsync(unit.Id, cancellationToken).ConfigureAwait(false));
        }

        return (managers, departments);
    }
}
