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
/// API-Integrity, the proof of inclusion of a worker in a daily anchor (07: <c>GET /integrity/proofs?employeeId=&amp;date=</c>, 05 §5.6; BLK-F1-015 part
/// 15f-2). Reading it is <c>Integrity.View</c> (07 §2.3: HR (O R), ADM (A R), AUD (O R), support with an assisted access), bounded by the scope of the
/// caller; outside it, 404.
/// </summary>
internal static class ProofEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions ProofsContract = new([], ["SEC-007", "SEC-029"], ["HR", "ADM", "AUD", "SUP"]);

    public static IEndpointRouteBuilder MapProofEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Integrity");

        group.MapGet("/integrity/proofs", ReadProofAsync).WithName("IntegrityProofs_Get")
            .WithSummary("La prueba de inclusión de un trabajador en el anclaje de un día")
            .WithDescription(
                "Prueba RFC 6962 de la última entrada del trabajador registrada ese día UTC: su hoja, la ruta hasta la raíz de su razón social y la ruta "
                + "de esa razón social hasta el tenantRoot del día (05 §5.6). Con el anchor.json de la cuenta WORM (anchorBlob, anchorSha256) se comprueba "
                + "sin leer a ningún otro trabajador. Un trabajador fuera de tu alcance, sin entradas ese día o un día sin anclar dan 404; si los registros "
                + "del día ya no coinciden con su anclaje, 409 AnchorMismatch.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.IntegrityView), ProofsContract)
            .Produces<InclusionProof>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ReadProofAsync(
        Guid? employeeId,
        string? date,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.IntegrityView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new ReadProofQuery(scope, employeeId, date), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
