using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using static Jornada.Modules.Organization.Structure.StructureEndpoints;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// API-Admin-Policies, the values of the policies of BLK-F1-005 part 5d (07: <c>GET /policies</c> "HR (R), ADM" and <c>PUT /policies/{policy}/{key}</c>
/// "ADM", E; RN-220 to RN-222, RF-ADM-012). Reading is <c>Policy.View</c>, like the rules and the groups, with the values of a worker only for whoever
/// reaches them; writing is <c>Policy.Configure</c> (the administrator) with a recent authentication: 07 §2.2 asks for it to change the rules of
/// verification, geofences and retention, and a value of <c>Verification.rule_id</c>, of <c>Verification.margin_m</c> or of a key of retention changes them
/// as much as editing the rule does.
/// </summary>
internal static class PolicyValueEndpoints
{
    private static readonly ContractExtensions ValueRead = new(["RF-ADM-012"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions ValueWrite = new(["RF-ADM-012"], ["SEC-028", "SEC-029"], ["ADM"]);

    public static IEndpointRouteBuilder MapPolicyValueEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/policies", ListAsync).WithName("Policies_List")
            .WithSummary("Valores de las políticas por clave y nivel, con su vigencia")
            .WithDescription(
                "Incluye la historia de cada clave en cada nivel; con date, solo los vigentes ese día. Un scopeId sin scopeType se busca en todos los "
                + "niveles. Los valores de un trabajador solo aparecen a quien lo tiene en su alcance; un trabajador fuera de él es 404, como uno que no "
                + "existe.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), ValueRead)
            .Produces<PolicyValuePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/policies/{policy}/{key}", SetAsync).WithName("Policies_Set")
            .WithSummary("Guardar un valor nuevo de una clave en un nivel desde una fecha")
            .WithDescription(
                "Versiona: el valor anterior del mismo nivel termina el primer día del nuevo, y el nuevo empieza después del anterior. Una mejora de un "
                + "parámetro legal se valida contra la ley vigente ese día (RN-221: LegalMinimumViolation, RegulatoryParameterLocked). Un valor con "
                + "advertencia legal pide acceptLegalWarning. El primer valor de una clave en un nivel no lleva If-Match; los siguientes llevan la ETag del "
                + "último (428 sin ella, 412 si cambió). Repetir exactamente el último valor no cambia nada y lo devuelve. Pide una autenticación "
                + "reciente: un valor cambia qué regla de verificación aplica, como editarla.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), ValueWrite)
            .RequireRecentAuthentication()
            .ReturnsEntityTag()
            .Produces<PolicyValueView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        string? policy,
        string? key,
        string? scopeType,
        Guid? scopeId,
        string? date,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyView, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListPolicyValuesQuery(scope, policy, key, scopeType, scopeId, date, limit, cursor), cancellationToken)
            .ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> SetAsync(
        string policy,
        string key,
        PolicyValueDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyConfigure, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new SetPolicyValueCommand(Person(user), scope, policy, key, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }
}
