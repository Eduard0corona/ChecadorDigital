using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// API-Approvals (07; BLK-F1-019 parts 19h-1 and 19h-3, BLK-F2-004 parts 4d-2 and 4f-2): the unified inbox of the pending steps the person decides, the
/// detail of one step, its decision and its reassignment.
/// </summary>
internal static class ApprovalEndpoints
{
    /// <summary>The request header of a conditional read (07 API-Approvals: "soporta <c>If-None-Match</c>").</summary>
    internal const string IfNoneMatchHeader = "If-None-Match";

    // RF-INC-012 and UX-051 without x-rf until their tests (TST-026, TST-027) cover the decision of part 19h-3.
    private static readonly ContractExtensions InboxContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-INC-012 without x-rf until the decision of the other types of subject (BLK-F1-020); RN-200..204 are covered by ApprovalDecisionTests.
    private static readonly ContractExtensions DecisionContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RN-205 and A-4 are covered by ApprovalReassignTests; 07 gives the operation no RF.
    private static readonly ContractExtensions ReassignContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // 07 traces the detail to UX-052 only; BLK-F2-004 part 4f-2 credits no RF. The SEC are covered by ApprovalDetailTests and TST-050.
    private static readonly ContractExtensions DetailContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapApprovalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var api = endpoints.MapGroup("/api/v1").WithTags("API-Approvals");
        api.MapGet("/approvals/inbox", InboxAsync).WithName("Approvals_Inbox")
            .WithSummary("Bandeja de aprobaciones: lo que te toca decidir")
            .WithDescription(
                "Los pasos pendientes que decides, del que escala primero al último, en páginas con cursor: los de jefe directo de los trabajadores " +
                "que tienes a cargo y, como RH, los de los trabajadores de tu alcance. Nunca los tuyos: nadie aprueba lo suyo (RN-201). Cada uno con " +
                "su trabajador (nombre e iniciales), la tarjeta de lo que se pide (sin texto libre), cuándo escala, qué puedes hacer con él y su " +
                "etag para decidir. Se puede filtrar por tipo (subjectType=PunchCorrection), por los que escalan en las próximas 24 horas " +
                "(dueToday=true) y por escalados (escalated). Con If-None-Match y el ETag de la respuesta anterior, 304 si la página no cambió.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), InboxContract)
            .Produces<ApprovalInboxPage>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        api.MapGet("/approvals/{stepId:guid}", GetAsync).WithName("Approvals_Get")
            .WithSummary("Detalle de un paso de aprobación")
            .WithDescription(
                "Un paso con lo que hace falta para decidirlo (UX-052): los mismos datos que la bandeja (su trabajador con nombre e iniciales, la " +
                "tarjeta de lo que se pide, sin texto libre, el contexto, cuándo escala, qué puedes hacer con él y su etag), su estado y cuándo se " +
                "abrió. Si ya no está pendiente, resolution dice cuándo y quién: quién lo aprobó o lo rechazó (y si fue con cambios) o quién lo " +
                "reasignó; una cancelación de su sujeto o un cambio de jefe no tienen persona. Nunca el comentario de la decisión. Lo ve quien lo " +
                "vería en su bandeja si estuviera pendiente: a quien está asignado y RH de su alcance, también después de resolverse; nunca el " +
                "trabajador del que trata (RN-201). Un paso que no existe o fuera de tu alcance da 404. Devuelve su ETag, el mismo etag de la " +
                "bandeja, para el If-Match de su decisión; con If-None-Match y ese ETag, 304 si el paso no cambió.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), DetailContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .ReturnsEntityTag()
            .Produces<ApprovalStepDetail>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPost("/approvals/{stepId:guid}/approve", ApproveAsync).WithName("Approvals_Approve")
            .WithSummary("Aprobar un paso de la bandeja")
            .WithDescription(
                "Aprueba un paso pendiente, con un comentario opcional de hasta 1,000 caracteres y, según el tipo, con cambios: para una corrección " +
                "pedida por el trabajador, changes = {\"proposed\":{…}} es una contrapropuesta que el trabajador acepta o rechaza (RN-187). Decide quien " +
                "tiene asignado el paso (el jefe directo) o RH de su alcance (A-4); nunca el trabajador del que trata: 403 ConflictOfInterest (RN-201). " +
                "El módulo del sujeto revisa antes que siga esperando la decisión y que los cambios sean válidos (una contrapropuesta que deja la " +
                "secuencia inválida da 422 CorrectionInvalidSequence) y aplica la decisión unos segundos después: la respuesta trae el paso decidido, " +
                "no el estado nuevo del sujeto. El comentario queda aparte, nunca en la bitácora. Un paso que no existe o fuera de tu alcance da 404; " +
                "uno ya decidido o cancelado, 409 RequestAlreadyResolved (la primera decisión gana, RN-203). Con If-Match y el etag de la bandeja, 412 si " +
                "el paso cambió. Pide Idempotency-Key: reenviar la misma llave devuelve la misma decisión.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), DecisionContract)
            .RequireIdempotencyKey()
            .Produces<ApprovalDecisionView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        api.MapPost("/approvals/{stepId:guid}/reject", RejectAsync).WithName("Approvals_Reject")
            .WithSummary("Rechazar un paso de la bandeja")
            .WithDescription(
                "Rechaza un paso pendiente con un comentario obligatorio de hasta 1,000 caracteres (RN-182, RN-184). Decide quien tiene asignado el " +
                "paso (el jefe directo) o RH de su alcance (A-4); nunca el trabajador del que trata: 403 ConflictOfInterest (RN-201). El módulo del " +
                "sujeto revisa antes que siga esperando la decisión y la aplica unos segundos después: la respuesta trae el paso decidido, no el estado " +
                "nuevo del sujeto. El comentario queda aparte, nunca en la bitácora. Un paso que no existe o fuera de tu alcance da 404; uno ya " +
                "decidido o cancelado, 409 RequestAlreadyResolved (la primera decisión gana, RN-203). Con If-Match y el etag de la bandeja, 412 si el " +
                "paso cambió. Pide Idempotency-Key: reenviar la misma llave devuelve la misma decisión.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), DecisionContract)
            .RequireIdempotencyKey()
            .Produces<ApprovalDecisionView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        api.MapPost("/approvals/{stepId:guid}/reassign", ReassignAsync).WithName("Approvals_Reassign")
            .WithSummary("Reasignar un paso de aprobación")
            .WithDescription(
                "Pasa un paso pendiente a otro aprobador, con un motivo de catálogo y sin texto libre (A-4, RN-205): assignee = HrOfScope para RH del " +
                "alcance del trabajador, o assignee = SpecificUser y userId para una persona activa de la empresa que decide aprobaciones de ese " +
                "trabajador (su alcance lo incluye). " +
                "reasonCode es uno de ApproverUnavailable, WrongApprover, ApproverConflict u Other. Lo hace RH de su alcance o un administrador. El " +
                "paso queda reemplazado (Superseded) y uno nuevo del mismo nivel espera al nuevo aprobador con la misma fecha de escalamiento; " +
                "reasignar nunca decide. Nunca pasa al trabajador ni a quien hizo la solicitud, y nadie reasigna lo suyo: 403 ConflictOfInterest " +
                "(RN-201). Un paso que no existe o fuera de tu alcance, o un usuario que no es una persona activa de la empresa, da 404; un paso que " +
                "ya no espera una decisión, el mismo aprobador o una persona que no decide aprobaciones de ese trabajador, 409 " +
                "InvalidStateTransition. Con If-Match y " +
                "el etag de la bandeja, 412 si el paso cambió. La respuesta trae el paso nuevo con su etag. Pide Idempotency-Key: reenviar la misma " +
                "llave devuelve la misma respuesta.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalReassign), ReassignContract)
            .RequireIdempotencyKey()
            .Produces<ApprovalReassignmentView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        return endpoints;
    }

    private static async Task<IResult> ReassignAsync(
        Guid stepId,
        ApprovalReassignRequest request,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalReassign, cancellationToken).ConfigureAwait(false);
        var command = new ReassignApprovalCommand(Person(user), scope, stepId, request.Assignee, request.UserId, request.ReasonCode, ifMatch);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
        {
            http.Response.Headers.ETag = view.ETag;
            return TypedResults.Ok(view);
        });
    }

    private static Task<IResult> ApproveAsync(
        Guid stepId,
        ApprovalApproveRequest request,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        CancellationToken cancellationToken) =>
        DecideAsync(http, scopes, dispatcher, stepId, ApprovalDecision.Approved, request.Comment, request.Changes, ifMatch, cancellationToken);

    private static Task<IResult> RejectAsync(
        Guid stepId,
        ApprovalRejectRequest request,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        CancellationToken cancellationToken) =>
        DecideAsync(http, scopes, dispatcher, stepId, ApprovalDecision.Rejected, request.Comment, changes: null, ifMatch, cancellationToken);

    private static async Task<IResult> DecideAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid stepId,
        ApprovalDecision decision,
        string? comment,
        JsonElement? changes,
        string? ifMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var command = new DecideApprovalCommand(Person(user), scope, stepId, decision, comment, changes, ifMatch, PermissionReach.PassedSecondFactor(user));
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
        {
            http.Response.Headers.ETag = view.ETag;
            return TypedResults.Ok(view);
        });
    }

    private static async Task<IResult> InboxAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? subjectType,
        bool? dueToday,
        bool? escalated,
        int? limit,
        string? cursor,
        [FromHeader(Name = IfNoneMatchHeader)] string? ifNoneMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var query = new ApprovalInboxQuery(Person(user), scope, subjectType, dueToday, escalated, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(page =>
        {
            var tag = PageTag(page);
            http.Response.Headers.ETag = tag;
            return Matches(ifNoneMatch, tag) ? Results.StatusCode(StatusCodes.Status304NotModified) : TypedResults.Ok(page);
        });
    }

    // The ETag of a step is its version, the etag of the inbox (SUPUESTO 116 of the note): a 304 keeps the names the client already has, as the inbox.
    private static async Task<IResult> GetAsync(
        Guid stepId,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        [FromHeader(Name = IfNoneMatchHeader)] string? ifNoneMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetApprovalStepQuery(Person(user), scope, stepId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(detail =>
        {
            http.Response.Headers.ETag = detail.ETag;
            return Matches(ifNoneMatch, detail.ETag) ? Results.StatusCode(StatusCodes.Status304NotModified) : TypedResults.Ok(detail);
        });
    }

    /// <summary>
    /// The weak <c>ETag</c> of a page: the first 12 bytes of the SHA-256 of its steps, their versions and its cursor, in base64url. A step that is decided,
    /// opened or changed changes it; the names of the workers do not (they are not in the tag).
    /// </summary>
    internal static string PageTag(ApprovalInboxPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var content = string.Join('\n', page.Items.Select(static item => item.StepId.ToString("N") + item.ETag)) + "\n" + page.NextCursor;
        return "W/\"" + Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(content)).AsSpan(0, 12)) + "\"";
    }

    /// <summary>
    /// Whether an <c>If-None-Match</c> names <paramref name="tag"/>, weak (a page of the inbox) or strong (a step): RFC 9110 §13.1.2 uses the weak
    /// comparison, over a list of tags or <c>*</c>.
    /// </summary>
    internal static bool Matches(string? ifNoneMatch, string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (string.IsNullOrWhiteSpace(ifNoneMatch))
        {
            return false;
        }

        var opaque = Opaque(tag);
        return ifNoneMatch.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(candidate => candidate == "*" || string.Equals(Opaque(candidate), opaque, StringComparison.Ordinal));
    }

    private static string Opaque(string tag) => tag.StartsWith("W/", StringComparison.Ordinal) ? tag[2..] : tag;

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
