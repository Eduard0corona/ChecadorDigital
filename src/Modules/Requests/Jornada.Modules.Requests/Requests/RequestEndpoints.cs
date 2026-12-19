using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Requests.Domain.Requests;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Requests.Requests;

/// <summary>
/// API-Requests, the operations common to every type: the reads (07: <c>GET /me/requests · GET /requests · GET /requests/{requestId}</c>; BLK-F2-004 part
/// 4e-2a), with <c>Request.View</c> (07 §2.3: S · T · O · A · O R · O R · R), and the cancellation and the revocation (<c>POST
/// /requests/{requestId}/cancel</c> with <c>Request.Cancel</c>, "EMP, HR"; <c>/revoke</c> with <c>Request.Revoke</c>, "HR"; part 4e-2b).
/// </summary>
internal static class RequestEndpoints
{
    private const string Prefix = "/api/v1";

    // RF-INC-012 without x-rf: its criteria are about the inbox and the cancellation, which part 4n credits with their tests (SUPUESTO 73 of the note).
    private static readonly ContractExtensions ReadContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-INC-012 without x-rf as well: its CA2 also asks for the notice to the approver, which waits for part 4n (SUPUESTO 84 of the note).
    private static readonly ContractExtensions WithdrawalContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapRequestEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var api = endpoints.MapGroup(Prefix).WithTags("API-Requests");
        api.MapGet("/me/requests", ListMineAsync).WithName("Requests_ListMine")
            .WithSummary("Tus solicitudes, de la fecha de efecto más reciente a la más antigua")
            .WithDescription(
                "Las solicitudes del expediente de la persona (UX-030, \"Mis solicitudes\"), de la fecha de efecto más reciente a la más antigua, en " +
                "páginas con cursor, de uno o varios tipos (type=Vacation&type=Leave) y en uno o varios estados (status=Pending). Cada una con su tipo, su " +
                "trabajador, su origen, su estado, sus días de efecto, sus fechas y su etag; el motivo y la línea de tiempo vienen en el detalle. Sin " +
                "expediente vinculado, la lista está vacía; un cursor de otra lista o con otros filtros, 400.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RequestView), ReadContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<RequestPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        api.MapGet("/requests", ListAsync).WithName("Requests_List")
            .WithSummary("Solicitudes de los trabajadores a tu alcance, de la fecha de efecto más reciente a la más antigua")
            .WithDescription(
                "Las solicitudes que alcanzas con Request.View (el trabajador las suyas, el jefe su equipo, RH, nómina y auditoría su alcance, el " +
                "administrador todo el tenant), de la fecha de efecto más reciente a la más antigua, en páginas con cursor: de un trabajador " +
                "(employeeId), de uno o varios tipos (type), en uno o varios estados (status) y cuyos días de efecto tocan el rango de from a to " +
                "(AAAA-MM-DD, incluidos). Cada una con el mismo resumen que la lista propia. Un trabajador fuera de tu alcance, o que no existe, da " +
                "404; un cursor de otra lista o con otros filtros, 400.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RequestView), ReadContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<RequestPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/requests/{requestId:guid}", GetAsync).WithName("Requests_Get")
            .WithSummary("Detalle de una solicitud con su línea de tiempo")
            .WithDescription(
                "La solicitud (UX-038) con su resumen, quién la presentó y su línea de tiempo, del evento más antiguo al más reciente: qué pasó, de " +
                "qué estado a cuál, en qué nivel de la ruta, cuándo, quién (o el sistema, que solo la vence), en nombre de quién y, si decidió un " +
                "delegado, por delegación de qué jefe, y de una revocación, el código de su motivo (reasonCode). El motivo de la solicitud, la ruta " +
                "congelada, los pasos, el contexto del aprobador, los datos de cada tipo y los comentarios llegan con las partes que los escriben. La ve " +
                "quien alcanza al trabajador con Request.View; fuera de ese alcance, o si no existe, 404. Devuelve su ETag, el If-Match de su " +
                "cancelación o su revocación.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RequestView), ReadContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .ReturnsEntityTag()
            .Produces<RequestDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapPost("/requests/{requestId:guid}/cancel", CancelAsync).WithName("Requests_Cancel")
            .WithSummary("Cancelar una solicitud")
            .WithDescription(
                "El trabajador cancela su solicitud pendiente, o su permiso aprobado antes de que empiece (el día del permiso ya no). RH de su alcance " +
                "cancela una solicitud pendiente de cualquier trabajador del alcance, también la suya. Queda Cancelled, con su evento en la línea de " +
                "tiempo; el registro original no cambia. Una vacación o una licencia aprobadas se cancelan con su tipo, todavía no aquí (409 " +
                "InvalidStateTransition), igual que un permiso que ya empezó o una contrapropuesta; una ya resuelta (rechazada, cancelada o vencida), " +
                "409 RequestAlreadyResolved; RH ante una aprobada, 403. Una que no existe o fuera de tu alcance, 404. Pide If-Match con el etag del " +
                "detalle (412 si cambió) e Idempotency-Key: reenviar la misma llave devuelve la misma respuesta.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RequestCancel), WithdrawalContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<RequestWithdrawalView>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        api.MapPost("/requests/{requestId:guid}/revoke", RevokeAsync).WithName("Requests_Revoke")
            .WithSummary("Revocar un permiso aprobado")
            .WithDescription(
                "RH de su alcance revoca un permiso aprobado (llegada tarde, salida anticipada o por horas; RN-182) antes de su día: queda " +
                "Cancelled, con un evento Revoked que guarda solo el código del motivo (reasonCode: OperationalNeed, WorkerRequest, ApprovedInError u " +
                "Other; otro, 400). Nadie revoca su propia solicitud: 403 ConflictOfInterest (RN-201). Un permiso que ya empezó (RN-182 pide recálculo, " +
                "que llega con las incidencias), una solicitud pendiente, de otro tipo o en otro " +
                "estado, 409 InvalidStateTransition; una ya cancelada, rechazada o vencida, 409 RequestAlreadyResolved. Una que no existe o fuera de tu " +
                "alcance, 404. Pide If-Match con el etag del detalle (412 si cambió) e Idempotency-Key: reenviar la misma llave devuelve la misma " +
                "respuesta.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RequestRevoke), WithdrawalContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<RequestWithdrawalView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        return endpoints;
    }

    private static async Task<IResult> ListMineAsync(
        ClaimsPrincipal user, IDispatcher dispatcher, string[]? type, string[]? status, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new ListMyRequestsQuery(Person(user), type ?? [], status ?? [], limit, cursor), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid? employeeId,
        string[]? type,
        string[]? status,
        string? from,
        string? to,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.RequestView, cancellationToken).ConfigureAwait(false);
        var query = new ListRequestsQuery(scope, employeeId, type ?? [], status ?? [], from, to, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> GetAsync(
        Guid requestId, HttpContext http, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(http.User, Permissions.RequestView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetRequestQuery(scope, requestId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(detail =>
        {
            http.Response.Headers.ETag = detail.ETag;
            return TypedResults.Ok(detail);
        });
    }

    private static Task<IResult> CancelAsync(
        Guid requestId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        WithdrawAsync(http, scopes, dispatcher, requestId, RequestAct.Cancel, Permissions.RequestCancel, reasonCode: null, ifMatch, cancellationToken);

    private static Task<IResult> RevokeAsync(
        Guid requestId,
        RequestRevokeBody body,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        WithdrawAsync(http, scopes, dispatcher, requestId, RequestAct.Revoke, Permissions.RequestRevoke, body.ReasonCode, ifMatch, cancellationToken);

    private static async Task<IResult> WithdrawAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid requestId,
        RequestAct act,
        PermissionCode permission,
        string? reasonCode,
        string? ifMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, permission, cancellationToken).ConfigureAwait(false);
        var command = new WithdrawRequestCommand(Person(user), scope, requestId, act, reasonCode, ifMatch);
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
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
