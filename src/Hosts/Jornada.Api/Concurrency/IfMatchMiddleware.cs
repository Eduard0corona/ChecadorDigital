using Jornada.Api.Problems;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Api.Concurrency;

/// <summary>
/// The precondition of 07 §1.6 on the endpoints that declare it (<see cref="EntityTagMetadata.RequiresIfMatch"/>): a request without <c>If-Match</c> gets
/// 428 <c>PreconditionRequired</c> before its handler runs, so a client that never read the resource cannot overwrite it. Whether the tag is still the
/// current version is decided by the handler, inside its transaction (412 <c>ConcurrencyConflict</c>). It runs after the authorization: a caller without
/// the permission gets 403, never a hint of what the operation would need.
/// </summary>
internal sealed class IfMatchMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var metadata = context.GetEndpoint()?.Metadata.GetMetadata<EntityTagMetadata>();
        if (metadata is { RequiresIfMatch: true } && string.IsNullOrWhiteSpace(context.Request.Headers.IfMatch.ToString()))
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status428PreconditionRequired,
                Title = "Falta la condición previa que exige la solicitud",
                Detail = "Esta operación requiere la cabecera If-Match con la ETag que devolvió la última lectura del recurso.",
            };
            problem.Extensions[ProblemDetailsNormalizer.CodeKey] = ProblemCodes.PreconditionRequired;
            ProblemDetailsNormalizer.Normalize(context, problem);
            await TypedResults.Problem(problem).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }
}

/// <summary>Registration of the precondition <c>If-Match</c> in the API host (07 §1.6).</summary>
internal static class ConcurrencySetup
{
    /// <summary>Adds the middleware: after routing and the authorization (it reads the metadata of the endpoint), before the endpoints.</summary>
    public static IApplicationBuilder UseJornadaIfMatch(this IApplicationBuilder app) => app.UseMiddleware<IfMatchMiddleware>();
}
