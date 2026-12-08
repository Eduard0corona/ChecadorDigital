using Jornada.Application;
using Jornada.Infrastructure.Outbox;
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
    public const string ConnectionStringName = SqlConnectionStringSource.ConnectionStringName;

    /// <summary>
    /// Registers the tenant context (the current <see cref="TenantScope"/>), the two interceptors, one <see cref="UnitOfWorkConnection"/> per scope, the
    /// transactional <see cref="IUnitOfWork"/> (replacing any registered before), the <see cref="IOutbox"/> it writes before each commit and the
    /// <see cref="ISnapshotReader"/> over the same connection, plus a check that
    /// refuses to start a Production host with a pass-through unit of work. The connection string (<c>ConnectionStrings:Sql</c>) is read on first use, not here: a host that never touches the database starts
    /// without one. In Azure it names the managed identity of the host, never a password (secrets only in Key Vault).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddJornadaTime(); // the outbox stamps its messages (idempotent: TryAdd)
        services.TryAddSingleton<ITenantContext, AmbientTenantContext>();
        services.TryAddSingleton<TenantSessionContextInterceptor>();
        services.TryAddSingleton<TenantStampingInterceptor>();
        services.TryAddSingleton(SqlConnectionStringSource.FromConfiguration(configuration));
        services.TryAddScoped(provider => new UnitOfWorkConnection(provider.GetRequiredService<SqlConnectionStringSource>().Get));
        services.TryAddScoped<SqlUnitOfWork>();
        services.Replace(ServiceDescriptor.Scoped<IUnitOfWork>(static provider => provider.GetRequiredService<SqlUnitOfWork>()));

        // The reads of one point in time over the same connection (05 §11.4: the authority export, BLK-F1-029 part 29g-2).
        services.TryAddScoped<ISnapshotReader, SqlSnapshotReader>();

        // The transactional outbox (05 §9.1): the events of a command wait in the scope and are written in its transaction right before the commit.
        services.TryAddScoped<OutboxBuffer>();
        services.TryAddScoped<IOutbox>(provider => provider.GetRequiredService<OutboxBuffer>());
        OutboxServiceCollectionExtensions.Registry(services);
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

    /// <summary>
    /// Registers the <see cref="StandaloneTenantDbContextOptions{TContext}"/> of a module context: the same provider, interceptors and history table as
    /// <see cref="AddTenantDbContext{TContext}"/>, over a connection of its own instead of the shared one, for the writes that must not roll back with the
    /// command in progress. The module creates its context with them and <c>unitOfWork: null</c>.
    /// </summary>
    /// <typeparam name="TContext">The module context.</typeparam>
    /// <param name="services">The service collection (after <see cref="AddJornadaPersistence"/>).</param>
    /// <param name="schema">The schema of the module.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddStandaloneTenantDbContextOptions<TContext>(this IServiceCollection services, string schema)
        where TContext : TenantDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.TryAddSingleton(provider => new StandaloneTenantDbContextOptions<TContext>(
            provider.GetRequiredService<SqlConnectionStringSource>(),
            schema,
            provider.GetRequiredService<TenantSessionContextInterceptor>(),
            provider.GetRequiredService<TenantStampingInterceptor>()));
        return services;
    }
}
