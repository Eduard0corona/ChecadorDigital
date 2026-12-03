using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Authorization;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Hybrid;
using static Jornada.Modules.Organization.Structure.StructureEndpoints;

namespace Jornada.Modules.Organization.Access;

/// <summary>
/// API-Admin-Policies, the roles of the people (07: <c>/role-assignments</c>, RF-ADM-011, D40): the administrator of the tenant reads, assigns and revokes
/// roles with scope and validity (<c>Role.Manage</c>). Assigning and revoking need a recent authentication (05 §8.3, 07 §2.2: "cambiar … roles"); reading
/// does not (SUPUESTO: 07 marks the row "ADM (reauth)", and 07 §2.2 asks it to change roles). A change removes the roles of the person from the cache of
/// this instance once it commits, so it counts at once here and within the minute of 05 §8.5 on the others.
/// </summary>
internal static class RoleAssignmentEndpoints
{
    private static readonly ContractExtensions Contract = new(["RF-ADM-011"], ["SEC-024", "SEC-028", "SEC-029"], ["ADM"]);

    public static IEndpointRouteBuilder MapRoleAssignmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/role-assignments", ListAsync).WithName("RoleAssignments_List")
            .WithSummary("Asignaciones de roles del tenant, con su alcance, vigencia y estado")
            .WithDescription(
                "userId deja las de una persona (404 si nunca perteneció al tenant). Incluye las programadas, las terminadas y las revocadas, para la "
                + "revisión de accesos.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage), Contract)
            .Produces<RoleAssignmentPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/role-assignments", AssignAsync).WithName("RoleAssignments_Create")
            .WithSummary("Asignar un rol con alcance y vigencia a una persona del tenant")
            .WithDescription(
                "El rol toma los alcances de 02 §5.2; el auditor lleva un último día. La vigencia empieza hoy o después (la historia de accesos no se "
                + "reescribe) y no se encima con otra del mismo rol y alcance. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage), Contract)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .Produces<RoleAssignmentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/role-assignments/{assignmentId:guid}/revoke", RevokeAsync).WithName("RoleAssignments_Revoke")
            .WithSummary("Revocar una asignación de rol al instante")
            .WithDescription(
                "Desde ese momento no da nada, digan lo que digan sus fechas; la fila se conserva para la revisión de accesos. No se revoca al último "
                + "administrador vigente. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage), Contract)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .Produces<RoleAssignmentView>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(Guid? userId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListRoleAssignmentsQuery(userId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> AssignAsync(
        RoleAssignmentDraft draft, ClaimsPrincipal user, IDispatcher dispatcher, ITenantContext tenantContext, HybridCache cache, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new AssignRoleCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            await ForgetAsync(cache, tenantContext, result.Value.UserId).ConfigureAwait(false);
        }

        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/role-assignments?userId={view.UserId}", view));
    }

    private static async Task<IResult> RevokeAsync(
        Guid assignmentId, ClaimsPrincipal user, IDispatcher dispatcher, ITenantContext tenantContext, HybridCache cache, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new RevokeRoleCommand(Person(user), assignmentId), cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            await ForgetAsync(cache, tenantContext, result.Value.UserId).ConfigureAwait(false);
        }

        return result.ToHttpResult();
    }

    // After the command committed (the dispatcher returns once its unit of work ends), so the next load reads the change. A load already running when the
    // entry goes away may still store what it read, for at most the minute of 05 §8.5. Not the token of the request: a client that leaves at that
    // instant must not leave the old roles in the cache.
    private static ValueTask ForgetAsync(HybridCache cache, ITenantContext tenantContext, Guid userId)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The roles of a person are of one tenant.");
        return cache.RemoveAsync(AssignedRolesReader.CacheKey(tenant, UserId.From(userId)), CancellationToken.None);
    }
}
