using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// API-Exports, the asynchronous exports (07: <c>POST /exports/authority</c>, "HR, ADM, AUD (si se otorga) — reauth", K; RF-AUT-001..006, SEC-054;
/// BLK-F1-029 part 29e). The request queues the export and answers at once; the job of 29g generates it. Its requester and a <c>TenantAdmin</c> follow
/// it (<c>GET /exports</c>, <c>GET /exports/{exportId}</c>: "Solicitante, ADM"), and its requester cancels it while it waits (<c>/cancel</c>, K). A
/// request counts against the quota <c>exports</c> of its tenant (07 §1.7, part 29e-3): the host counts 20 an hour, the handler 3 in progress. Whoever
/// sees an export asks for the download link of each of its files (<c>/files/{fileId}/download-links</c>, part 29i-1).
/// </summary>
internal static class ExportEndpoints
{
    internal const string Prefix = "/api/v1";

    // SEC-029: the matrix decides who requests it; SEC-045 and SEC-054: the request is in the audit log with who, what, why and the justification.
    private static readonly ContractExtensions AuthorityContract =
        new(["RF-AUT-001", "RF-AUT-002", "RF-AUT-005", "RF-AUT-006"], ["SEC-029", "SEC-045", "SEC-054"], ["HR", "ADM", "AUD"]);

    // 07: "Solicitante, ADM". Anybody of the tenant can be the requester of some export (the certificate of the worker, RF-MAR-014; the reports of 04),
    // so the roles are those of any session (07 §2.3) and the handler decides which exports each one sees: the requester their own, the administrator of
    // the tenant all of them, anybody else none. SEC-029: the backend decides, not the UI.
    private static readonly ContractExtensions ReadContract = new(["RF-AUT-005", "RF-REP-012"], ["SEC-029", "SEC-054"], ContractExtensions.SessionRoles);

    private static readonly ContractExtensions CancelContract = new(["RF-AUT-005"], ["SEC-029", "SEC-045"], ContractExtensions.SessionRoles);

    // 07: "Solicitante, ADM (reauth para autoridad)"; RF-AUT-005 and SEC-054: a link of 24 h at most, issued again while the file exists, in the log.
    private static readonly ContractExtensions DownloadLinkContract = new(["RF-AUT-005"], ["SEC-029", "SEC-054"], ContractExtensions.SessionRoles);

    public static IEndpointRouteBuilder MapExportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Exports");

        group.MapPost("/exports/authority", RequestAuthorityAsync).WithName("Exports_RequestAuthority")
            .WithSummary("Pedir el paquete probatorio del registro electrónico para una inspección o un juicio")
            .WithDescription(
                "Pone la exportación en cola y responde 202 con su id; GET /exports/{id} la sigue. employerId, from, to, reasonCode (Inspection, Lawsuit, "
                + "InternalAudit, EmployeeRequest u Other) y reference son obligatorios: sin motivo o referencia, 422 ExportReasonRequired. El periodo termina "
                + "hoy a más tardar, en la zona de referencia. Sin workSiteIds, todos los centros de la razón social; sin employeeIds, todos los trabajadores "
                + "adscritos en el periodo, también los dados de baja. Una razón social, un centro o un trabajador que no existe en el tenant es 404. Tu "
                + "alcance debe cubrir todo lo que pides (403): la razón social, cada centro nombrado o cada trabajador nombrado. Sin template, la plantilla vigente hoy; con ella, esa versión o una anterior. Las coordenadas exactas o las fotos "
                + "solo con sensitiveJustification (422 SensitiveExportJustificationRequired), que queda en la bitácora. Pide una autenticación reciente e "
                + "Idempotency-Key. Cuota exports del tenant: 20 solicitudes por hora y a lo más 3 exportaciones en curso (en cola o generándose); más allá, "
                + "429 RateLimited con Retry-After.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ExportAuthority), AuthorityContract)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .RequireRateLimiting(RateLimitPolicies.Exports)
            .Produces<ExportAccepted>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/exports", ListAsync).WithName("Exports_List")
            .WithSummary("Las exportaciones que pediste, o todas las del tenant si eres TenantAdmin, de la más reciente a la más antigua")
            .WithDescription(
                "Para el centro de descargas (UX-113): tipo, estado, quién la pidió y cuándo, hasta cuándo viven sus archivos (filesAvailable dice si ya "
                + "se pueden descargar), folio de verificación y hash del manifiesto. kind y status filtran; limit va de 1 a 200 (50 por defecto) y "
                + "cursor es el nextCursor de la página anterior con los mismos filtros.")
            .RequireAuthorization(AuthorizationPolicies.TenantMember)
            .WithMetadata(ReadContract)
            .Produces<ExportPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/exports/{exportId:guid}", GetAsync).WithName("Exports_Get")
            .WithSummary("Una exportación con su estado, lo que cubre, su corte y sus archivos con su SHA-256")
            .WithDescription(
                "Solo para quien la pidió y para un TenantAdmin del tenant; para cualquier otro, 404. Los archivos aparecen cuando se completa; cada uno "
                + "se descarga con un enlace de 24 h a lo más (D39).")
            .RequireAuthorization(AuthorizationPolicies.TenantMember)
            .WithMetadata(ReadContract)
            .Produces<ExportView>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/exports/{exportId:guid}/cancel", CancelAsync).WithName("Exports_Cancel")
            .WithSummary("Cancelar una exportación que pediste mientras espera en la cola")
            .WithDescription(
                "Solo quien la pidió (para cualquier otra persona, también un TenantAdmin, es 404) y solo en cola: si ya se está generando o terminó, 409 "
                + "InvalidStateTransition. Queda en la bitácora. Pide Idempotency-Key.")
            .RequireAuthorization(AuthorizationPolicies.TenantMember)
            .WithMetadata(CancelContract)
            .RequireIdempotencyKey()
            .Produces<ExportView>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/exports/{exportId:guid}/files/{fileId}/download-links", IssueDownloadLinkAsync).WithName("Exports_IssueDownloadLink")
            .WithSummary("Emitir (o volver a emitir) el enlace de descarga de un archivo de una exportación")
            .WithDescription(
                "Solo para quien la pidió y para un TenantAdmin del tenant; para cualquier otro, 404. fileId es el de GET /exports/{exportId}. El enlace "
                + "(downloadUrl, relativo al origen) abre el archivo hasta expiresAt: 24 h a lo más y nunca después de que venza el archivo (D39); la "
                + "descarga pide además la sesión de la misma persona. Mientras el archivo exista se puede pedir otro. Si los archivos ya vencieron (7 "
                + "días), 409 ExportFileExpired: hay que pedir la exportación otra vez; si aún no se completa, 409 InvalidStateTransition. Para una "
                + "exportación a la autoridad pide una autenticación de los últimos 10 minutos (401 ReauthenticationRequired con WWW-Authenticate). Cada "
                + "emisión queda en la bitácora. La respuesta no se guarda en caché (Cache-Control: no-store).")
            .RequireAuthorization(AuthorizationPolicies.TenantMember)
            .WithMetadata(DownloadLinkContract)
            .NoStore()
            .Produces<ExportDownloadLink>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        string? kind, string? status, int? limit, string? cursor, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListExportsQuery(Person(user), kind, status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> GetAsync(Guid exportId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetExportQuery(Person(user), exportId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CancelAsync(Guid exportId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new CancelExportCommand(Person(user), exportId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> IssueDownloadLinkAsync(Guid exportId, string fileId, HttpContext http, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var user = http.User;
        var command = new IssueDownloadLinkCommand(Person(user), exportId, fileId, RecentAuthenticationWindow.AuthenticatedAt(user));
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        if (result.Error?.Code == IssueDownloadLinkHandler.ReauthenticationRequired)
        {
            // 07 §1.3 (RFC 9470): the client learns how recent the authentication must be, and the web asks for it again.
            http.Response.Headers.WWWAuthenticate = RecentAuthenticationWindow.Challenge;
        }

        return result.ToHttpResult();
    }

    private static async Task<IResult> RequestAuthorityAsync(
        AuthorityExportDraft draft,
        ClaimsPrincipal user,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        IOptions<ExportQueueLimits> queueLimits,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.ExportAuthority, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new RequestAuthorityExportCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return ExportQueue.Answer(result, http, queueLimits.Value, accepted => TypedResults.Accepted($"{Prefix}/exports/{accepted.ExportId:D}", accepted));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint of a person ran without the subject of the caller.");
}
