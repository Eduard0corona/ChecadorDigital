using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel;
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
/// as much as editing the rule does. The route itself takes <c>Policy.Manage</c> (HR O, ADM A; 07 §2.3) since BLK-F1-023 part 23f, for one explicit
/// operation: with <c>purpose</c> <c>PhotoAlternative</c>, human resources assign a worker of their scope the method alternative to the photo without a
/// reason (D27, RF-VER-008 CA1; <see cref="AssignPhotoAlternativeCommand"/>). Without <c>purpose</c> the route is the configuration it always was: a caller
/// without <c>Policy.Configure</c> gets 403 before the configuration is validated or run (the body is already bound: one that does not bind is a 400 first), and the reason is required. The impact of a new value (07 <c>POST /policies/impact</c>, part 5d-3) is <c>Policy.Configure</c> too, without the
/// recent authentication: it only counts. The effective policy of a worker (07 <c>GET /employees/{employeeId}/effective-policy</c>, part 5d-2) is read
/// with the other routes of a worker.
/// </summary>
internal static class PolicyValueEndpoints
{
    private static readonly ContractExtensions ValueRead = new(["RF-ADM-012"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions ValueWrite = new(["RF-ADM-012", "RF-VER-008"], ["SEC-028", "SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions EffectiveRead = new(["RF-ADM-012"], ["SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions Impact = new(["RF-ADM-012"], ["SEC-028", "SEC-029"], ["ADM"]);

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
                + "último (428 sin ella, 412 si cambió). Repetir exactamente el último valor no cambia nada y lo devuelve. Para Verification.rule_id, "
                + "warnings lista los centros que alcanza sin la geocerca activa que pide su regla (RF-ADM-003 CA2): advierte y guarda. Pide una "
                + "autenticación reciente: un valor cambia qué regla de verificación aplica, como editarla. Sin purpose es la configuración: pide "
                + "Policy.Configure sobre el destino (403 sin él) y changeReason siempre; el texto de catálogo del método alternativo no es un motivo (400), "
                + "y la regla de un trabajador con el método alternativo vigente ese día o después no cambia por aquí (409 PhotoAlternativeInForce). Con "
                + "purpose PhotoAlternative es la operación del método alternativo a la foto (D27, RF-VER-008): solo Verification.rule_id con scopeType "
                + "Employee (400 en purpose), de un trabajador del alcance de Policy.Manage, sin changeReason (400), con una regla activa exactamente igual a "
                + "la regla vigente del trabajador ese día menos la foto: mismos canales y mismos grupos de métodos en cada modalidad y tipo de marcaje (400 "
                + "en value; también si la regla vigente no pide foto) y una fecha dentro de la adscripción actual (400 en validFrom). Se guarda con un texto "
                + "de catálogo, nunca con un motivo. PolicyValuesBusy (409) si otro cambio de la misma serie o de la regla está en curso: se puede reintentar.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), ValueWrite)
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
        group.MapPost("/policies/impact", ImpactAsync).WithName("Policies_Impact")
            .WithSummary("Cuántos trabajadores alcanza un valor nuevo de una clave en un nivel desde una fecha (\"afecta a 1,240\")")
            .WithDescription(
                "Antes de guardar el valor (RF-ADM-012 CA1): employees son los trabajadores con relación laboral y adscripción ese día a los que "
                + "aplicaría; overridden, los que su nivel alcanza pero conservan otro valor más específico (RN-220); ambiguous, los de employees a los que "
                + "llegaría solo por el desempate entre equipos o entre grupos de la misma prioridad. El valor que reemplaza en su mismo nivel no cuenta "
                + "como más específico. El destino responde como en el PUT que lo guardaría. Solo calcula: no guarda nada, así que no pide "
                + "Idempotency-Key ni una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), Impact)
            .Produces<PolicyImpactView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // 07 puts the effective policy of a worker with the other routes of a worker (API-Admin-Organization, "HR, ADM"), read as the others are: with
        // Organization.Manage and the scope of the caller.
        endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization")
            .MapGet("/employees/{employeeId:guid}/effective-policy", EffectiveAsync).WithName("EffectivePolicy_Get")
            .WithSummary("La política efectiva de un trabajador en un día, clave por clave con su origen")
            .WithDescription(
                "Resuelve cada clave por la jerarquía de RN-220 (ley o plataforma, organización, razón social, centro, equipo, grupo de mayor prioridad y "
                + "trabajador) con los valores vigentes ese día; sin date, hoy. Una mejora de un parámetro legal nunca da menos que la ley del día: si una "
                + "reforma posterior la dejó por debajo, aplica la ley y supersededPolicyValueId dice qué valor reemplaza. Un trabajador fuera del alcance "
                + "es 404, como uno que no existe; uno sin relación laboral o adscripción ese día es 400 en date.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), EffectiveRead)
            .Produces<EffectivePolicyView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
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

    private static async Task<IResult> ImpactAsync(
        PolicyImpactDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyConfigure, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new GetPolicyImpactQuery(scope, draft), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> EffectiveAsync(
        Guid employeeId, string? date, string? policy, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new GetEffectivePolicyQuery(scope, employeeId, date, policy), cancellationToken).ConfigureAwait(false)).ToHttpResult();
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
        Result<PolicyValueView> result;
        if (draft.Purpose is null)
        {
            // The configuration, as before part 23f: Policy.Configure, or 403 before its validator or handler runs. The draft is already bound here, so a body
            // that does not bind is a 400 of the framework first.
            var configures = await scopes.ResolveAsync(user, Permissions.PolicyConfigure, cancellationToken).ConfigureAwait(false);
            result = configures.IsNothing
                ? Error.Forbidden(
                    ErrorCodes.Forbidden,
                    "Los valores de las políticas los configura quien administra la organización. Con tu rol solo asignas el método alternativo a la foto (purpose PhotoAlternative).")
                : await dispatcher.Send(new SetPolicyValueCommand(Person(user), configures, policy, key, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var manages = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
            result = await dispatcher.Send(new AssignPhotoAlternativeCommand(Person(user), manages, policy, key, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        }

        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }
}
