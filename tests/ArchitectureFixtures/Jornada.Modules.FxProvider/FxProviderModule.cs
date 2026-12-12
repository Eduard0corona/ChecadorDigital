using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.FxProvider;

/// <summary>Entry point of the fictional provider module of the architecture fixtures.</summary>
public static class FxProviderModule
{
    internal const string Schema = "fxprov";

    /// <summary>Registers nothing: the fixture has no services.</summary>
    public static IServiceCollection AddFxProviderModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }

    /// <summary>Maps nothing: the fixture has no endpoints.</summary>
    public static IEndpointRouteBuilder MapFxProviderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints;
    }
}
