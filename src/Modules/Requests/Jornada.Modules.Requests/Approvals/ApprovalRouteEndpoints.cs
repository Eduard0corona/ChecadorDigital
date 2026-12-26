using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// API-Admin-Policies, the routes of approval (07: <c>GET/POST · PUT /{id}</c> <c>/approval-routes</c>, "ADM", K / E; RF-ADM-009, RN-200, RN-203; BLK-F2-004
/// part 4h-2a). Read and written with <c>Policy.Configure</c>, the administrator only (<c>SUPUESTO</c> 151: 07 gives the row to ADM, and HR sees whom a
/// request would reach through <c>approval-preview</c>, also here, part 4h-2b-1). A route holds nothing of a holder, so no scope of workers applies to
/// <c>/approval-routes</c>; the preview names a worker, so it applies to it.
/// </summary>
internal static class ApprovalRouteEndpoints
{
    private const string Prefix = "/api/v1";

    // RF-ADM-009 without x-rf: the seed does not credit it (06), its view "¿a quién llegaría?" is part 4h-2b and the gap of configuration of PA-F2-004-50
    // stays registered.
    private static readonly ContractExtensions RouteContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapApprovalRouteEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var api = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");
        api.MapGet("/approval-routes", ListAsync).WithName("ApprovalRoutes_List")
            .WithSummary("Rutas de aprobación por tipo de solicitud y alcance, con sus versiones")
            .WithDescription(
                "Todas las versiones de las rutas de la organización, por tipo, alcance (Employer, PolicyGroup, Tenant), primer día e id, con su vigencia " +
                "[validFrom, validTo); con date, solo las vigentes ese día. Cada una con sus niveles y su escalamiento en la forma de 06 ENT-ApprovalRoute, " +
                "appliesAfterCutover y su nota si activa un nivel opcional, y su etag para la versión siguiente. Un scopeId que no es una razón social o un " +
                "grupo de políticas de la organización: 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), RouteContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<ApprovalRoutePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPost("/approval-routes", CreateAsync).WithName("ApprovalRoutes_Create")
            .WithSummary("Crear la ruta de un tipo de solicitud en un alcance que no tiene ninguna (versión 1)")
            .WithDescription(
                "subjectKind, scopeType (Tenant, Employer o PolicyGroup) y su scopeId, validFrom (mañana o después en la zona de la organización), levels y " +
                "escalation con la forma de 06 ENT-ApprovalRoute. Se validan en el servidor: los niveles obligatorios de su tipo, en orden y sin umbral; " +
                "como mucho el nivel opcional de su tipo y solo con un umbral entero de su catálogo; el nivel 1 de PunchCorrection es la referencia a " +
                "Correction.employee_request_approver; Escalation con plazo positivo de minutos enteros y de 1 a 2 destinos (RN-203), NoticeOnly solo en " +
                "MedicalLeave; leadBeforeStart solo en los tres permisos (400 ValidationFailed). Una razón social, un grupo o el usuario de un nivel " +
                "SpecificUser que no son de la organización dan 404; un tipo que ya tiene ruta en ese alcance, 409 ApprovalRouteExists (usa PUT). La " +
                "versión 1 de alcance Tenant de un tipo la siembra el aprovisionamiento desde la fecha de alta de la organización: antes de sembrarla, " +
                "una versión 1 de alcance Tenant que empezaría después de esa fecha da 409 ApprovalRoutesNotProvisioned (dejaría días sin ruta que la " +
                "siembra no repara); vuelve a intentarlo cuando las rutas estén listas, con PUT sobre la sembrada. Un nivel " +
                "opcional se acepta con appliesAfterCutover: true: se aplica a los flujos que se abran después del corte. Pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), RouteContract)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<ApprovalRouteView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        api.MapPut("/approval-routes/{routeId:guid}", CreateVersionAsync).WithName("ApprovalRoutes_CreateVersion")
            .WithSummary("Crear la versión siguiente de una ruta desde un día (versiona; nunca reescribe una versión)")
            .WithDescription(
                "routeId es la última versión de la ruta; la nueva conserva su tipo y alcance, empieza en validFrom (mañana o después en la zona de la " +
                "organización, y después del primer día de la que reemplaza: 409 EffectiveDateConflict) y cierra la anterior ese día. Se valida como el alta. " +
                "Pide If-Match con el etag de la última versión (428 sin él, 412 si cambió); una versión que ya tiene una posterior da 409 " +
                "InvalidStateTransition. Repetir exactamente la última versión no cambia nada y la devuelve.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), RouteContract)
            .RequireIfMatch()
            .Produces<ApprovalRouteView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        // "¿A quién llegaría?" (07 API-Approvals, "HR, ADM"; part 4h-2b-1): Approval.Reassign, the permission of the row held by exactly HR (O) and the
        // administrator (A), with the scope of workers (SUPUESTO 160 of the note; resolution of PA-F2-004-55: a read permission of its own only when an
        // actor needs the preview alone).
        endpoints.MapGroup(Prefix).WithTags("API-Approvals")
            .MapGet("/employees/{employeeId:guid}/approval-preview", PreviewAsync).WithName("ApprovalPreview_Get")
            .WithSummary("¿A quién llegaría? La ruta de aprobación que aplica hoy a un trabajador y quién resolvería cada nivel")
            .WithDescription(
                "Una vista potencial, no una predicción exacta (potential siempre es true). Recibe solo el trabajador y subjectKind (obligatorio), " +
                "nunca los datos de una solicitud. Da la versión de la ruta vigente hoy en la zona de la organización (date y timeZone) que alcanza al " +
                "trabajador (PolicyGroup, luego Employer, luego Tenant), cada nivel como está configurado y quién lo resolvería si el trabajador creara " +
                "la solicitud ahora: su jefe directo o el siguiente en la cadena que pueda resolver, RH del alcance o el usuario específico, con su " +
                "nombre; y el escalamiento. Un nivel condicional trae su umbral en configured.when (el dato, days o minutes; el comparador gt, " +
                "estrictamente mayor; y el valor) y assumedToApply true: se resuelve como si el umbral se cumpliera, porque sin solicitud no se " +
                "conocen sus días ni sus minutos (nunca se toman como cero); un nivel sin condición trae assumedToApply false. assumptions lista, " +
                "con un code estable y un text en español, lo que la vista supone: ConditionalLevelsAssumedToApply, " +
                "ConditionalLevelMayChangeLaterApprover (si un nivel condicional anterior no aplica, uno posterior puede llegar a otra persona, " +
                "porque cada nivel lo resuelve alguien distinto), DelegationsNotApplied (RN-202), DistinctApproversProvisional (personas distintas " +
                "por nivel, un valor provisional) y CutoverNotAsserted (appliesAfterCutover no afirma que el nivel opcional ya esté activo); y, " +
                "primero, RoutesNotProvisioned cuando las rutas de la organización todavía no están listas hoy (a algún tipo le falta su ruta de " +
                "alcance Tenant vigente: aprovisionamiento pendiente), con o sin ruta. Nunca siembra ni escribe nada. Sin ruta vigente, route es " +
                "null y levels está vacío, y assumptions solo trae RoutesNotProvisioned si aplica: no es un error de configuración. Un trabajador fuera de tu alcance " +
                "o que no es de la organización: 404, también si la zona de la organización no es válida. Una zona de la organización ausente o no " +
                "válida: 500 InternalError, sin efectos.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalReassign), RouteContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<ApprovalPreviewView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> PreviewAsync(
        Guid employeeId, string? subjectKind, HttpContext http, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(http.User, Permissions.ApprovalReassign, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new GetApprovalPreviewQuery(scope, employeeId, subjectKind), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ListAsync(
        string? subjectKind, string? scopeType, Guid? scopeId, string? date, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListApprovalRoutesQuery(subjectKind, scopeType, scopeId, date, limit, cursor), cancellationToken).ConfigureAwait(false))
        .ToHttpResult();

    private static async Task<IResult> CreateAsync(ApprovalRouteDraft draft, HttpContext http, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateApprovalRouteCommand(Person(http.User), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
        {
            http.Response.Headers.ETag = view.ETag;
            return TypedResults.Created($"{Prefix}/approval-routes/{view.Id}", view);
        });
    }

    private static async Task<IResult> CreateVersionAsync(
        Guid routeId,
        ApprovalRouteVersionDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        HttpContext http,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateApprovalRouteVersionCommand(Person(http.User), routeId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
        {
            http.Response.Headers.ETag = view.ETag;
            return TypedResults.Ok(view);
        });
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
