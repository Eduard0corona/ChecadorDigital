using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using NodaTime;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The root of the platform of a UTC day, the public witness of the daily anchors (07 API-PublicVerify: <c>GET /anchors/platform/{date}</c>, "Raíz de
/// plataforma diaria (testigo público, solo hashes)", anonymous; 05 §5.6; ADR-IMP-013; BLK-F1-031 part 31g-2). Anonymous and outside <c>/api/v1</c>, as
/// <c>/verify</c> and <c>/.well-known/jwks.json</c>: it reads only the <c>platform.json</c> of the day from the WORM container
/// (<see cref="IPlatformAnchorReader"/>), with no session, no tenant and no database, so no data of a tenant is reachable from here.
/// </summary>
/// <remarks>
/// <para>
/// The answer is the exact bytes of the blob, <c>application/json</c>: the canonical form that <c>platformSha256</c> hashes, so a verifier hashes what it
/// receives. A day that is written never changes (WORM, written once), so anyone may keep it for a year (<c>immutable</c>, RFC 8246). A request with
/// cookies gets <c>no-store</c> instead, as the JWKS: the endpoint runs after authentication, and the session of the BFF may renew its cookie on any
/// answer, which a shared cache must never keep. A day without a document (not over yet, not written yet, or before the first one) is 404
/// <c>NotFound</c> and a date out of form is 400 <c>ValidationFailed</c>, both <c>no-store</c>: the document of yesterday appears at about 00:40 UTC, and
/// a cache must not hide it. A day that is not over yet (today or later, by the clock of the server) answers 404 without a read. Nothing sets a cookie.
/// </para>
/// <para>
/// SUPUESTO: no quota of its own (question 18 of the note of BLK-F1-031): the cache and the WAF protect it, as the JWKS. SUPUESTO: every host of the API
/// answers it, not only <c>verify.</c>, as <c>/verify</c> and the JWKS (question 16): a filter by host would depend on the domains of 05 A-01, which are
/// placeholders. Without the WORM container (<c>Anchors:ContainerUri</c> unset: Development, the tests) every day is 404.
/// </para>
/// </remarks>
internal static class PlatformAnchorEndpoints
{
    /// <summary>The path (07 API-PublicVerify).</summary>
    public const string Path = "/anchors/platform/{date}";

    /// <summary>The media type of the document.</summary>
    public const string ContentType = "application/json";

    /// <summary>A written day never changes: anyone may keep it for a year.</summary>
    public const string CacheControl = "public, max-age=31536000, immutable";

    /// <summary>The answer to a request with cookies, and to a day without a document or a date out of form.</summary>
    public const string CacheControlNoStore = "no-store";

    private static readonly ContractExtensions Contract = new([], ["SEC-007", "SEC-009"], ContractExtensions.Anonymous);

    /// <summary>Maps the operation, anonymous, outside the group of the API.</summary>
    public static IEndpointRouteBuilder MapPlatformAnchorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(string.Empty).WithTags("API-PublicVerify");

        group.MapGet(Path, GetAsync).WithName("PublicVerify_GetPlatformAnchor")
            .WithSummary("La raíz de plataforma de un día UTC: el testigo público de los anclajes diarios, sin sesión")
            .WithDescription(
                "Raíz de plataforma diaria (05 §5.6, jornada-platform-anchor/v1): los bytes exactos del documento platform.json del día UTC date "
                + "(aaaa-mm-dd), en su forma canónica (JCS), cuyo SHA-256 es el platformSha256 que lleva el documento del día siguiente en "
                + "prevPlatformSha256. root es la raíz Merkle (RFC 6962) de una hoja por tenant con anclaje ese día, {\"anchorSha256\",\"tenant\"}, con el "
                + "tenant como hash de su id; el documento no nombra ningún tenant ni dice cuántos hay, y no lleva datos personales. Un día escrito no cambia "
                + "(WORM): Cache-Control public, max-age=31536000, immutable; con cookies en la solicitud, no-store. El documento de un día se escribe "
                + "alrededor de las 00:40 UTC del día siguiente: un día que no tiene documento (todavía no termina, aún no se escribe o es anterior al "
                + "primero) es 404 NotFound, y una fecha fuera de forma, 400 ValidationFailed, los dos con no-store. Sin cuota propia.")
            .WithMetadata(Contract)
            .AllowAnonymous()
            .Produces<PlatformRootDocument>(StatusCodes.Status200OK, ContentType)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    internal static async Task<IResult> GetAsync(
        string date, HttpContext context, IClock clock, [FromServices] IPlatformAnchorReader? reader, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(clock);
        if (ListAnchorsHandler.Day(date) is not { } day)
        {
            context.Response.Headers.CacheControl = CacheControlNoStore;
            return Error.InvalidField("date", ErrorCodes.ValidationFailed, "La fecha debe tener la forma aaaa-mm-dd, entre los años 1900 y 9998.").ToProblem();
        }

        // The document of a day is written after the day ends: today and later are never there, and need no read.
        var today = DateOnly.FromDateTime(clock.GetCurrentInstant().ToDateTimeUtc());
        var document = day < today && reader is not null ? await reader.ReadDocumentAsync(day, cancellationToken).ConfigureAwait(false) : null;
        if (document is null)
        {
            context.Response.Headers.CacheControl = CacheControlNoStore;
            return Error.NotFound(ErrorCodes.NotFound, "No hay raíz de plataforma de ese día.").ToProblem();
        }

        context.Response.Headers.CacheControl = context.Request.Headers.Cookie.Count == 0 ? CacheControl : CacheControlNoStore;
        return TypedResults.Bytes(document.Content.ToArray(), ContentType);
    }
}

/// <summary>
/// The shape of <c>platform.json</c> for the contract (ADR-IMP-013, point 6); the answer is the bytes of the blob, never this record serialized.
/// </summary>
/// <param name="V">The version of the specification (1).</param>
/// <param name="Date">The UTC day of the anchors it holds (aaaa-mm-dd).</param>
/// <param name="Basis">Always <c>UTC</c>.</param>
/// <param name="PrevPlatformSha256">The SHA-256 of the document of the day before, or the genesis of the platform, in lower-case hex.</param>
/// <param name="Root">The RFC 6962 root of the leaves of the day, in lower-case hex.</param>
/// <param name="GeneratedAt">When it was generated (RFC 3339 in UTC with milliseconds).</param>
/// <param name="Generator">What generated it (<c>Jornada.Worker/1.0.0</c>).</param>
internal sealed record PlatformRootDocument(int V, string Date, string Basis, string PrevPlatformSha256, string Root, string GeneratedAt, string Generator);
