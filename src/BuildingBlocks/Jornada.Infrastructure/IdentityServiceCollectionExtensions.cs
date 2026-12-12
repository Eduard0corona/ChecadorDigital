using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the schema <c>identity</c> (06 §3.2) for the identity host.</summary>
public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="JornadaIdentityDbContext"/> over the connection string of the host (<c>ConnectionStrings:Sql</c>, read on first use), with its history in <c>identity.__EFMigrationsHistory</c>.
    /// The context is not tenant-scoped: the schema has no row-level security (06 §4.2).
    /// </summary>
    /// <remarks>
    /// It also fixes the schema version of the stores of Identity (<see cref="IdentitySchemaVersions.Version3"/>, with passkeys): the context reads it from
    /// the service provider of the host, and a host that left it unset would build a model without passkeys, different from the migrations.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration of the host.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaIdentityStore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(SqlConnectionStringSource.FromConfiguration(configuration));
        return services.AddJornadaIdentityStore();
    }

    /// <summary>
    /// Like <see cref="AddJornadaIdentityStore(IServiceCollection, IConfiguration)"/>, over the <see cref="SqlConnectionStringSource"/> already registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaIdentityStore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Configure<IdentityOptions>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3);
        services.AddDbContext<JornadaIdentityDbContext>((provider, options) => options.UseSqlServer(
            provider.GetRequiredService<SqlConnectionStringSource>().Get(),
            sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, JornadaIdentityDbContext.Schema)));
        return services;
    }
}
