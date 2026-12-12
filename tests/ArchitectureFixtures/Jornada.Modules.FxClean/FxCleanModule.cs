using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.FxClean;

/// <summary>Entry point of the clean fictional module of the architecture fixtures.</summary>
public static class FxCleanModule
{
    internal const string Schema = "fxclean";

    /// <summary>Registers nothing: the fixture has no services.</summary>
    public static IServiceCollection AddFxCleanModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }

    /// <summary>Maps nothing: the fixture has no endpoints.</summary>
    public static IEndpointRouteBuilder MapFxCleanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints;
    }
}
