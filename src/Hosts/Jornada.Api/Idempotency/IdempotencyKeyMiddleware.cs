using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Jornada.Api.Problems;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Idempotency;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Api.Idempotency;

/// <summary>
/// <c>Idempotency-Key</c> (07 §1.4, 05 §14.3) on the POSTs that declare it (<see cref="IdempotencyKeyMetadata"/>):
/// <list type="bullet">
/// <item>without the header on a POST that requires it → 428 <c>IdempotencyKeyRequired</c>; a header that is not a UUID → 400;</item>
/// <item>a new key → the request runs and its response (below 500) is stored 24 h;</item>
/// <item>the same key with the same canonical body → the stored response, with <c>Idempotent-Replayed: true</c>, and the endpoint does not run again;</item>
/// <item>the same key with another body → 422 <c>IdempotencyKeyReused</c>; the same key still running → 409 with <c>Retry-After</c>;</item>
/// <item>the same key whose command committed but whose response was lost → 409 without <c>Retry-After</c>: read the resource, do not retry.</item>
/// </list>
/// The key belongs to the tenant (row-level security) and to the authenticated subject of the request: the same key from another user of the tenant is a
/// 422, never a replay. A 5xx or an exception forgets the key, so the client can retry, and so does an error response (4xx) of a request whose commands never committed: a rate
/// limit or a refused permission had no effect, and repeating it for 24 h would block a retry that may now succeed. A replay carries the headers of the
/// contract of the original response: <c>Content-Type</c>, <c>Location</c>, <c>ETag</c> (07 §1.6), <c>Last-Modified</c> and <c>Retry-After</c> (07 §1.7). The record belongs to the tenant of the request (row-level security). The store is resolved
/// only for an endpoint that declares the header, so the probes and the GETs never open the database for it.
/// </summary>
internal sealed class IdempotencyKeyMiddleware(RequestDelegate next)
{
    /// <summary>The request header.</summary>
    public const string HeaderName = "Idempotency-Key";

    /// <summary>The header of a repeated response (07 §1.4).</summary>
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    private static readonly string[] RepeatedHeaders = ["Content-Type", "Location", "ETag", "Last-Modified", "Retry-After"];

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var metadata = context.GetEndpoint()?.Metadata.GetMetadata<IdempotencyKeyMetadata>();
        if (metadata is null || !HttpMethods.IsPost(context.Request.Method))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (!context.Request.Headers.TryGetValue(HeaderName, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            if (metadata.Required)
            {
                await ProblemAsync(context, StatusCodes.Status428PreconditionRequired, ProblemCodes.IdempotencyKeyRequired, "Falta la clave de idempotencia",
                    "Esta operación requiere la cabecera Idempotency-Key con un UUID nuevo por operación.").ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
            return;
        }

        if (values.Count != 1 || !Guid.TryParseExact(values[0], "D", out var key))
        {
            await new ProblemResult(Error.Validation(
                ProblemCodes.ValidationFailed,
                "La cabecera Idempotency-Key no es válida.",
                new Dictionary<string, string[]> { [HeaderName] = ["Debe ser un único UUID."] })).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        // The endpoint keeps the key of a streamed body itself (POST /imports, 07 §1.4): the body is never buffered here.
        if (metadata.HandledByEndpoint)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // SUPUESTO: without a tenant the request is not authenticated, and its authorization refuses it; the key belongs to a tenant, so it is not looked up.
        if (context.RequestServices.GetRequiredService<ITenantContext>().TenantId is null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // An authenticated principal that cannot be identified would share its keys with everyone in the same situation: fail closed.
        if (!TryGetSubject(context, out var subject))
        {
            await new ProblemResult(Error.Forbidden(
                    ProblemCodes.Forbidden, "La identidad de la sesión no tiene un sujeto, así que no puede usar una clave de idempotencia."))
                .ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var store = context.RequestServices.GetRequiredService<IIdempotencyStore>();
        context.Request.EnableBuffering();
        var hash = await CanonicalRequestHash.ComputeAsync(context.Request, context.RequestAborted).ConfigureAwait(false);
        var begin = await store.BeginAsync(key, hash, subject, context.RequestAborted).ConfigureAwait(false);
        switch (begin.Outcome)
        {
            case IdempotencyOutcome.Replay:
                await ReplayAsync(context, begin.Response!).ConfigureAwait(false);
                return;
            case IdempotencyOutcome.Mismatch:
                await ProblemAsync(context, StatusCodes.Status422UnprocessableEntity, ProblemCodes.IdempotencyKeyReused, "La clave de idempotencia ya se usó",
                    "La cabecera Idempotency-Key ya se usó con otra solicitud; usa un UUID nuevo para otra operación.").ConfigureAwait(false);
                return;
            case IdempotencyOutcome.InProgress:
                // SUPUESTO: Conflict, a code of the catalog (07 §1.3 has none for this). Retry-After tells it apart from AppliedWithoutResponse.
                context.Response.Headers.RetryAfter = "1";
                await new ProblemResult(Error.Conflict(ProblemCodes.Conflict, "Otra solicitud con la misma clave de idempotencia sigue en curso; reintenta en unos segundos."))
                    .ExecuteAsync(context).ConfigureAwait(false);
                return;
            case IdempotencyOutcome.AppliedWithoutResponse:
                // The effect happened and its response was lost: a retry would wait forever, so no Retry-After and a detail that sends the client to the
                // resource. PREGUNTA ABIERTA: a code of its own in 07 §1.3 (proposed); until then, Conflict.
                await new ProblemResult(Error.Conflict(
                        ProblemCodes.Conflict,
                        "La operación con esta clave de idempotencia ya se aplicó, pero su respuesta no se conservó; consulta el recurso en lugar de repetirla."))
                    .ExecuteAsync(context).ConfigureAwait(false);
                return;
            default:
                await RunAndStoreAsync(context, store, key, begin.StartedAtUtc).ConfigureAwait(false);
                return;
        }
    }

    private async Task RunAndStoreAsync(HttpContext context, IIdempotencyStore store, Guid key, DateTime startedAtUtc)
    {
        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch
        {
            context.Response.Body = original;
            await store.AbandonAsync(key, startedAtUtc, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        context.Response.Body = original;
        if (context.Response.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            await store.AbandonAsync(key, startedAtUtc, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            var headers = RepeatedHeaders
                .Where(name => context.Response.Headers.ContainsKey(name))
                .ToDictionary(name => name, name => context.Response.Headers[name].ToString(), StringComparer.OrdinalIgnoreCase);
            await store.CompleteAsync(key, startedAtUtc, new StoredResponse(context.Response.StatusCode, headers, buffer.ToArray()), CancellationToken.None).ConfigureAwait(false);
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted).ConfigureAwait(false);
    }

    // SUPUESTO: the subject is the "sub" claim of the validated token (OpenIddict, BLK-F0-006), or the name identifier a handler maps it to. The key is
    // bound to it, so another user of the tenant never gets a response generated for someone else, nor bypasses the authorization of the endpoint.
    // - Anonymous: no subject (null).
    // - A UUID subject (a user): that UUID, so UserId is the id of the user (06 §3.12).
    // - Any other subject (the client_id of client credentials, for one): a stable UUID derived from it, so it never collapses into "no subject".
    // - Authenticated without a subject: false, and the request is refused.
    private static bool TryGetSubject(HttpContext context, out Guid? subject)
    {
        subject = null;
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return true;
        }

        var value = context.User.FindFirst("sub")?.Value ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        subject = Guid.TryParse(value, out var id) ? id : DeriveSubject(value);
        return true;
    }

    // The first 16 bytes of SHA-256 over a domain prefix and the subject: stable across instances and restarts, and a collision with a real UUID is negligible.
    private static Guid DeriveSubject(string value)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes("jornada/idempotency-subject/v1\n" + value), hash);
        return new Guid(hash[..16]);
    }

    private static async Task ReplayAsync(HttpContext context, StoredResponse response)
    {
        context.Response.StatusCode = response.Status;
        foreach (var (name, value) in response.Headers)
        {
            context.Response.Headers[name] = value;
        }

        context.Response.Headers[ReplayedHeaderName] = "true";
        await context.Response.Body.WriteAsync(response.Body, context.RequestAborted).ConfigureAwait(false);
    }

    private static Task ProblemAsync(HttpContext context, int status, string code, string title, string detail)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        problem.Extensions[ProblemDetailsNormalizer.CodeKey] = code;
        ProblemDetailsNormalizer.Normalize(context, problem);
        return TypedResults.Problem(problem).ExecuteAsync(context);
    }
}
