using System.Collections.Immutable;
using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The employees whose data a person reaches with one permission in the tenant of the request (05 §4.6): a set of predicates, resolved per request from
/// the matrix and the valid assignments (<see cref="IScopeResolver"/>), applied by the queries with
/// <see cref="EmployeeScopeQueries.WhereInScope{T}(IQueryable{T}, EmployeeScope, IEmployeeScopeFilter, System.Linq.Expressions.Expression{Func{T, EmployeeId}})"/>
/// and by the authorization of one employee. RLS bounds the tenant; this bounds the organization inside it. <see cref="Nothing"/> reaches nobody.
/// </summary>
public sealed class EmployeeScope
{
    private EmployeeScope(bool wholeTenant, EmployeeId? employee, bool ownRecords, bool team, ImmutableArray<OrganizationUnit> units, ManagerReach teamReach = ManagerReach.DirectReports)
    {
        IsWholeTenant = wholeTenant;
        Employee = employee;
        IncludesOwnRecords = ownRecords;
        IncludesTeam = team;
        Units = units;
        TeamReach = teamReach;
    }

    /// <summary>Nobody: a person without a role that holds the permission, or a grant whose reach is not of employees (aggregates, platform).</summary>
    public static EmployeeScope Nothing { get; } = new(wholeTenant: false, employee: null, ownRecords: false, team: false, []);

    /// <summary>Every employee of the tenant of the request (RLS still bounds the tenant).</summary>
    public static EmployeeScope WholeTenant { get; } = new(wholeTenant: true, employee: null, ownRecords: false, team: false, []);

    /// <summary>Whether it reaches every employee of the tenant (and then nothing else matters).</summary>
    public bool IsWholeTenant { get; }

    /// <summary>
    /// The employee record of the person of <see cref="IncludesOwnRecords"/> and <see cref="IncludesTeam"/> (the link of their membership in the tenant,
    /// 06 ENT-TenantMembership); null when the scope includes neither. A person without an employee record has neither own records nor a team.
    /// </summary>
    public EmployeeId? Employee { get; }

    /// <summary>Whether it reaches <see cref="Employee"/>, the record of the person themselves (<c>S</c> of 07 §2.3).</summary>
    public bool IncludesOwnRecords { get; }

    /// <summary>Whether it reaches the employees under <see cref="Employee"/> as current direct manager or delegate (<c>T</c> of 07 §2.3, D38).</summary>
    public bool IncludesTeam { get; }

    /// <summary>How far the team of <see cref="IncludesTeam"/> goes: the direct reports, or the whole chain (<see cref="IManagerReachPolicy"/>).</summary>
    public ManagerReach TeamReach { get; }

    /// <summary>The units whose employees it reaches (<c>O</c> of 07 §2.3, bounded by the assignment), each once, in the order they joined.</summary>
    public ImmutableArray<OrganizationUnit> Units { get; }

    /// <summary>Whether it reaches nobody.</summary>
    public bool IsNothing => !IsWholeTenant && !IncludesOwnRecords && !IncludesTeam && Units.IsEmpty;

    /// <summary>The records of the person themselves, whose employee record is <paramref name="employee"/>.</summary>
    public static EmployeeScope OwnRecordsOf(EmployeeId employee) => new(wholeTenant: false, Require(employee), ownRecords: true, team: false, []);

    /// <summary>
    /// The employees under the person whose employee record is <paramref name="manager"/>, as current direct manager or delegate: the direct reports, or
    /// the whole chain under them when <paramref name="reach"/> says so.
    /// </summary>
    public static EmployeeScope TeamOf(EmployeeId manager, ManagerReach reach = ManagerReach.DirectReports) =>
        Enum.IsDefined(reach)
            ? new(wholeTenant: false, Require(manager), ownRecords: false, team: true, [], reach)
            : throw new ArgumentOutOfRangeException(nameof(reach), "Unknown reach of a manager.");

    /// <summary>The employees of a unit.</summary>
    public static EmployeeScope Within(OrganizationUnit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return new(wholeTenant: false, employee: null, ownRecords: false, team: false, [unit]);
    }

    /// <summary>The employees that either scope reaches: the whole tenant absorbs everything else, and the wider team reach the narrower.</summary>
    /// <exception cref="ArgumentException">The scopes include the own records or the team of two different employees (they are always resolved for one person).</exception>
    public EmployeeScope Union(EmployeeScope other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (IsWholeTenant || other.IsWholeTenant)
        {
            return WholeTenant;
        }

        if (Employee is { } mine && other.Employee is { } theirs && mine != theirs)
        {
            throw new ArgumentException("A scope is of one person: these include the records of two.", nameof(other));
        }

        var reach = (IncludesTeam && TeamReach == ManagerReach.WholeChain) || (other.IncludesTeam && other.TeamReach == ManagerReach.WholeChain)
            ? ManagerReach.WholeChain
            : ManagerReach.DirectReports;
        return new(
            wholeTenant: false,
            Employee ?? other.Employee,
            IncludesOwnRecords || other.IncludesOwnRecords,
            IncludesTeam || other.IncludesTeam,
            [.. Units.Union(other.Units)],
            reach);
    }

    private static EmployeeId Require(EmployeeId employee) =>
        employee == default ? throw new ArgumentException("The default id is not an employee.", nameof(employee)) : employee;
}
