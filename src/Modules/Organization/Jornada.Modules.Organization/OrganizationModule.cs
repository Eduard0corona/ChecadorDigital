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

    /// <summary>Registers the module in the container: the command and query handlers and validators of this assembly (none yet).</summary>
    public static IServiceCollection AddOrganizationModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddJornadaApplication(typeof(OrganizationModule).Assembly);
    }

    /// <summary>
    /// Maps the module endpoints. There are none yet: the first functional block of the module adds them under its own
    /// <c>MapGroup</c> (05 §3.3). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints;
    }
}
