using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Scheduling.WorkModes;

/// <summary>
/// API-Admin-Policies, the work modes of BLK-F1-004 (07 <c>/employees/{employeeId}/work-modes</c>, RF-MOD-001, and <c>/hybrid-patterns</c>,
/// RF-MOD-002). The modes of a worker are read with <c>Policy.View</c> and assigned with <c>Policy.Manage</c>, with the worker within the scope of the
/// caller; the hybrid calendars are read with <c>Policy.View</c> for the whole tenant and written with <c>Policy.Manage</c> over the whole tenant
/// (SUPUESTO, <see cref="HybridPatternRules.OutOfScope"/>). A mode is never edited: a change of mode is a new one, which closes the one before.
/// </summary>
internal static class WorkModeEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions ModeRead = new(["RF-MOD-001"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions ModeWrite = new(["RF-MOD-001"], ["SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions PatternRead = new(["RF-MOD-002"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions PatternWrite = new(["RF-MOD-002"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapWorkModeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/employees/{employeeId:guid}/work-modes", ListModesAsync).WithName("WorkModes_List")
            .WithSummary("Modalidades base de un trabajador, por fecha de inicio")
            .WithDescription("Con activeOn, solo la que rige ese día. Un trabajador sin modalidades trabaja de forma presencial.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), ModeRead)
            .Produces<WorkModeAssignmentPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employees/{employeeId:guid}/work-modes", CreateModeAsync).WithName("WorkModes_Create")
            .WithSummary("Asignar la modalidad base de un trabajador desde una fecha")
            .WithDescription(
                "Cierra la modalidad anterior el día previo a validFrom (RF-MOD-001 CA2), así el historial no tiene huecos. validFrom es posterior al inicio de "
                + "la última modalidad (409 EffectiveDateConflict). Hybrid lleva un patrón híbrido vigente en validFrom, del trabajador o de un equipo; el acuerdo de teletrabajo es de Remote o Hybrid.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), ModeWrite)
            .RequireIdempotencyKey()
            .Produces<WorkModeAssignmentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/hybrid-patterns", ListPatternsAsync).WithName("HybridPatterns_List")
            .WithSummary("Patrones híbridos de la organización, por fecha de inicio")
            .WithDescription("Filtros opcionales: el tipo de dueño y su id, y el día que cubren (activeOn). Un dueño que no existe responde 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), PatternRead)
            .Produces<HybridPatternPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/hybrid-patterns", CreatePatternAsync).WithName("HybridPatterns_Create")
            .WithSummary("Crear el patrón híbrido de un trabajador o de un equipo")
            .WithDescription(
                "weekPattern da la modalidad de cada día ({\"Mon\":\"Remote\",\"Fri\":\"Remote\"}; los días omitidos son presenciales) o un ciclo de dos semanas "
                + "({\"weeks\":[{…},{…}]}, la semana A es la de validFrom). No se traslapa con otro patrón del mismo dueño (409 HybridPatternOverlap).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), PatternWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<HybridPatternView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/hybrid-patterns/{hybridPatternId:guid}", GetPatternAsync).WithName("HybridPatterns_Get")
            .WithSummary("Un patrón híbrido")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), PatternRead)
            .ReturnsEntityTag()
            .Produces<HybridPatternView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/hybrid-patterns/{hybridPatternId:guid}", UpdatePatternAsync).WithName("HybridPatterns_Update")
            .WithSummary("Reemplazar los días y el periodo de un patrón híbrido (su dueño no cambia)")
            .WithDescription("El periodo nuevo no se traslapa con otro patrón del dueño (409) ni deja fuera el primer día de una modalidad híbrida que lo usa (409).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), PatternWrite)
            .RequireIfMatch()
            .Produces<HybridPatternView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        return endpoints;
    }

    private static async Task<IResult> ListModesAsync(
        Guid employeeId, string? activeOn, int? limit, string? cursor, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyView, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListWorkModeAssignmentsQuery(scope, employeeId, activeOn, limit, cursor), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();
    }

    private static async Task<IResult> CreateModeAsync(
        Guid employeeId, WorkModeAssignmentDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateWorkModeAssignmentCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/employees/{employeeId}/work-modes?activeOn={view.ValidFrom}", view));
    }

    private static async Task<IResult> ListPatternsAsync(
        string? ownerType, Guid? ownerId, string? activeOn, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListHybridPatternsQuery(ownerType, ownerId, activeOn, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreatePatternAsync(
        HybridPatternDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateHybridPatternCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/hybrid-patterns/{view.Id}", view)));
    }

    private static async Task<IResult> GetPatternAsync(Guid hybridPatternId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetHybridPatternQuery(hybridPatternId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdatePatternAsync(
        Guid hybridPatternId,
        HybridPatternEdit edit,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateHybridPatternCommand(Person(user), scope, hybridPatternId, ifMatch, edit), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static IResult Tagged(HttpResponse response, string etag, IResult result)
    {
        response.Headers.ETag = etag;
        return result;
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
