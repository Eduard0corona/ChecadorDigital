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

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// API-Exports, the asynchronous exports (07: <c>POST /exports/authority</c>, "HR, ADM, AUD (si se otorga) — reauth", K; RF-AUT-001..006, SEC-054;
/// BLK-F1-029 part 29e). The request queues the export and answers at once; the job of 29g generates it.
/// </summary>
internal static class ExportEndpoints
{
    internal const string Prefix = "/api/v1";

    // SEC-029: the matrix decides who requests it; SEC-045 and SEC-054: the request is in the audit log with who, what, why and the justification.
    private static readonly ContractExtensions AuthorityContract =
        new(["RF-AUT-001", "RF-AUT-002", "RF-AUT-005", "RF-AUT-006"], ["SEC-029", "SEC-045", "SEC-054"], ["HR", "ADM", "AUD"]);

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
                + "Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ExportAuthority), AuthorityContract)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .Produces<ExportAccepted>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static async Task<IResult> RequestAuthorityAsync(
        AuthorityExportDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.ExportAuthority, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new RequestAuthorityExportCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(accepted => TypedResults.Accepted($"{Prefix}/exports/{accepted.ExportId:D}", accepted));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
