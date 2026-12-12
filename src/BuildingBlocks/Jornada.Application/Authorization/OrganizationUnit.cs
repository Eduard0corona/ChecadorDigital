namespace Jornada.Application.Authorization;

/// <summary>
/// A unit of the organization that bounds a role assignment (05 §4.6): an employer, a work site, a department (with its subtree) or a team. The whole
/// tenant and the person themselves are not units: <see cref="EmployeeScope"/> says them apart.
/// </summary>
public sealed record OrganizationUnit
{
    /// <summary>A unit of the given type.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is <see cref="AssignmentScope.Tenant"/> or <see cref="AssignmentScope.Self"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="id"/> is the empty UUID.</exception>
    public OrganizationUnit(AssignmentScope type, Guid id)
    {
        if (type is not (AssignmentScope.Employer or AssignmentScope.WorkSite or AssignmentScope.Department or AssignmentScope.Team))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "A unit is an employer, a work site, a department or a team.");
        }

        if (id == Guid.Empty)
        {
            throw new ArgumentException("A unit has an id.", nameof(id));
        }

        Type = type;
        Id = id;
    }

    /// <summary>The type of the unit.</summary>
    public AssignmentScope Type { get; }

    /// <summary>The employer, work site, department or team.</summary>
    public Guid Id { get; }
}
