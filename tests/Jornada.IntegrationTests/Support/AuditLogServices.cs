using System.Linq.Expressions;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// What the Compliance module needs from its host for the audit log (BLK-F1-003 part 3c-2b), for the tests that register the module for something else
/// (its data keys, the encryption of Organization): the chain of Integrity and an actor. The containers of the tests validate on build, so without them
/// the module does not resolve.
/// </summary>
internal static class AuditLogServices
{
    /// <summary>
    /// Registers the Integrity module, the system as the actor (unless the test gives its own) and, unless Organization gives the real ones, a scope filter
    /// that reaches no one and a tenant without members (the queries of the chains and of the audit log are not under test here).
    /// </summary>
    public static IServiceCollection AddAuditLogOfTheHost(this IServiceCollection services)
    {
        services.AddIntegrityModule();
        services.TryAddSingleton<IAuditActorAccessor, SystemAuditActorAccessor>();
        services.TryAddScoped<IEmployeeScopeFilter, NoOneInScope>();
        services.TryAddScoped<ITenantMembers, NoMembers>();
        return services;
    }

    /// <summary>A tenant nobody ever belonged to.</summary>
    internal sealed class NoMembers : ITenantMembers
    {
        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult(TenantMemberStatus.None);

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult<EmployeeId?>(null);

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult<TenantMember?>(null);

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<TenantMember>>([]);
    }

    /// <summary>A scope filter that reaches no one.</summary>
    internal sealed class NoOneInScope : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => static employee => false;

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => ValueTask.FromResult(false);

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>([]);
    }
}
