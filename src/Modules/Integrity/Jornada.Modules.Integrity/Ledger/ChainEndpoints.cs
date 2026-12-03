using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>
/// API-Integrity, the chain of a worker (07: <c>GET /integrity/employees/{employeeId}/ledger</c>, BLK-F1-003 part 3b-2). Reading it is
/// <c>Integrity.View</c> (07 §2.3: HR (O R), ADM (A R), AUD (O R), support with an assisted access), bounded by the scope of the caller; outside it, 404.
/// </summary>
internal static class ChainEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions ChainContract = new([], ["SEC-006", "SEC-029"], ["HR", "ADM", "AUD", "SUP"]);

    public static IEndpointRouteBuilder MapChainEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Integrity");

        group.MapGet("/integrity/employees/{employeeId:guid}/ledger", ReadChainAsync).WithName("IntegrityLedger_List")
            .WithSummary("La cadena de hashes de un trabajador, en orden de seq")
            .WithDescription(
                "Cada entrada trae sus bytes canónicos (base64url), prevHash y entryHash en hexadecimal: entryHash = SHA-256(prevHash ‖ bytes), con la "
                + "génesis de jornada-ledger/v1 antes de la primera (NRM-012, SEC-006). La cabeza dice dónde termina la cadena al leerla, para detectar "
                + "una cola borrada o reescrita. fromSeq y toSeq acotan el rango (inclusivo). Un trabajador fuera de tu alcance, o sin cadena todavía, da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.IntegrityView), ChainContract)
            .Produces<ChainPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ReadChainAsync(
        Guid employeeId,
        long? fromSeq,
        long? toSeq,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.IntegrityView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new ReadChainQuery(scope, employeeId, fromSeq, toSeq, limit, cursor), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
