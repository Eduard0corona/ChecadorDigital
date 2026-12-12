using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// API-Integrity, the daily anchors of the tenant (07: <c>GET /integrity/anchors</c>, BLK-F1-015 part 15f-1). Reading them is <c>Integrity.View</c>
/// (07 §2.3: HR (O R), ADM (A R), AUD (O R), support with an assisted access) with a scope of the whole tenant (<see cref="ListAnchorsQuery"/>).
/// </summary>
internal static class AnchorEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions AnchorsContract = new([], ["SEC-007", "SEC-029"], ["HR", "ADM", "AUD", "SUP"]);

    public static IEndpointRouteBuilder MapAnchorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Integrity");

        group.MapGet("/integrity/anchors", ListAnchorsAsync).WithName("IntegrityAnchors_List")
            .WithSummary("Los anclajes diarios del tenant, en orden de día UTC")
            .WithDescription(
                "Cada anclaje trae anchorSha256, prevAnchorSha256 y tenantRoot en hexadecimal, la raíz y el archivo de hojas de cada razón social, la ruta "
                + "del documento en la cuenta WORM y el estado de su verificación diaria (jornada-anchor/v1, SEC-007). Los hashes son los del índice en SQL: "
                + "para comprobarlos, jornada-verify lee los blobs de esas rutas. from y to acotan los días (inclusivo, aaaa-mm-dd). Cubren a todo el "
                + "tenant, así que piden un alcance de todo el tenant; con uno menor la respuesta es 403.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.IntegrityView), AnchorsContract)
            .Produces<AnchorPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        return endpoints;
    }

    private static async Task<IResult> ListAnchorsAsync(
        string? from,
        string? to,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.IntegrityView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new ListAnchorsQuery(scope, from, to, limit, cursor), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
