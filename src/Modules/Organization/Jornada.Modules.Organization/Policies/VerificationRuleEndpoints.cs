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
/// API-Admin-Policies, the rules of verification of BLK-F1-005 (07: <c>/verification-rules</c>, "ADM (reauth)", K / E; RF-VER-010, RF-VER-011, RN-141).
/// They are written with <c>Policy.Configure</c> (the administrator) and a recent authentication. <c>SUPUESTO</c>: they are read with <c>Policy.View</c>,
/// like the schedules, because human resources and the auditor need to see what a worker is asked (RF-VER-010 CA3) and a rule holds nothing personal.
/// </summary>
internal static class VerificationRuleEndpoints
{
    private static readonly ContractExtensions RuleRead = new(["RF-VER-010"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions RuleWrite = new(["RF-VER-010", "RF-VER-011"], ["SEC-028", "SEC-029"], ["ADM"]);

    /// <summary>The change of a rule also keeps the method alternative to the photo of the workers that hold it (RF-VER-008, BLK-F1-023 part 23f).</summary>
    private static readonly ContractExtensions RuleUpdate = new(["RF-VER-010", "RF-VER-011", "RF-VER-008"], ["SEC-028", "SEC-029"], ["ADM"]);

    public static IEndpointRouteBuilder MapVerificationRuleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/verification-rules", ListAsync).WithName("VerificationRules_List")
            .WithSummary("Reglas de verificación de la organización, por nombre")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), RuleRead)
            .Produces<VerificationRulePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/verification-rules", CreateAsync).WithName("VerificationRules_Create")
            .WithSummary("Crear una regla de verificación: canales y métodos (A o B) y C por modalidad y tipo de marcaje")
            .WithDescription(
                "La regla da, para cada modalidad del día (OnSite, Remote y Field), sus canales y sus grupos de métodos: todos los grupos y un método de "
                + "cada uno (RN-141), con variantes por tipo de marcaje. Una verificación fallida siempre registra el marcaje en revisión: la única acción es "
                + "Flag (D18, RF-VER-011 CA4). Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), RuleWrite)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<VerificationRuleView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/verification-rules/{ruleId:guid}", GetAsync).WithName("VerificationRules_Get")
            .WithSummary("Una regla de verificación")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), RuleRead)
            .ReturnsEntityTag()
            .Produces<VerificationRuleView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/verification-rules/{ruleId:guid}", UpdateAsync).WithName("VerificationRules_Update")
            .WithSummary("Reemplazar una regla de verificación (sube su versión)")
            .WithDescription(
                "La regla conserva su id, así que todo nivel que la asigna toma el texto nuevo. Un cambio sube su versión; la misma regla no cambia nada. "
                + "Si la regla pide la ubicación en la zona, warnings lista los centros donde aplica que no tienen una geocerca activa (RF-ADM-003 CA2): "
                + "advierte y guarda. Pide una autenticación reciente. Si la regla es el método alternativo a la foto de algún trabajador, vigente o futuro "
                + "(D27), su expresión no cambia (409 RuleIsPhotoAlternative; su nombre sí): se crea otra regla y se reasigna el método alternativo. "
                + "PolicyValuesBusy (409) si otro cambio de la regla o una asignación que la nombra está en curso: se puede reintentar.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), RuleUpdate)
            .RequireRecentAuthentication()
            .RequireIfMatch()
            .Produces<VerificationRuleView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListVerificationRulesQuery(status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        VerificationRuleDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateVerificationRuleCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/verification-rules/{view.Id}", view)));
    }

    private static async Task<IResult> GetAsync(Guid ruleId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetVerificationRuleQuery(ruleId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid ruleId,
        VerificationRuleDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new UpdateVerificationRuleCommand(Person(user), ruleId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }
}
