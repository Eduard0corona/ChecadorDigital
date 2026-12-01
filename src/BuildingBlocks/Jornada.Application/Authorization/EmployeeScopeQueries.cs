using System.Linq.Expressions;
using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>How a query and a check of one employee apply an <see cref="EmployeeScope"/> (05 §4.6: every query applies <c>.WhereInScope(scope)</c>).</summary>
public static class EmployeeScopeQueries
{
    /// <summary>
    /// Keeps the rows of the employees the scope reaches: all of them for the whole tenant (RLS bounds it), none for nothing, and otherwise the predicate of
    /// <paramref name="filter"/> on the employee of each row, composed into one expression a query provider translates.
    /// </summary>
    /// <param name="source">The query.</param>
    /// <param name="scope">The scope of the person for the permission of the query.</param>
    /// <param name="filter">The structure of the organization.</param>
    /// <param name="employee">The employee of a row.</param>
    public static IQueryable<T> WhereInScope<T>(this IQueryable<T> source, EmployeeScope scope, IEmployeeScopeFilter filter, Expression<Func<T, EmployeeId>> employee)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(employee);
        if (scope.IsWholeTenant)
        {
            return source;
        }

        if (scope.IsNothing)
        {
            return source.Where(static _ => false);
        }

        var inScope = filter.InScope(scope);
        var body = new Substitution(inScope.Parameters[0], employee.Body).Visit(inScope.Body);
        return source.Where(Expression.Lambda<Func<T, bool>>(body, employee.Parameters));
    }

    /// <summary>Whether the scope reaches the employee: always for the whole tenant, never for nothing, and otherwise what <paramref name="filter"/> says.</summary>
    public static async ValueTask<bool> IncludesAsync(this EmployeeScope scope, EmployeeId employee, IEmployeeScopeFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(filter);
        if (scope.IsWholeTenant)
        {
            return true;
        }

        return !scope.IsNothing && await filter.ContainsAsync(scope, employee, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Replaces the parameter of the predicate with the employee of the row (no <c>Invoke</c>, which a query provider cannot translate).</summary>
    private sealed class Substitution(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : base.VisitParameter(node);
    }
}
