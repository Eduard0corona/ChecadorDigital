using System.Collections.Concurrent;
using Jornada.Api.Idempotency;
using Jornada.Api.Problems;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>
    /// A header that only the test host reads: <c>{tenant}|{subject}</c> makes the request of that person, authenticated, before the pipeline of the host
    /// (its authentication finds no token and leaves the person as it is). An empty tenant makes a session without a tenant.
    /// </summary>
    internal const string TestPersonHeader = "X-Test-Person";

    internal static void Map(IEndpointRouteBuilder routes)
    {
        // Anonymous on purpose: they test the pipeline (Problem Details, idempotency, headers), not the authorization, which denies what declares nothing.
        var group = routes.MapGroup(Prefix).AllowAnonymous();

        // The query string carries a "personal" value on purpose: Problem Details must not echo it, not even in instance.
        group.MapGet("/error/{type}", (string type, string? code) => ErrorFor(Enum.Parse<ErrorType>(type), code).ToProblem());

        group.MapGet("/result/ok", () => Result.Success(42).ToHttpResult());
        group.MapGet("/result/unit", () => Result.Success().ToHttpResult());
        group.MapGet("/result/failure", () => Result.Failure<int>(Error.NotFound(ErrorCodes.NotFound, "No se encontró el empleado.")).ToHttpResult());

        group.MapGet("/ok", () => TypedResults.Ok("pong"));

        // Who the host thinks called (ADR-IMP-001): the address, the scheme, the host and the headers of the proxies still on the request.
        group.MapGet("/caller", (HttpContext http) => TypedResults.Ok(new Caller(
            http.Connection.RemoteIpAddress?.ToString(),
            http.Request.Scheme,
            http.Request.Host.Value,
            [.. Jornada.ServiceDefaults.ForwardedRequest.ProxyHeaders.Where(http.Request.Headers.ContainsKey)])));

        // The quota of the online punches (07 §1.7), with the person that the header TestPersonHeader puts in the request (see StartupFilter).
        group.MapGet("/rate-limited", () => TypedResults.Ok("pong")).RequireRateLimiting(RateLimitPolicies.PunchOnline);

        // The requests of exports (07 §1.7), counted by the tenant of that person.
        group.MapGet("/rate-limited-exports", () => TypedResults.Ok("pong")).RequireRateLimiting(RateLimitPolicies.Exports);

        // The reads of boards and reports (07 §1.7), counted by the tenant of that person.
        group.MapGet("/rate-limited-reports", () => TypedResults.Ok("pong")).RequireRateLimiting(RateLimitPolicies.Reports);

        // The reads of a person (07 §1.7), counted by the tenant and the subject of that person.
        group.MapGet("/rate-limited-reads", () => TypedResults.Ok("pong")).RequireRateLimiting(RateLimitPolicies.Read);

        // A bare status with no body, as a rate limiter or an If-Match check would write it: status code pages and the normalizer
        // must give it the shape and the code of the catalogue.
        group.MapGet("/status/{status:int}", (int status) => Results.StatusCode(status));
        group.MapGet("/throw", () =>
        {
            throw new InvalidOperationException($"{SecretInput} could not be processed");
        });

        group.MapPost("/echo", (EchoBody body) => TypedResults.Ok(body));

        // Idempotency-Key (07 §1.4). Each run takes a new number, so a replay shows the number of the run it repeats.
        group.MapPost("/idempotent", (EchoBody body) => Created(body)).RequireIdempotencyKey();
        group.MapPost("/idempotent/other", (EchoBody body) => Created(body)).RequireIdempotencyKey();
        group.MapPost("/idempotent/optional", (EchoBody body) => Created(body)).AcceptIdempotencyKey();
        group.MapMethods("/idempotent/put-too", [HttpMethods.Post, HttpMethods.Put], (EchoBody body) => Created(body)).RequireIdempotencyKey();
        group.MapPost("/idempotent/fail-once", (EchoBody body) => FirstAttempt(body) ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable) : Created(body))
            .RequireIdempotencyKey();
        group.MapPost("/idempotent/throw-once", (EchoBody body) => FirstAttempt(body) ? throw new InvalidOperationException("first attempt") : Created(body))
            .RequireIdempotencyKey();
        group.MapPost("/idempotent/rate-limited-once", (EchoBody body, HttpContext http) =>
        {
            if (!FirstAttempt(body))
            {
                return (IResult)Created(body);
            }

            http.Response.Headers.RetryAfter = "1";
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }).RequireIdempotencyKey();
        group.MapPost("/idempotent/with-etag", (EchoBody body, HttpContext http) =>
        {
            var created = Created(body);
            http.Response.Headers.ETag = $"\"{created.Value!.Run}\"";
            http.Response.Headers.LastModified = "Wed, 01 Jan 2031 00:00:00 GMT";
            return created;
        }).RequireIdempotencyKey();
        group.MapPost("/idempotent/commit-then-fail", (EchoBody body, HttpContext http) =>
        {
            // The command of the request commits (the store marks the key), then the request fails.
            var store = http.RequestServices.GetRequiredService<Jornada.Infrastructure.Idempotency.IIdempotencyStore>();
            ((ICommitSimulator)store).MarkCommitted(Guid.Parse(http.Request.Headers[IdempotencyKeyMiddleware.HeaderName].ToString()));
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }).RequireIdempotencyKey();
        group.MapPost("/idempotent/wait", async (EchoBody body) =>
        {
            var gate = Gates.GetOrAdd(body.Name, static _ => new Gate());
            gate.Entered.TrySetResult();
            await gate.Release.Task;
            return Created(body);
        }).RequireIdempotencyKey();
    }

    /// <summary>The gates of <c>/idempotent/wait</c>, by name: the test sees the request inside the endpoint and lets it finish.</summary>
    internal static ConcurrentDictionary<string, Gate> Gates { get; } = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, int> Attempts = new(StringComparer.Ordinal);

    private static int _runs;

    private static Microsoft.AspNetCore.Http.HttpResults.Created<IdempotentRun> Created(EchoBody body)
    {
        var run = Interlocked.Increment(ref _runs);
        return TypedResults.Created($"{Prefix}/idempotent/{run}", new IdempotentRun(body.Name, run));
    }

    private static bool FirstAttempt(EchoBody body) => Attempts.AddOrUpdate(body.Name, 1, static (_, attempts) => attempts + 1) == 1;

    private static Error ErrorFor(ErrorType type, string? code) => type switch
    {
        ErrorType.Validation => Error.Validation(
            code ?? ErrorCodes.ValidationFailed,
            "Hay campos con datos inválidos.",
            new Dictionary<string, string[]> { ["email"] = ["El correo no tiene un formato válido."] }),
        ErrorType.NotFound => Error.NotFound(code ?? ErrorCodes.NotFound, "No se encontró el empleado."),
        ErrorType.Conflict => Error.Conflict(code ?? "Conflict", "La operación entra en conflicto con el estado actual."),
        ErrorType.BusinessRule => Error.BusinessRule(code ?? "BusinessRuleViolated", "La solicitud no cumple una regla del negocio."),
        ErrorType.MethodNotAllowed => Error.MethodNotAllowed(code ?? "MethodNotAllowed", "Este recurso no acepta ese método."),
        ErrorType.RateLimited => Error.RateLimited(code ?? ErrorCodes.RateLimited, "Ya hay el máximo de solicitudes en curso."),
        ErrorType.Gone => Error.Gone(code ?? "DownloadLinkExpired", "El enlace de descarga ya venció: pide otro."),
        ErrorType.Forbidden => Error.Forbidden(code ?? ErrorCodes.Forbidden, "No tienes permiso para esta acción."),
        ErrorType.Unauthorized => Error.Unauthorized(code ?? ErrorCodes.Unauthenticated, "Inicia sesión para continuar."),
        ErrorType.PreconditionRequired => Error.PreconditionRequired(code ?? ErrorCodes.PreconditionRequired, "Manda la ETag de tu última lectura en If-Match."),
        ErrorType.Failure => Error.Failure(code ?? "InternalError", "No fue posible completar la operación."),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    internal sealed record EchoBody(string Name);

    internal sealed record IdempotentRun(string Name, int Run);

    /// <summary>The answer of <c>/caller</c>.</summary>
    internal sealed record Caller(string? Address, string Scheme, string? Host, IReadOnlyList<string> ProxyHeaders);

    /// <summary>Lets a test endpoint do what the commit of a command does to its Idempotency-Key.</summary>
    internal interface ICommitSimulator
    {
        void MarkCommitted(Guid key);
    }

    internal sealed class Gate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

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
            app.Use(static (context, next) =>
            {
                if (context.Request.Headers[TestPersonHeader].ToString() is { Length: > 0 } person)
                {
                    var (tenant, subject) = (person[..person.IndexOf('|', StringComparison.Ordinal)], person[(person.IndexOf('|', StringComparison.Ordinal) + 1)..]);
                    List<System.Security.Claims.Claim> claims = [new(Jornada.Infrastructure.Identity.JornadaOidc.SubjectClaim, subject)];
                    if (tenant.Length > 0)
                    {
                        claims.Add(new(Jornada.Infrastructure.Identity.JornadaOidc.TenantIdClaim, tenant));
                    }

                    context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(claims, authenticationType: "Test"));
                }

                return next(context);
            });
            next(app);
            var routes = app.Properties.TryGetValue(EndpointRouteBuilderKey, out var builder) ? builder as IEndpointRouteBuilder : null;
            Map(routes ?? throw new InvalidOperationException("The route builder of the application is not available: the internal key changed."));
        };
    }
}
