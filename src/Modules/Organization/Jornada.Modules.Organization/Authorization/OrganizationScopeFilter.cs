using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Authorization;

/// <summary>
/// The structure of the organization for <see cref="EmployeeScope"/> (05 §4.6): one predicate of <c>EXISTS</c> over the tables of the module, which a query
/// composes (<c>WhereInScope</c>) and a check of one employee runs. Row-level security and the tenant filter bound the tenant; this bounds the
/// organization inside it.
/// <list type="bullet">
/// <item>The own records: the employee record of the person (the link of their membership).</item>
/// <item>The team: the direct reports of the person in <c>org.ManagerClosure</c> (depth 1), or every worker under them at any depth when the policy of
/// the tenant gives the whole chain (<see cref="EmployeeScope.TeamReach"/>). The closure holds only the open assignments, so a change of manager moves the
/// team at once.</item>
/// <item>A work site, a department (with its subtree, through <c>org.DepartmentClosure</c>) or an employer: the adscription of today of the worker, the
/// same one their view shows (<c>EmployeeData.TodayAsync</c>): the last one that has started at its work site, today in the zone of that work site, or the
/// first one when none has started yet. The employer is the one of the labour relation of that adscription. A worker who left stays with the units of their
/// last adscription (human resources rehires them there); one who moves on a later day changes units that day.</item>
/// <item>A team as a unit: the memberships in force today at the work site of that adscription.</item>
/// </list>
/// </summary>
internal sealed class OrganizationScopeFilter(OrganizationDbContext context, IClock clock) : IEmployeeScopeFilter
{
    public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var predicate = Predicate(scope);
        var employee = Expression.Parameter(typeof(EmployeeId), "employee");
        var body = new Rebind(predicate.Parameters[0], Expression.Property(employee, nameof(EmployeeId.Value))).Visit(predicate.Body);
        return Expression.Lambda<Func<EmployeeId, bool>>(body, employee);
    }

    public async ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var id = employee.Value;
        return await context.Employees.AsNoTracking()
            .Where(row => row.Id == id)
            .Select(static row => row.Id)
            .Where(Predicate(scope))
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var ids = await context.Employees.AsNoTracking()
            .Select(static row => row.Id)
            .Where(Predicate(scope))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. ids.Select(EmployeeId.From)];
    }

    /// <summary>The predicate over the id of an employee: the union of what each part of the scope reaches.</summary>
    private Expression<Func<Guid, bool>> Predicate(EmployeeScope scope)
    {
        if (scope.IsWholeTenant)
        {
            return static _ => true;
        }

        List<Expression<Func<Guid, bool>>> parts = [];
        if (scope.Employee is { } person)
        {
            var me = person.Value;
            if (scope.IncludesOwnRecords)
            {
                parts.Add(employee => employee == me);
            }

            if (scope.IncludesTeam)
            {
                // The closure has no row of a worker with themselves, so a manager never reaches themselves by the team at any depth. The bound has the
                // type of the column (smallint): EF gives the parameter the type of the column it is compared with, and a wider value would overflow it.
                var deepest = scope.TeamReach == ManagerReach.WholeChain ? short.MaxValue : (short)1;
                parts.Add(employee => context.ManagerClosures.Any(link => link.AncestorEmployeeId == me && link.DescendantEmployeeId == employee && link.Depth <= deepest));
            }
        }

        if (!scope.Units.IsEmpty)
        {
            var current = Current(Adscriptions());
            List<Guid> employers = Ids(scope, AssignmentScope.Employer), sites = Ids(scope, AssignmentScope.WorkSite);
            List<Guid> departments = Ids(scope, AssignmentScope.Department), teams = Ids(scope, AssignmentScope.Team);
            if (employers.Count > 0)
            {
                parts.Add(employee => current.Any(adscription =>
                    adscription.EmployeeId == employee
                    && context.Employments.Any(employment =>
                        employment.EmployeeId == employee
                        && employers.Contains(employment.EmployerId)
                        && employment.HireDate <= adscription.ValidFrom
                        && (employment.TerminationDate == null || employment.TerminationDate >= adscription.ValidFrom))));
            }

            if (sites.Count > 0)
            {
                parts.Add(employee => current.Any(adscription => adscription.EmployeeId == employee && sites.Contains(adscription.WorkSiteId)));
            }

            if (departments.Count > 0)
            {
                parts.Add(employee => current.Any(adscription =>
                    adscription.EmployeeId == employee
                    && context.DepartmentClosures.Any(link => departments.Contains(link.AncestorId) && link.DescendantId == adscription.DepartmentId)));
            }

            if (teams.Count > 0)
            {
                parts.Add(employee => current.Any(adscription =>
                    adscription.EmployeeId == employee
                    && context.TeamMemberships.Any(membership =>
                        membership.EmployeeId == employee
                        && teams.Contains(membership.TeamId)
                        && membership.ValidFrom <= adscription.Today
                        && (membership.ValidTo == null || membership.ValidTo > adscription.Today))));
            }
        }

        return Or(parts);
    }

    /// <summary>
    /// Every adscription with today at its work site. A work site has one of the zones of Mexico (<see cref="MexicoTimeZones.All"/>), whose dates at
    /// one instant are at most three (they are two hours and a half apart): each date is a parameter and each work site takes the one of its zone, so the
    /// whole query runs in SQL. A zone outside the list, which the validation of a work site never stores, takes the earliest date.
    /// </summary>
    private IQueryable<Adscription> Adscriptions()
    {
        var now = clock.GetCurrentInstant();
        var zones = MexicoTimeZones.All.Select(zone => (Zone: zone, Day: now.InZone(DateTimeZoneProviders.Tzdb[zone]).Date.ToDateOnly())).ToList();
        var days = zones.Select(static zone => zone.Day).Distinct().Order().ToList();
        if (days.Count is 0 or > 3)
        {
            throw new InvalidOperationException("The zones of Mexico have one, two or three dates at one instant.");
        }

        var first = days[0];
        var second = days.Count > 1 ? days[1] : first;
        var third = days.Count > 2 ? days[2] : second;
        List<string> onSecond = days.Count > 1 ? [.. zones.Where(zone => zone.Day == second).Select(static zone => zone.Zone)] : [];
        List<string> onThird = days.Count > 2 ? [.. zones.Where(zone => zone.Day == third).Select(static zone => zone.Zone)] : [];
        return from assignment in context.EmployeeAssignments
               join site in context.WorkSites on assignment.WorkSiteId equals site.Id
               select new Adscription
               {
                   EmployeeId = assignment.EmployeeId,
                   WorkSiteId = assignment.WorkSiteId,
                   DepartmentId = assignment.DepartmentId,
                   ValidFrom = assignment.ValidFrom,
                   Today = onThird.Contains(site.TimeZone) ? third : onSecond.Contains(site.TimeZone) ? second : first,
               };
    }

    /// <summary>
    /// The adscription of today of each worker: no later one has started, and it has started itself or it is the first one (a worker hired on a later day).
    /// </summary>
    private static IQueryable<Adscription> Current(IQueryable<Adscription> adscriptions)
    {
        var started = adscriptions.Where(static adscription => adscription.ValidFrom <= adscription.Today);
        return adscriptions.Where(adscription =>
            !started.Any(later => later.EmployeeId == adscription.EmployeeId && later.ValidFrom > adscription.ValidFrom)
            && (adscription.ValidFrom <= adscription.Today
                || !adscriptions.Any(earlier => earlier.EmployeeId == adscription.EmployeeId && earlier.ValidFrom < adscription.ValidFrom)));
    }

    private static List<Guid> Ids(EmployeeScope scope, AssignmentScope type) =>
        [.. scope.Units.Where(unit => unit.Type == type).Select(static unit => unit.Id)];

    /// <summary>The parts joined with <c>OR</c> over one parameter; false without parts (nobody).</summary>
    private static Expression<Func<Guid, bool>> Or(List<Expression<Func<Guid, bool>>> parts)
    {
        if (parts.Count == 0)
        {
            return static _ => false;
        }

        var employee = parts[0].Parameters[0];
        var body = parts[0].Body;
        foreach (var part in parts.Skip(1))
        {
            body = Expression.OrElse(body, new Rebind(part.Parameters[0], employee).Visit(part.Body));
        }

        return Expression.Lambda<Func<Guid, bool>>(body, employee);
    }

    /// <summary>An adscription with the date of today at its work site (a projection only the queries of this filter compose).</summary>
    private sealed class Adscription
    {
        public Guid EmployeeId { get; init; }

        public Guid WorkSiteId { get; init; }

        public Guid? DepartmentId { get; init; }

        public DateOnly ValidFrom { get; init; }

        public DateOnly Today { get; init; }
    }

    /// <summary>Replaces a parameter with an expression (no <c>Invoke</c>, which a query provider cannot translate).</summary>
    private sealed class Rebind(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : base.VisitParameter(node);
    }
}
