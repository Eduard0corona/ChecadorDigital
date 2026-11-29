using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the multi-tenant persistence (05 §4.3, §3.5). Lives in the DI namespace so the hosts find it without extra usings.</summary>
public static class PersistenceServiceCollectionExtensions
{
    /// <summary>The configuration key of the connection string of the application database.</summary>
    public const string ConnectionStringName = "Sql";

    /// <summary>
    /// Registers the tenant context (the current <see cref="TenantScope"/>), the two interceptors, one <see cref="UnitOfWorkConnection"/> per scope and the
    /// transactional <see cref="IUnitOfWork"/> (replacing any registered before), plus a check that refuses to start a Production host with a pass-through
    /// unit of work. The connection string (<c>ConnectionStrings:Sql</c>) is read on first use, not here: a host that never touches the database starts
    /// without one. In Azure it names the managed identity of the host, never a password (secrets only in Key Vault).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<ITenantContext, AmbientTenantContext>();
        services.TryAddSingleton<TenantSessionContextInterceptor>();
        services.TryAddSingleton<TenantStampingInterceptor>();
        services.TryAddScoped(_ => new UnitOfWorkConnection(() =>
            configuration.GetConnectionString(ConnectionStringName) is { Length: > 0 } connectionString
                ? connectionString
                : throw new InvalidOperationException($"The connection string 'ConnectionStrings:{ConnectionStringName}' is not configured.")));
        services.Replace(ServiceDescriptor.Scoped<IUnitOfWork, SqlUnitOfWork>());
        services.AddHostedService<UnitOfWorkStartupGuard>();
        return services;
    }

    /// <summary>
    /// Registers a module context over the shared connection of the scope, with the tenant interceptors and its migrations history in its own schema (05
    /// §13.1). Never pooled: the interceptors depend on the scope (05 §4.3).
    /// </summary>
    /// <typeparam name="TContext">The module context.</typeparam>
    /// <param name="services">The service collection (after <see cref="AddJornadaPersistence"/>).</param>
    /// <param name="schema">The schema of the module.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddTenantDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : TenantDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.AddDbContext<TContext>((provider, options) => options
            .UseSqlServer(provider.GetRequiredService<UnitOfWorkConnection>().Connection, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, schema))
            .AddInterceptors(provider.GetRequiredService<TenantSessionContextInterceptor>(), provider.GetRequiredService<TenantStampingInterceptor>()));
        return services;
    }
}
