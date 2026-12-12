using System.Security.Cryptography;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using NodaTime;

namespace Jornada.Modules.Platform.PublicVerification;

/// <summary>
/// The public verification of <c>verify.</c> (07 API-PublicVerify, RF-AUT-004, SEC-009; BLK-F1-031 part 31e): <c>GET /verify/{code}</c>, by the code or
/// the folio a document prints, as JSON or as a page by <c>Accept</c>, and <c>POST /verify/manifests</c>, with the <c>manifest.json</c> and the
/// <c>manifest.jws</c> of an evidence package. Anonymous and outside <c>/api/v1</c>, as <c>/.well-known/jwks.json</c>. They read only the public registry
/// (<see cref="IPublicVerificationRecords"/>, <c>plat.PublicVerificationRecord</c>, which has no tenant: 06 §4.2), with the login of the API, which only
/// has <c>SELECT</c> on it, and the published keys (<see cref="IManifestKeySet"/>); no session, no tenant, and no other table, so the
/// <c>SESSION_CONTEXT</c> of the connection never matters here.
/// </summary>
/// <remarks>
/// <para>
/// No oracle (SEC-027): a code that does not exist, a revoked or expired record, a folio without exactly one record, a manifest that is not registered or
/// whose signature does not verify, and a text that is not a code, a folio or a pair of files all answer 200 <c>NoMatch</c> with the same members. A text
/// out of form answers without a read; any other key is one read by an index, found or not, and a manifest is always checked against both the registry
/// and the keys. The answer never carries the tenant, the folio, the code or an id (PRV-002). Nothing here logs or keeps what it receives (SEC-047): the
/// path of a request reaches the telemetry only as its template (TelemetryTagFilterProcessor), the access log of the framework is capped
/// (FrameworkLoggingPolicy), and a manifest only lives in the memory of its request.
/// </para>
/// <para>
/// Every answer is <c>no-store</c>: a verification may change (a revocation) and a cache in between would answer around the quota; the GET also says
/// <c>Vary: Accept</c>. Nothing here sets a cookie or opens a session. The POST is a read with a body: anonymous, without a cookie it needs no
/// <c>X-CSRF</c>, and with the cookie of the BFF it needs one as every unsafe method (CsrfProtection). The host allows no other origin (no CORS), so a page
/// of another site can only send it as a simple request, whose body is not JSON (415), and can never read the answer.
/// </para>
/// <para>
/// SUPUESTO: every host of the API answers them, not only <c>verify.</c>, as the JWKS: a filter by host would depend on the domains of 05 A-01, which are
/// placeholders (question 16 of the note of BLK-F1-031).
/// </para>
/// </remarks>
internal static class PublicVerificationEndpoints
{
    /// <summary>The path of the lookup by code or folio (07: <c>/verify/{code}</c>; RF-AUT-004: "se captura el folio o código").</summary>
    public const string LookupPath = "/verify/{code}";

    /// <summary>The path of the check of a manifest and its signature.</summary>
    public const string ManifestsPath = "/verify/manifests";

    private static readonly ContractExtensions LookupContract = new(["RF-AUT-004"], ["SEC-009", "SEC-027", "SEC-055"], ContractExtensions.Anonymous);

    private static readonly ContractExtensions ManifestsContract = new(["RF-AUT-004"], ["SEC-009", "SEC-027", "SEC-054", "SEC-055"], ContractExtensions.Anonymous);

    /// <summary>Maps the two operations, anonymous, with the quota <c>auth-sensitive</c> of the address that calls.</summary>
    public static IEndpointRouteBuilder MapPublicVerificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(string.Empty).WithTags("API-PublicVerify");

        group.MapGet(LookupPath, LookupAsync).WithName("PublicVerify_Get")
            .WithSummary("Verifica un documento por su código de verificación o su folio, sin sesión (JSON o página por Accept)")
            .WithDescription(
                "Verificación pública (RF-AUT-004). code es el código de verificación que imprime el documento (V7Q2-K9M4-XP3D) o su folio (un UUID). "
                + "El código se normaliza antes de buscarlo: mayúsculas o minúsculas, sin espacios ni guiones, y I o L como 1 y O como 0 (Crockford). "
                + "result es Authentic cuando el registro existe y está vigente (ni revocado ni vencido), con kind (el tipo de documento), generatedOn "
                + "(la fecha de generación, aaaa-mm-dd, en la zona America/Mexico_City), employerName (la razón social, o \"Patrón registrado\" si el "
                + "patrón es persona física) y recordCount (los registros). Si no, result es NoMatch, también con 200 y con esos campos en null: la "
                + "respuesta no distingue un código que no existe, revocado, vencido o mal escrito. Nunca lleva el tenant, el folio, el código ni ningún "
                + "id, ni datos personales. Por Accept: JSON cuando la solicitud lo acepta y no prefiere HTML (sin Accept, */* o application/json); si "
                + "no, una página HTML mínima en es-MX con el mismo resultado (\"Auténtico — generado el 03-feb-2027 por …\" o \"No coincide\"); nunca "
                + "406. Cache-Control: no-store y Vary: Accept. Cuota auth-sensitive por dirección: 10 solicitudes cada 15 minutos, compartida con "
                + "POST /verify/manifests; más allá, 429 RateLimited con Retry-After.")
            .WithMetadata(LookupContract)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthSensitive)
            .NoStore()
            .Produces<PublicVerificationView>(StatusCodes.Status200OK, "application/json")
            .AnswersHtmlPage();

        group.MapPost(ManifestsPath, CheckManifestAsync).WithName("PublicVerify_CheckManifest")
            .WithSummary("Verifica el manifest.json y el manifest.jws de un paquete probatorio, sin sesión")
            .WithDescription(
                "Verificación pública de un paquete probatorio (RF-AUT-004) por sus dos archivos de firma: manifestJson son los bytes exactos de "
                + "manifest.json y manifestJws los de manifest.jws, cada uno en base64 (RFC 4648 §4, con relleno). Nunca el paquete: sus demás archivos "
                + "se comparan con el manifiesto en el verificador (jornada-verify). El servidor calcula el SHA-256 de manifest.json, lo busca en el "
                + "registro público y verifica la firma con las llaves públicas que publica la plataforma (el JWKS de SEC-054, jornada-signature/v1). La respuesta es la "
                + "de GET /verify/{code}: Authentic con kind, generatedOn, employerName y recordCount cuando el manifiesto está registrado y vigente y su "
                + "firma es válida; si no, NoMatch con esos campos en null, sin decir qué falló. Un archivo que falta o no es base64, o un manifest.jws "
                + "de más de 1 KB, también es NoMatch, sin consultar nada. El cuerpo es de a lo más 256 KB (413 PayloadTooLarge); un cuerpo que no es "
                + "JSON, 400 o 415. Cache-Control: no-store. Cuota auth-sensitive por dirección, compartida con GET /verify/{code}; más allá, 429 "
                + "RateLimited con Retry-After.")
            .WithMetadata(ManifestsContract, new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(PublicManifestUpload.MaxBodyBytes))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.AuthSensitive)
            .NoStore()
            .Accepts<PublicManifestUpload>("application/json")
            .Produces<PublicVerificationView>(StatusCodes.Status200OK, "application/json")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

        return endpoints;
    }

    internal static async Task<Results<Ok<PublicVerificationView>, ContentHttpResult>> LookupAsync(
        string code, HttpContext context, IPublicVerificationRecords records, IClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(clock);
        var entry = PublicVerificationKey.Parse(code) switch
        {
            { Folio: { } folio } => await records.FindByFolioAsync(folio, cancellationToken).ConfigureAwait(false),
            { Code: { } printed } => await records.FindByCodeAsync(printed, cancellationToken).ConfigureAwait(false),
            _ => null,
        };

        // The same path answers the JSON and the page: a cache keyed by the path alone must not mix the two.
        context.Response.Headers.Vary = HeaderNames.Accept;
        var now = clock.GetCurrentInstant();
        return PublicVerificationRepresentation.PrefersJson(context.Request.Headers.Accept)
            ? TypedResults.Ok(PublicVerificationView.Of(entry, now))
            : TypedResults.Content(PublicVerificationPage.Of(entry, now), PublicVerificationPage.ContentType);
    }

    internal static async Task<Ok<PublicVerificationView>> CheckManifestAsync(
        HttpRequest request, IOptions<JsonOptions> json, IPublicVerificationRecords records, IManifestKeySet keys, IClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);

        // Read here, bounded, rather than bound by the framework: the limit of 07 §1.1 holds whether the server applies RequestSizeLimit or not.
        var upload = await PublicManifestUpload.ReadAsync(request, json.Value.SerializerOptions, cancellationToken).ConfigureAwait(false);
        if (upload.Files() is not { } files)
        {
            return TypedResults.Ok(PublicVerificationView.Nothing);
        }

        var (manifest, signature) = files;

        // Both checks always run, so the time of the answer does not tell which one failed.
        var entry = await records.FindByManifestAsync(SHA256.HashData(manifest), cancellationToken).ConfigureAwait(false);
        var signed = await keys.SignsAsync(signature, manifest, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(PublicVerificationView.Of(signed ? entry : null, clock.GetCurrentInstant()));
    }
}
