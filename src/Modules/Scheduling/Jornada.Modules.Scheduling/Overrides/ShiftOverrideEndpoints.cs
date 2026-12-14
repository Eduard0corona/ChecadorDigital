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

namespace Jornada.Modules.Scheduling.Overrides;

/// <summary>
/// API-Admin-Policies, the changes of shift by date of BLK-F2-003 part 3f (07 <c>GET/POST /employees/{employeeId}/shift-overrides</c>, "MGR, HR";
/// RF-TUR-003 CA2, RN-040 step 1, RN-041). They are read with <c>ShiftOverride.View</c> and created with <c>ShiftOverride.Manage</c>, with the worker within
/// the scope of the caller: a worker outside it, like one of another tenant, is a 404 (07 §2.2). A change is never edited nor undone (<c>PA-F2-003-5</c>).
/// </summary>
internal static class ShiftOverrideEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions Read = new(["RF-TUR-003"], ["SEC-029"], ["MGR", "HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions Write = new(["RF-TUR-003"], ["SEC-029"], ["MGR", "HR", "ADM"]);

    public static IEndpointRouteBuilder MapShiftOverrideEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/employees/{employeeId:guid}/shift-overrides", ListAsync).WithName("ShiftOverrides_List")
            .WithSummary("Sobrescrituras de turno de un trabajador, por fecha")
            .WithDescription("from y to (AAAA-MM-DD, incluyentes) acotan los días. Un trabajador fuera del alcance responde 404, como uno que no existe.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ShiftOverrideView), Read)
            .Produces<ShiftOverridePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employees/{employeeId:guid}/shift-overrides", CreateAsync).WithName("ShiftOverrides_Create")
            .WithSummary("Cambiar el turno de un trabajador en una fecha o designar un festivo para laborarlo")
            .WithDescription(
                "definition es \"Rest\" o el turno de un día de una versión de plantilla fija o semanal variable ({\"workScheduleVersionId\":\"…\",\"day\":\"Mon\"}); "
                + "prevalece sobre la asignación de ese día y solo de ese día (RN-040). isHolidayWorkDesignation designa un festivo para laborarlo (art. 75): va con "
                + "un turno en un día de descanso obligatorio del trabajador, y un turno en ese día la necesita. Con advertencias de RN-047 se guarda solo con "
                + "acceptWarnings. Una segunda sobrescritura del mismo día responde 409 DuplicateShiftOverride. Si programa a un trabajador menor de edad lo que "
                + "prohíben los arts. 177 y 178, no se guarda (422 ScheduleViolatesLaw), aun con acceptWarnings.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ShiftOverrideManage), Write)
            .RequireIdempotencyKey()
            .Produces<ShiftOverrideView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        Guid employeeId,
        string? from,
        string? to,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.ShiftOverrideView, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListShiftOverridesQuery(scope, employeeId, from, to, limit, cursor), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();
    }

    private static async Task<IResult> CreateAsync(
        Guid employeeId, ShiftOverrideDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.ShiftOverrideManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateShiftOverrideCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
            TypedResults.Created($"{Prefix}/employees/{employeeId}/shift-overrides?from={view.WorkdayDate}&to={view.WorkdayDate}", view));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
