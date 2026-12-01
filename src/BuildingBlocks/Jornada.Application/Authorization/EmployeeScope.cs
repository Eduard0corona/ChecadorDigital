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
    private EmployeeScope(bool wholeTenant, UserId? person, bool ownRecords, bool team, ImmutableArray<OrganizationUnit> units)
    {
        IsWholeTenant = wholeTenant;
        Person = person;
        IncludesOwnRecords = ownRecords;
        IncludesTeam = team;
        Units = units;
    }

    /// <summary>Nobody: a person without a role that holds the permission, or a grant whose reach is not of employees (aggregates, platform).</summary>
    public static EmployeeScope Nothing { get; } = new(wholeTenant: false, person: null, ownRecords: false, team: false, []);

    /// <summary>Every employee of the tenant of the request (RLS still bounds the tenant).</summary>
    public static EmployeeScope WholeTenant { get; } = new(wholeTenant: true, person: null, ownRecords: false, team: false, []);

    /// <summary>Whether it reaches every employee of the tenant (and then nothing else matters).</summary>
    public bool IsWholeTenant { get; }

    /// <summary>The person of <see cref="IncludesOwnRecords"/> and <see cref="IncludesTeam"/>; null when the scope includes neither.</summary>
    public UserId? Person { get; }

    /// <summary>Whether it reaches the employee records of <see cref="Person"/> themselves (<c>S</c> of 07 §2.3).</summary>
    public bool IncludesOwnRecords { get; }

    /// <summary>Whether it reaches the employees under <see cref="Person"/> as current direct manager or delegate (<c>T</c> of 07 §2.3, D38).</summary>
    public bool IncludesTeam { get; }

    /// <summary>The units whose employees it reaches (<c>O</c> of 07 §2.3, bounded by the assignment), each once, in the order they joined.</summary>
    public ImmutableArray<OrganizationUnit> Units { get; }

    /// <summary>Whether it reaches nobody.</summary>
    public bool IsNothing => !IsWholeTenant && !IncludesOwnRecords && !IncludesTeam && Units.IsEmpty;

    /// <summary>The employee records of the person themselves.</summary>
    public static EmployeeScope OwnRecordsOf(UserId person) => new(wholeTenant: false, person, ownRecords: true, team: false, []);

    /// <summary>The employees under the person as current direct manager or delegate.</summary>
    public static EmployeeScope TeamOf(UserId person) => new(wholeTenant: false, person, ownRecords: false, team: true, []);

    /// <summary>The employees of a unit.</summary>
    public static EmployeeScope Within(OrganizationUnit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return new(wholeTenant: false, person: null, ownRecords: false, team: false, [unit]);
    }

    /// <summary>The employees that either scope reaches: the whole tenant absorbs everything else.</summary>
    /// <exception cref="ArgumentException">The scopes include the own records or the team of two different persons (they are always resolved for one).</exception>
    public EmployeeScope Union(EmployeeScope other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (IsWholeTenant || other.IsWholeTenant)
        {
            return WholeTenant;
        }

        if (Person is { } mine && other.Person is { } theirs && mine != theirs)
        {
            throw new ArgumentException("A scope is of one person: these include the records of two.", nameof(other));
        }

        return new(
            wholeTenant: false,
            Person ?? other.Person,
            IncludesOwnRecords || other.IncludesOwnRecords,
            IncludesTeam || other.IncludesTeam,
            [.. Units.Union(other.Units)]);
    }
}
