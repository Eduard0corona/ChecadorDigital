using Jornada.Api.Problems;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Api.Tests;

/// <summary>
/// Endpoints that exist ONLY in the test host (<see cref="TestEndpointsApiFactory"/>): they let the tests drive every
/// <see cref="ErrorType"/>, a <see cref="Result"/>, an exception and the framework's own errors through the real pipeline. The real
/// host has none of them, and <c>NoTestEndpointsInRealHostTests</c> keeps it that way.
/// </summary>
internal static class TestEndpoints
{
    internal const string Prefix = "/__test";

    /// <summary>An input value that must never come back in a response or a log.</summary>
    internal const string SecretInput = "secret.person@example.com";

    internal static void Map(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Prefix);

        // The query string carries a "personal" value on purpose: Problem Details must not echo it, not even in instance.
        group.MapGet("/error/{type}", (string type, string? code) => ErrorFor(Enum.Parse<ErrorType>(type), code).ToProblem());

        group.MapGet("/result/ok", () => Result.Success(42).ToHttpResult());
        group.MapGet("/result/unit", () => Result.Success().ToHttpResult());
        group.MapGet("/result/failure", () => Result.Failure<int>(Error.NotFound(ErrorCodes.NotFound, "No se encontró el empleado.")).ToHttpResult());

        group.MapGet("/ok", () => TypedResults.Ok("pong"));

        // A bare status with no body, as a rate limiter or an If-Match check would write it: status code pages and the normalizer
        // must give it the shape and the code of the catalogue.
        group.MapGet("/status/{status:int}", (int status) => Results.StatusCode(status));
        group.MapGet("/throw", () =>
        {
            throw new InvalidOperationException($"{SecretInput} could not be processed");
        });

        group.MapPost("/echo", (EchoBody body) => TypedResults.Ok(body));
    }

    private static Error ErrorFor(ErrorType type, string? code) => type switch
    {
        ErrorType.Validation => Error.Validation(
            code ?? ErrorCodes.ValidationFailed,
            "Hay campos con datos inválidos.",
            new Dictionary<string, string[]> { ["email"] = ["El correo no tiene un formato válido."] }),
        ErrorType.NotFound => Error.NotFound(code ?? ErrorCodes.NotFound, "No se encontró el empleado."),
        ErrorType.Conflict => Error.Conflict(code ?? "Conflict", "La operación entra en conflicto con el estado actual."),
        ErrorType.Forbidden => Error.Forbidden(code ?? ErrorCodes.Forbidden, "No tienes permiso para esta acción."),
        ErrorType.Unauthorized => Error.Unauthorized(code ?? ErrorCodes.Unauthenticated, "Inicia sesión para continuar."),
        ErrorType.Failure => Error.Failure(code ?? "InternalError", "No fue posible completar la operación."),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    internal sealed record EchoBody(string Name);

    /// <summary>
    /// Maps <see cref="TestEndpoints"/> into the route builder of the application once its pipeline is composed (request id,
    /// exception handler, status code pages, routing), so the endpoints sit behind all of it exactly like real ones.
    /// </summary>
    internal sealed class StartupFilter : IStartupFilter
    {
        // The key under which UseRouting publishes the route builder of the application (for a WebApplication, the application itself).
        // It is an ASP.NET Core internal name used only by tests: if it ever changes the host fails to start and every test fails loudly.
        private const string EndpointRouteBuilderKey = "__EndpointRouteBuilder";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            var routes = app.Properties.TryGetValue(EndpointRouteBuilderKey, out var builder) ? builder as IEndpointRouteBuilder : null;
            Map(routes ?? throw new InvalidOperationException("The route builder of the application is not available: the internal key changed."));
        };
    }
}
