using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.Integrity;

/// <summary>
/// Integrity module (05 §3.2): the hash chain, the daily WORM anchor, verification and manifest signing. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class IntegrityModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "integ";

    /// <summary>Registers the module services in the container. Nothing yet: see the SUPUESTO below.</summary>
    public static IServiceCollection AddIntegrityModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // SUPUESTO: Integrity references only SharedKernel (05 §3.4 table), so it cannot call AddJornadaApplication and registers
        // nothing yet. PREGUNTA ABIERTA: when its first block (IIntegrityLedger) needs Application or Infrastructure, see
        // src/Modules/README.md before adding that reference.
        return services;
    }

    /// <summary>
    /// Maps the module endpoints. There are none yet: the first functional block of the module adds them under its own
    /// <c>MapGroup</c> (05 §3.3). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapIntegrityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints;
    }
}
