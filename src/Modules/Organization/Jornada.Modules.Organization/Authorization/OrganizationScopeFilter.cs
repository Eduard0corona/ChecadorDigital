using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Authorization;

/// <summary>
/// The structure of the organization for <see cref="EmployeeScope"/> (05 §4.6). The module has no structure yet: employees, adscriptions, direct managers
/// and the closure tables (<c>org.ManagerClosure</c>, <c>org.DepartmentClosure</c>) arrive with BLK-F1-002. With no employee there is no employee record of
/// a person, no team and nobody adscribed to a unit, so the predicate is false and the answer is no: it fails closed, and only the whole tenant reaches
/// anyone (the whole tenant never gets here). BLK-F1-002 turns both into the <c>EXISTS</c> over those tables.
/// </summary>
internal sealed class OrganizationScopeFilter : IEmployeeScopeFilter
{
    public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return static _ => false;
    }

    public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return ValueTask.FromResult(false);
    }
}
