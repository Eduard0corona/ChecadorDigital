using Jornada.Api.Http;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Api.Problems;

/// <summary>Wires Problem Details RFC 9457 for the whole host (05 §14.5): errors, status code pages and unhandled exceptions.</summary>
public static class ProblemDetailsSetup
{
    /// <summary>
    /// Registers <c>AddProblemDetails</c> with the normalizer of the host (so framework-generated problems follow the contract
    /// too), the handler of unhandled exceptions and the writer of the errors that endpoints return (<see cref="IErrorResponseWriter"/>).
    /// </summary>
    public static IServiceCollection AddJornadaProblemDetails(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = context => ProblemDetailsNormalizer.Normalize(context.HttpContext, context.ProblemDetails));
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // The errors that endpoints return through ToProblem (Infrastructure), including those of the modules, are written here.
        services.AddSingleton<IErrorResponseWriter, ProblemErrorResponseWriter>();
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
        app.UseStatusCodePages(WriteStatusCodeProblemAsync);
        return app;
    }

    /// <summary>
    /// A bare status of the framework (404 of routing, 405, a rate limiter that writes no body) as Problem Details, whatever the client accepts. The default
    /// handler writes through <c>IProblemDetailsService</c>, whose default writer refuses an <c>Accept</c> without JSON and leaves <c>text/plain</c> with no
    /// <c>code</c> nor <c>traceId</c>; 07 §1.3 says every 4xx/5xx is <c>application/problem+json</c>. <see cref="TypedResults.Problem(ProblemDetails)"/> tries the
    /// service first and writes JSON itself when the service declines.
    /// </summary>
    private static Task WriteStatusCodeProblemAsync(StatusCodeContext statusCodeContext)
    {
        var context = statusCodeContext.HttpContext;
        var problem = new ProblemDetails { Status = context.Response.StatusCode };
        ProblemDetailsNormalizer.Normalize(context, problem);
        return TypedResults.Problem(problem).ExecuteAsync(context);
    }
}
