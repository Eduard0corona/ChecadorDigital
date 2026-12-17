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

namespace Jornada.Modules.Scheduling.Schedules;

/// <summary>
/// API-Admin-Policies, the schedule templates of BLK-F1-004 (07 <c>/work-schedules</c>, RF-TUR-001 and RF-TUR-006): reading is <c>Policy.View</c> for
/// the whole tenant (a template holds no data of workers); creating one or adding a version is <c>Policy.Manage</c> with a scope over the whole tenant
/// (SUPUESTO, <see cref="ScheduleRules.OutOfScope"/>). A template is never edited in place: an edit is a new version from a date (RF-TUR-001 CA2).
/// </summary>
internal static class WorkScheduleEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions ScheduleRead = new(["RF-TUR-001"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions ScheduleWrite = new(["RF-TUR-001", "RF-TUR-006"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapWorkScheduleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/work-schedules", ListAsync).WithName("WorkSchedules_List")
            .WithSummary("Plantillas de horario de la organización, por nombre, con su última versión")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), ScheduleRead)
            .Produces<WorkSchedulePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/work-schedules", CreateAsync).WithName("WorkSchedules_Create")
            .WithSummary("Registrar una plantilla de horario con su primera versión")
            .WithDescription(
                "La definición lleva los tramos y pausas de cada día de la semana (Mon a Sun); un día que no aparece es libre. Devuelve el tipo de jornada "
                + "(RN-045) y los minutos programados por día y por semana, sin las pausas que no computan (RF-TUR-001 CA1).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), ScheduleWrite)
            .RequireIdempotencyKey()
            .Produces<WorkScheduleView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/work-schedules/{workScheduleId:guid}", GetAsync).WithName("WorkSchedules_Get")
            .WithSummary("Una plantilla de horario con todas sus versiones")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), ScheduleRead)
            .Produces<WorkScheduleView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/work-schedules/{workScheduleId:guid}/versions", AddVersionAsync).WithName("WorkScheduleVersions_Create")
            .WithSummary("Agregar una versión a una plantilla desde una fecha (el historial conserva la anterior)")
            .WithDescription(
                "La versión nueva empieza después del primer día de la última, que termina el día anterior (RF-TUR-001 CA2). Si programa a un menor de edad al "
                + "que se asigna la plantilla lo que prohíben los arts. 177 y 178 en los días que gobierna, no se guarda (422 ScheduleViolatesLaw), aun con "
                + "acceptWarnings.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), ScheduleWrite)
            .RequireIdempotencyKey()
            .Produces<WorkScheduleView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string? kind, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListWorkSchedulesQuery(kind, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        WorkScheduleDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateWorkScheduleCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/work-schedules/{view.Id}", view));
    }

    private static async Task<IResult> GetAsync(Guid workScheduleId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetWorkScheduleQuery(workScheduleId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> AddVersionAsync(
        Guid workScheduleId, WorkScheduleVersionDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new AddWorkScheduleVersionCommand(Person(user), scope, workScheduleId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/work-schedules/{view.Id}", view));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
