using System.Linq.Expressions;
using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The part of an <see cref="EmployeeScope"/> that depends on the structure of the organization, implemented by the module that owns it (Organization):
/// the employee record of a person (<see cref="EmployeeScope.Employee"/>), the employees under them (<c>org.ManagerClosure</c> of the current direct
/// managers, D38) and the employees adscribed to a unit today (<c>org.DepartmentClosure</c> for the subtree of a department).
/// <see cref="EmployeeScopeQueries"/> never asks it about the whole tenant nor about nothing: it answers those without it.
/// </summary>
public interface IEmployeeScopeFilter
{
    /// <summary>
    /// A predicate over the id of an employee that a query provider translates (an <c>EXISTS</c> over the tables of the structure): an expression tree,
    /// never a compiled delegate. Its body may read the <c>Value</c> of the id: with a selector <c>EmployeeId.From(column)</c>,
    /// <see cref="EmployeeScopeQueries"/> turns it into the column.
    /// </summary>
    Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope);

    /// <summary>Whether the scope reaches that employee today.</summary>
    ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken);

    /// <summary>
    /// The employees the scope reaches today, each once: for a query of another module, whose context cannot translate <see cref="InScope"/> (its body
    /// reads the tables of the structure through the context of their module) and whose rows only carry the id of an employee.
    /// </summary>
    ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken);
}
