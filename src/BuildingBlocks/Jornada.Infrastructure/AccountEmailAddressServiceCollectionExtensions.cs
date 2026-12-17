using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the reader of the addresses of the accounts (<see cref="IAccountEmailAddresses"/>; BLK-F1-021 part 21f).</summary>
public static class AccountEmailAddressServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IAccountEmailAddresses"/> and its context of <c>identity.User</c> and <c>identity.TenantMembership</c> over the shared connection
    /// of the scope, once, after <c>AddJornadaPersistence</c>. Only the worker registers it, for the e-mail of the notifications.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddAccountEmailAddresses(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(AccountEmailDbContext)))
        {
            services.AddDbContext<AccountEmailDbContext>(static (provider, options) => options.UseSqlServer(provider.GetRequiredService<UnitOfWorkConnection>().Connection));
        }

        services.TryAddScoped<IAccountEmailAddresses, AccountEmailAddresses>();
        return services;
    }
}
