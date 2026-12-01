using System.Linq.Expressions;
using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The part of an <see cref="EmployeeScope"/> that depends on the structure of the organization, implemented by the module that owns it (Organization):
/// the employee records of a person, the employees under them (<c>org.ManagerClosure</c> of the current direct managers, D38) and the employees adscribed
/// to a unit today (<c>org.DepartmentClosure</c> for the subtree of a department). Never asked about the whole tenant nor about nothing:
/// <see cref="EmployeeScopeQueries"/> answers those without it.
/// </summary>
public interface IEmployeeScopeFilter
{
    /// <summary>
    /// A predicate over the id of an employee that a query provider translates (an <c>EXISTS</c> over the closure tables): an expression tree, never a
    /// compiled delegate.
    /// </summary>
    Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope);

    /// <summary>Whether the scope reaches that employee today.</summary>
    ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken);
}
