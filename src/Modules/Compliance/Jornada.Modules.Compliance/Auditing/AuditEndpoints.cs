using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Compliance.Auditing;

/// <summary>
/// API-Admin-Policies, the audit log (07: <c>GET /audit-entries</c>, BLK-F1-003 part 3c-3c; RF-ADM-017, RNF-023). Reading it is <c>Audit.View</c>
/// (07 §2.3: HR (O R), ADM (A R), AUD (O R), DEV (O R, only the entries about devices)), bounded by the scope of the caller.
/// </summary>
internal static class AuditEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions AuditContract = new(["RF-ADM-017"], ["SEC-045", "SEC-029"], ["HR", "ADM", "AUD", "DEV"]);

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/audit-entries", ListAuditEntriesAsync).WithName("AuditEntries_List")
            .WithSummary("La bitácora de auditoría del tenant, de la más reciente a la más antigua")
            .WithDescription(
                "Quién hizo qué, sobre qué entidad, cuándo y con qué rol (RF-ADM-017). Un campo personal solo dice que cambió y trae el digest del tenant "
                + "de campo|valor, nunca el valor. actor es la persona del tenant que actuó; entityType y entityId, la entidad; action, la acción; "
                + "fromInstant (inclusivo) y toInstant (exclusivo) acotan el instante, en RFC 3339. Quien alcanza todo el tenant ve todas las entradas; "
                + "con un alcance menor, solo las de los trabajadores que alcanza hoy. Un actor que nunca perteneció al tenant, o una entidad sin entradas a "
                + "tu alcance, da 404. prevHash y entryHash son los de la cadena de la bitácora del tenant (jornada-audit/v1).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AuditView), AuditContract)
            .Produces<AuditEntryPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAuditEntriesAsync(
        Guid? actor,
        string? entityType,
        string? entityId,
        string? action,
        string? fromInstant,
        string? toInstant,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.AuditView, cancellationToken).ConfigureAwait(false);
        var query = new ListAuditEntriesQuery(scope, actor, entityType, entityId, action, fromInstant, toInstant, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }
}
