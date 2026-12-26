using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the reader of the accounts of the workers (<see cref="IEmployeeAccounts"/>; BLK-F1-021 part 21e-1).</summary>
public static class EmployeeAccountServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IEmployeeAccounts"/> and the context of <c>identity.TenantMembership</c> over the shared connection of the scope, once, after
    /// <c>AddJornadaPersistence</c>. It needs no secret, so the module Organization registers it in every host that adds it (the worker tells the workers).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddEmployeeAccounts(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(EmployeeAccountDbContext)))
        {
            services.AddDbContext<EmployeeAccountDbContext>(static (provider, options) => options.UseSqlServer(provider.GetRequiredService<UnitOfWorkConnection>().Connection));
        }

        services.TryAddScoped<IEmployeeAccounts, EmployeeAccounts>();
        return services;
    }

    /// <summary>
    /// What only the retention host registers (05 §4.4; 06 §8; ADR-IMP-015; BLK-F1-033 part 33g-1b), after the modules: <see cref="IEmployeeAccounts"/>
    /// through the signed procedure <c>retention.usp_FindEmployeeAccount</c>, because the role of its connection does not read
    /// <c>identity.TenantMembership</c>. It answers only the user of a worker, what the handlers of the personal data ask; no other host calls it.
    /// </summary>
    /// <param name="services">The services of the retention host.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddSignedEmployeeAccounts(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Replace(ServiceDescriptor.Scoped<IEmployeeAccounts, SignedEmployeeAccountReader>());
    }
}
