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

namespace Jornada.Modules.Scheduling.Rotations;

/// <summary>
/// API-Admin-Policies, the rotations of BLK-F2-003 part 3e (07 <c>GET/POST · PUT /shift-rotations</c>, RF-TUR-003, RN-042): reading is
/// <c>Policy.View</c> for the whole tenant (a rotation holds no data of workers); creating or changing one is <c>Policy.Manage</c> with a scope over the
/// whole tenant (SUPUESTO, <see cref="RotationRules.OutOfScope"/>). The cycle of a rotation never changes: a <c>PUT</c>, with <c>If-Match</c> (07: E),
/// changes its name and status and adds crews (SUPUESTO 9 of the block, until <c>PA-F2-003-4</c>).
/// </summary>
internal static class ShiftRotationEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions RotationRead = new(["RF-TUR-003"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions RotationWrite = new(["RF-TUR-003", "RF-TUR-008"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapShiftRotationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/shift-rotations", ListAsync).WithName("ShiftRotations_List")
            .WithSummary("Rotaciones de la organización, por nombre, con sus cuadrillas")
            .WithDescription("Filtro opcional: el estado (Active o Inactive).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), RotationRead)
            .Produces<ShiftRotationPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/shift-rotations", CreateAsync).WithName("ShiftRotations_Create")
            .WithSummary("Registrar una rotación de turnos con su ciclo y sus cuadrillas")
            .WithDescription(
                "positions lleva un día por posición del ciclo, desde la posición 0 en anchorDate: \"Rest\" o el turno de un día de una versión de plantilla "
                + "fija o semanal variable ({\"workScheduleVersionId\",\"day\"}); de 2 a 366 días. Cada cuadrilla sigue el ciclo con su desfase "
                + "(RN-042: pos(d) = ((d − ancla) + desfase) mod N). Una versión que no existe responde 404, y una que no trabaja ese día, 400. Devuelve las "
                + "advertencias de RN-047 de los próximos 60 días (art. 61, 63, 59 y 69): con alguna, se guarda solo con acceptWarnings (400 "
                + "ScheduleWarningsNotAccepted).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), RotationWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<ShiftRotationView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/shift-rotations/{shiftRotationId:guid}", GetAsync).WithName("ShiftRotations_Get")
            .WithSummary("Una rotación con sus cuadrillas")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), RotationRead)
            .ReturnsEntityTag()
            .Produces<ShiftRotationView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/shift-rotations/{shiftRotationId:guid}", UpdateAsync).WithName("ShiftRotations_Update")
            .WithSummary("Cambiar el nombre o el estado de una rotación y agregarle cuadrillas (su ciclo no cambia)")
            .WithDescription(
                "crews lleva todas las cuadrillas: las que ya tiene, con su mismo desfase, y las nuevas. Quitar una o cambiar su desfase responde 409 "
                + "ShiftRotationCrewImmutable: un ciclo distinto es una rotación nueva. Una rotación inactiva no se asigna de nuevo; sus asignaciones siguen.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), RotationWrite)
            .RequireIfMatch()
            .Produces<ShiftRotationView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListShiftRotationsQuery(status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        ShiftRotationDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateShiftRotationCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/shift-rotations/{view.Id}", view)));
    }

    private static async Task<IResult> GetAsync(Guid shiftRotationId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetShiftRotationQuery(shiftRotationId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid shiftRotationId,
        ShiftRotationEdit edit,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateShiftRotationCommand(Person(user), scope, shiftRotationId, ifMatch, edit), cancellationToken).ConfigureAwait(false);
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
