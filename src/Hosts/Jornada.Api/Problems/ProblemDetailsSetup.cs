using Jornada.Api.Http;
using Microsoft.AspNetCore.Builder;

namespace Jornada.Api.Problems;

/// <summary>Wires Problem Details RFC 9457 for the whole host (05 §14.5): errors, status code pages and unhandled exceptions.</summary>
public static class ProblemDetailsSetup
{
    /// <summary>
    /// Registers <c>AddProblemDetails</c> with the normalizer of the host (so framework-generated problems follow the contract
    /// too) and the handler of unhandled exceptions.
    /// </summary>
    public static IServiceCollection AddJornadaProblemDetails(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = context => ProblemDetailsNormalizer.Normalize(context.HttpContext, context.ProblemDetails));
        services.AddExceptionHandler<GlobalExceptionHandler>();
        return services;
    }

    /// <summary>
    /// Adds the request id, the exception handler and the status code pages, in that order. Call it first in the pipeline: anything
    /// registered before it is not covered by the error contract.
    /// </summary>
    public static IApplicationBuilder UseJornadaProblemDetails(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseMiddleware<RequestIdMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        return app;
    }
}
