using Jornada.Application.Authorization;
using Jornada.Infrastructure;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.Organization;

/// <summary>
/// Organization module (05 §3.2): employers, work sites, geofences, departments, teams, employees, employments, direct managers, scoped roles, policy groups and kiosks. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class OrganizationModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "org";

    /// <summary>
    /// Registers the module in the container: the context of the <c>org</c> schema, the roles of a person with their cache (<see cref="IAssignedRoles"/>,
    /// 05 §8.5), the structure of the organization for the scope of a permission (<see cref="IEmployeeScopeFilter"/>, 05 §4.6) and the command and query
    /// handlers and validators of this assembly (the structure of BLK-F1-002). The host provides the persistence
    /// (<c>AddJornadaPersistence</c>) and the clock (<c>AddJornadaTime</c>).
    /// </summary>
    public static IServiceCollection AddOrganizationModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<OrganizationDbContext>(Schema);
        services.AddHybridCache();
        services.AddScoped<IAssignedRoles, AssignedRolesReader>();
        services.AddScoped<IEmployeeScopeFilter, OrganizationScopeFilter>();
        return services.AddJornadaApplication(typeof(OrganizationModule).Assembly);
    }

    /// <summary>Applies the migrations of the <c>org</c> schema (06 §9.1: after <c>plat</c> and <c>identity</c>). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return OrganizationDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): API-Admin-Organization, today the structure (employers, their registrations
    /// with the IMSS, work sites, departments and teams) and the workers with their adscriptions (BLK-F1-002). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapStructureEndpoints().MapEmployeeEndpoints();
    }
}
