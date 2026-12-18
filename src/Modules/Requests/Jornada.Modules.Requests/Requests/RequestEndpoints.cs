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

namespace Jornada.Modules.Requests.Requests;

/// <summary>
/// API-Requests, the reads common to every type (07: <c>GET /me/requests · GET /requests · GET /requests/{requestId}</c>; BLK-F2-004 part 4e-2a), with
/// <c>Request.View</c> (07 §2.3: S · T · O · A · O R · O R · R). The cancellation and the revocation are part 4e-2b.
/// </summary>
internal static class RequestEndpoints
{
    private const string Prefix = "/api/v1";

    // RF-INC-012 without x-rf: its criteria are about the inbox and the cancellation, which part 4n credits with their tests (SUPUESTO 73 of the note).
    private static readonly ContractExtensions ReadContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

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
                "La solicitud (UX-038) con su resumen, quién la presentó, el código de su motivo y su línea de tiempo, del evento más antiguo al más " +
                "reciente: qué pasó, de qué estado a cuál, en qué nivel de la ruta, cuándo, quién (o el sistema, que solo la vence), en nombre de quién y, " +
                "si decidió un delegado, por delegación de qué jefe. La ruta congelada, los pasos, el contexto del aprobador, los datos de cada tipo y los " +
                "comentarios llegan con las partes que los escriben. La ve quien alcanza al trabajador con Request.View; fuera de ese alcance, o si no " +
                "existe, 404. Devuelve su ETag, el If-Match de su cancelación.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RequestView), ReadContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .ReturnsEntityTag()
            .Produces<RequestDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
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

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
