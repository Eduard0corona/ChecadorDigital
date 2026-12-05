using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using static Jornada.Modules.Organization.Structure.StructureEndpoints;

namespace Jornada.Modules.Organization.Access;

/// <summary>
/// The people of the tenant for the administrator of its roles (UX-098, RF-ADM-011): <c>/role-assignments</c> names a person by their <c>userId</c>, and this
/// list gives their name, the state of their membership, whether their account has a second factor, their employee record and their roles in force or
/// to come (<c>Role.Manage</c>, like the roles). SUPUESTO: 07 has no such operation; it is proposed for API-Admin-Policies (BLK-F1-008 8g-1). Never the e-mail or the phone: the view
/// <c>identity.TenantMemberDirectory</c> does not hold them.
/// </summary>
internal static class UserEndpoints
{
    private static readonly ContractExtensions Contract = new(["RF-ADM-011"], ["SEC-024", "SEC-028"], ["ADM"]);

    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/users", ListAsync).WithName("Users_List")
            .WithSummary("Personas del tenant, por nombre, con el estado de su membresía, su segundo factor y sus roles vigentes o programados")
            .WithDescription(
                "search busca el inicio del nombre o de una de sus palabras. status es Invited, Active, Suspended o Revoked; sin él vienen todas, también "
                + "quien ya salió, para la revisión de accesos. roles trae las asignaciones vigentes o programadas; las terminadas y las revocadas están "
                + "en /role-assignments. Nunca el correo ni el celular.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage), Contract)
            .Produces<UserPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapGet("/users/{userId:guid}", GetAsync).WithName("Users_Get")
            .WithSummary("Una persona del tenant")
            .WithDescription("404 si la persona nunca perteneció al tenant.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage), Contract)
            .Produces<UserView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        string? search, string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListUsersQuery(search, status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> GetAsync(Guid userId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetUserQuery(userId), cancellationToken).ConfigureAwait(false)).ToHttpResult();
}
