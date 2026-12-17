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

namespace Jornada.Modules.Scheduling.Assignments;

/// <summary>
/// API-Admin-Policies, the assignments of schedule of BLK-F1-004 (07 <c>/schedule-assignments</c>, RF-TUR-010), with the rotations of BLK-F2-003 part 3e:
/// reading is <c>Policy.View</c> for the whole tenant; assigning a template or a rotation, or ending an assignment, is <c>Policy.Manage</c> with a scope
/// over the whole tenant (SUPUESTO, <see cref="AssignmentRules.OutOfScope"/>). An assignment is never edited: a change of schedule ends the current one and
/// assigns another.
/// </summary>
internal static class ScheduleAssignmentEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions AssignmentRead = new(["RF-TUR-010"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions AssignmentWrite = new(["RF-TUR-010"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapScheduleAssignmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/schedule-assignments", ListAsync).WithName("ScheduleAssignments_List")
            .WithSummary("Asignaciones de horario de la organización, por fecha de inicio")
            .WithDescription(
                "Filtros opcionales: el nivel y su destino, la plantilla, la rotación y el día que cubren (activeOn). Un destino, una plantilla o una rotación "
                + "que no existen responden 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), AssignmentRead)
            .Produces<ScheduleAssignmentPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/schedule-assignments", CreateAsync).WithName("ScheduleAssignments_Create")
            .WithSummary(
                "Asignar una plantilla de horario o una rotación a un trabajador, grupo de políticas, equipo, centro, razón social o a toda la organización desde una fecha")
            .WithDescription(
                "La vigencia va de validFrom al día anterior a validTo (sin validTo, sin fin). No se traslapa con otra asignación del mismo nivel y destino: "
                + "la actual se termina primero (409 ScheduleAssignmentOverlap). Lleva workScheduleId o shiftRotationId con su crewCode, no los dos. La "
                + "plantilla debe regir desde validFrom. Una rotación activa se evalúa contra RN-047 desde validFrom: con advertencias, se asigna solo con "
                + "acceptWarnings (400 ScheduleWarningsNotAccepted). Entre las asignaciones de varios grupos de políticas de un trabajador gana la del grupo de "
                + "mayor prioridad (RN-040). Si programa a un menor de edad que alcanza lo que prohíben los arts. 177 y 178 (domingo, festivo, horas extra; "
                + "jornada o periodos sin reposo de un menor de 16) en los días que gobierna, no se guarda (422 ScheduleViolatesLaw), aun con acceptWarnings.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), AssignmentWrite)
            .RequireIdempotencyKey()
            .Produces<ScheduleAssignmentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        group.MapGet("/schedule-assignments/{scheduleAssignmentId:guid}", GetAsync).WithName("ScheduleAssignments_Get")
            .WithSummary("Una asignación de horario")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), AssignmentRead)
            .Produces<ScheduleAssignmentView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/schedule-assignments/{scheduleAssignmentId:guid}/end", EndAsync).WithName("ScheduleAssignments_End")
            .WithSummary("Terminar una asignación de horario desde una fecha, o adelantar su fin")
            .WithDescription("validTo es el primer día que ya no cubre: posterior a su inicio y, si ya tenía fin, anterior a ese fin (409 EffectiveDateConflict).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), AssignmentWrite)
            .RequireIdempotencyKey()
            .Produces<ScheduleAssignmentView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        string? targetType,
        Guid? targetId,
        Guid? workScheduleId,
        Guid? shiftRotationId,
        string? activeOn,
        int? limit,
        string? cursor,
        IDispatcher dispatcher,
        CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListScheduleAssignmentsQuery(targetType, targetId, workScheduleId, activeOn, limit, cursor, shiftRotationId), cancellationToken)
            .ConfigureAwait(false))
            .ToHttpResult();

    private static async Task<IResult> CreateAsync(
        ScheduleAssignmentDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateScheduleAssignmentCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/schedule-assignments/{view.Id}", view));
    }

    private static async Task<IResult> GetAsync(Guid scheduleAssignmentId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetScheduleAssignmentQuery(scheduleAssignmentId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> EndAsync(
        Guid scheduleAssignmentId, ScheduleAssignmentEnd end, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new EndScheduleAssignmentCommand(Person(user), scope, scheduleAssignmentId, end), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
