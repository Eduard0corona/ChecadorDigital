using System.Security.Claims;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;

namespace Jornada.Application.Authorization;

/// <summary>
/// What a permission reaches for a person, from their assignments (05 §4.6, 07 §2.3): the union of the reach of each grant of the permission to a role
/// they hold, bounded by the scope of its assignment. The resolver of a request (<see cref="IScopeResolver"/>, over the session) and a job that acts for
/// a person without a session (the asynchronous export of a report, BLK-F1-032 part 32i-1, which resolves the scope of its requester again when it
/// generates) apply the same rules through it.
/// </summary>
public static class PermissionReach
{
    /// <summary>The claim of the methods of the authentication (RFC 8176).</summary>
    public const string MethodsClaim = "amr";

    /// <summary>The value of <see cref="MethodsClaim"/> that says the session passed a second factor.</summary>
    public const string MultiFactor = "mfa";

    /// <summary>Whether the session of <paramref name="user"/> passed a second factor (<c>amr</c> = <c>mfa</c>).</summary>
    public static bool PassedSecondFactor(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindAll(MethodsClaim).Any(static claim => claim.Value == MultiFactor);
    }

    /// <summary>
    /// The assignments whose role counts: a role that needs a second factor (06 ENT-Role <c>RequiresMfa</c>; SEC-024) only when <paramref name="multiFactor"/>.
    /// </summary>
    public static IReadOnlyList<AssignedRole> Counting(IEnumerable<AssignedRole> assigned, bool multiFactor)
    {
        ArgumentNullException.ThrowIfNull(assigned);
        return [.. assigned.Where(assignment => multiFactor || !assignment.Role.RequiresMfa)];
    }

    /// <summary>
    /// The union of the reaches of the grants of <paramref name="permission"/> with <paramref name="condition"/> to the roles of
    /// <paramref name="assignments"/> (of <paramref name="audience"/> only, when given), and whether one of them holds such a grant. The employee record of
    /// the person and the reach of a team are asked for only when a grant needs them.
    /// </summary>
    /// <param name="assignments">The assignments that count (<see cref="Counting"/>).</param>
    /// <param name="permission">The permission.</param>
    /// <param name="condition">The condition of the grants.</param>
    /// <param name="audience">The roles the read is for; null for every role.</param>
    /// <param name="employee">The employee record of the person in the tenant (null without one).</param>
    /// <param name="teamReach">How far the team of a manager goes in the tenant.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    public static async ValueTask<(EmployeeScope Scope, bool Held)> ResolveAsync(
        IReadOnlyList<AssignedRole> assignments,
        PermissionCode permission,
        PermissionCondition condition,
        IReadOnlyCollection<Role>? audience,
        Func<CancellationToken, ValueTask<EmployeeId?>> employee,
        Func<CancellationToken, ValueTask<ManagerReach>> teamReach,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(teamReach);
        if (PermissionMatrix.Find(permission) is not { } definition)
        {
            return (EmployeeScope.Nothing, false);
        }

        var scope = EmployeeScope.Nothing;
        var held = false;
        foreach (var assignment in assignments)
        {
            if (audience is not null && !audience.Contains(assignment.Role))
            {
                continue;
            }

            foreach (var grant in definition.Grants.Where(grant => grant.Role == assignment.Role && grant.Condition == condition))
            {
                held = true;
                var record = OfThePerson(grant.Scope, assignment) ? await employee(cancellationToken).ConfigureAwait(false) : null;
                var team = grant.Scope == PermissionScope.Team && record is not null
                    ? await teamReach(cancellationToken).ConfigureAwait(false)
                    : ManagerReach.DirectReports;
                scope = scope.Union(Reach(grant.Scope, assignment, record, team));
            }
        }

        return (scope, held);
    }

    /// <summary>
    /// What one grant reaches (07 §2.3, 05 §4.6). <c>S</c> and <c>T</c> are of the person, through their employee record: without one they reach nobody;
    /// <c>T</c> goes as far as <paramref name="team"/>.
    /// <c>O</c>, the site of a kiosk and even <c>A</c> are bounded by the scope of the assignment: the narrower of the two, so an assignment to one employer
    /// never reaches the whole tenant. Aggregates (D40: never one employee), the platform (no data of the workers) and an assisted access (its own grant,
    /// RF-PLT-007) reach no employee through a role.
    /// </summary>
    public static EmployeeScope Reach(PermissionScope reach, AssignedRole assignment, EmployeeId? employee, ManagerReach team)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        return reach switch
        {
            PermissionScope.Self => OwnRecordsOf(employee),
            PermissionScope.Team => employee is { } manager ? EmployeeScope.TeamOf(manager, team) : EmployeeScope.Nothing,
            PermissionScope.Tenant or PermissionScope.Organization or PermissionScope.Site => assignment.Scope switch
            {
                AssignmentScope.Tenant => EmployeeScope.WholeTenant,
                AssignmentScope.Self => OwnRecordsOf(employee),
                _ when assignment.ScopeId is { } unit && unit != Guid.Empty => EmployeeScope.Within(new OrganizationUnit(assignment.Scope, unit)),
                _ => EmployeeScope.Nothing,
            },
            _ => EmployeeScope.Nothing,
        };
    }

    /// <summary>Whether what the grant reaches is of the person themselves (their records or their team), so it needs their employee record.</summary>
    private static bool OfThePerson(PermissionScope reach, AssignedRole assignment) =>
        reach is PermissionScope.Self or PermissionScope.Team
        || (reach is PermissionScope.Tenant or PermissionScope.Organization or PermissionScope.Site && assignment.Scope is AssignmentScope.Self);

    private static EmployeeScope OwnRecordsOf(EmployeeId? employee) => employee is { } own ? EmployeeScope.OwnRecordsOf(own) : EmployeeScope.Nothing;
}
