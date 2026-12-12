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

namespace Jornada.Modules.Organization.Network;

/// <summary>
/// API-Admin-Organization, the allowed ranges of a web punch (07: <c>/allowed-ip-ranges</c>, "CIDR por tenant o centro", "ADM (reauth)", K / E; RF-VER-009,
/// 05 §7.6; BLK-F1-007 part 7b). They are written with <c>AllowedIpRange.Manage</c> (the administrator) and a recent authentication, and they are never
/// edited: a change is a new range and the old one deactivated. <c>SUPUESTO</c>: they are read with <c>Organization.View</c>, like the work sites.
/// </summary>
internal static class AllowedIpRangeEndpoints
{
    private static readonly ContractExtensions RangeRead = new(["RF-VER-009"], ["SEC-020", "SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions RangeWrite = new(["RF-VER-009"], ["SEC-020", "SEC-028", "SEC-029"], ["ADM"]);

    public static IEndpointRouteBuilder MapAllowedIpRangeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization");

        group.MapGet("/allowed-ip-ranges", ListAsync).WithName("AllowedIpRanges_List")
            .WithSummary("Rangos IP desde los que cuenta un marcaje web, por descripción")
            .WithDescription("Con scopeId, solo los de ese centro de trabajo; un centro que no existe es 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), RangeRead)
            .Produces<AllowedIpRangePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/allowed-ip-ranges", CreateAsync).WithName("AllowedIpRanges_Create")
            .WithSummary("Agregar un rango IP de toda la organización o de un centro de trabajo")
            .WithDescription(
                "Un marcaje web que llega desde el rango cuenta como hecho en la red de la oficina (método WebIp, RF-VER-009). Desde otra red, el marcaje "
                + "se registra igual y queda en revisión (D18). El rango no se edita: para cambiarlo se agrega uno nuevo y se desactiva el anterior. Pide una "
                + "autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AllowedIpRangeManage), RangeWrite)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<AllowedIpRangeView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/allowed-ip-ranges/{rangeId:guid}/deactivate", DeactivateAsync).WithName("AllowedIpRanges_Deactivate")
            .WithSummary("Desactivar un rango IP (nunca se elimina)")
            .WithDescription(
                "Desde ese momento ningún marcaje coincide con el rango. Los marcajes que ya coincidieron lo conservan. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AllowedIpRangeManage), RangeWrite)
            .RequireRecentAuthentication()
            .RequireIfMatch()
            .Produces<AllowedIpRangeView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/allowed-ip-ranges/current-address", CurrentAddressAsync).WithName("AllowedIpRanges_CurrentAddress")
            .WithSummary("Mi IP actual y los rangos activos que la contienen")
            .WithDescription(
                "La dirección desde la que el servidor ve esta solicitud, la misma que tomaría de un marcaje web hecho desde aquí, y los rangos activos que "
                + "la contienen, primero el que elegiría ese marcaje. address es null si el servidor no sabe quién llama. Nunca se guarda en caché "
                + "(Cache-Control: no-store).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), RangeRead)
            .NoStore()
            .Produces<CurrentAddressView>();
        return endpoints;
    }

    // The trusted proxies already wrote the client in RemoteIpAddress (SEC-020, ForwardedRequest); the address is answered, never logged (D12).
    private static async Task<IResult> CurrentAddressAsync(HttpContext http, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new CurrentAddressQuery(http.Connection.RemoteIpAddress), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> ListAsync(
        string? status, string? scopeType, Guid? scopeId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListAllowedIpRangesQuery(status, scopeType, scopeId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        AllowedIpRangeDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateAllowedIpRangeCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/allowed-ip-ranges/{view.Id}", view)));
    }

    private static async Task<IResult> DeactivateAsync(
        Guid rangeId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new DeactivateAllowedIpRangeCommand(Person(user), rangeId, ifMatch), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }
}
