using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// The weeks of the weekly summary a caller reaches by D63 (DD-1): the worker in the scope today, which the read already requires, and also on at least one
/// date of the week by the structure of that date (<see cref="WorkdayReach.ReachesOn"/>: the manager, the employer, the work site, the department and the
/// teams of the date). A manager who receives a worker sees them from the week of the transfer, and the former manager sees nothing.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> a week is reached when the intersection with any of its seven dates is not empty, because its status, its version and its counts are one
/// value for the whole week: the week of the transfer is seen by both scopes as far as each reaches it today. The whole tenant reads no placements.
/// </remarks>
internal sealed class TimesheetWeekReach
{
    private readonly Func<EmployeePlacements, WorkdayReach>? _reach;
    private readonly IOrganizationQueries _organization;
    private readonly Dictionary<EmployeeId, EmployeePlacements?> _placements = [];

    private TimesheetWeekReach(Func<EmployeePlacements, WorkdayReach>? reach, IOrganizationQueries organization)
    {
        _reach = reach;
        _organization = organization;
    }

    /// <summary>The reach of <paramref name="scope"/> over the weeks: everything for the whole tenant.</summary>
    public static async Task<TimesheetWeekReach> OfAsync(
        EmployeeScope scope, IEmployeeScopeFilter scopeFilter, IReportStructure structure, IOrganizationQueries organization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var reach = scope.IsWholeTenant ? null : await WorkdayReach.ForScopeAsync(scope, scopeFilter, structure, cancellationToken).ConfigureAwait(false);
        return new TimesheetWeekReach(reach, organization);
    }

    /// <summary>Whether the caller reaches <paramref name="employee"/> on some date of the week of <paramref name="weekStart"/> (seven dates).</summary>
    public async Task<bool> ReachesAsync(EmployeeId employee, DateOnly weekStart, CancellationToken cancellationToken)
    {
        if (_reach is null)
        {
            return true;
        }

        if (!_placements.TryGetValue(employee, out var placements))
        {
            placements = await _organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
            _placements[employee] = placements;
        }

        if (placements is null)
        {
            return false;
        }

        var reach = _reach(placements);
        var start = LocalDate.FromDateOnly(weekStart);
        return Enumerable.Range(0, 7).Any(offset => reach.ReachesOn(start.PlusDays(offset)));
    }
}
