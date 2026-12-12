using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Employees;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// The tree of departments and the teams of BLK-F1-002 part 2b (07: <c>/departments</c>, <c>/teams</c>; RF-ADM-005). Reading is <c>Organization.View</c>
/// for the whole tenant; changing is <c>Organization.Manage</c>, bounded by the scope of the caller: a department through its ancestors, a team by itself.
/// The members of a team (<c>/teams/{id}/members</c>, part 2d-3) show workers, so even reading them is <c>Organization.Manage</c> over the workers in the
/// scope, as the list of workers.
/// </summary>
internal static partial class StructureEndpoints
{
    private static readonly ContractExtensions TreeRead = new(["RF-ADM-005"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions TreeWrite = new(["RF-ADM-005"], ["SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions TeamMembersContract = new(["RF-ADM-005"], ["SEC-029"], ["HR", "ADM"]);

    private static void MapDepartmentsAndTeams(RouteGroupBuilder group)
    {
        group.MapGet("/departments", ListDepartmentsAsync).WithName("Departments_List")
            .WithSummary("Áreas de la organización, por nombre (el padre de cada una arma el árbol)")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), TreeRead)
            .Produces<DepartmentPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/departments", CreateDepartmentAsync).WithName("Departments_Create")
            .WithSummary("Agregar un área como raíz o debajo de un área activa")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TreeWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<DepartmentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/departments/{departmentId:guid}", GetDepartmentAsync).WithName("Departments_Get")
            .WithSummary("Un área")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), TreeRead)
            .ReturnsEntityTag()
            .Produces<DepartmentView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/departments/{departmentId:guid}", UpdateDepartmentAsync).WithName("Departments_Update")
            .WithSummary("Reemplazar la clave y el nombre de un área")
            .WithDescription("Su lugar en el árbol cambia con /move.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TreeWrite)
            .RequireIfMatch()
            .Produces<DepartmentView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/departments/{departmentId:guid}/move", MoveDepartmentAsync).WithName("Departments_Move")
            .WithSummary("Mover un área, con todo lo que cuelga de ella, debajo de otra o a la raíz")
            .WithDescription("El movimiento aplica hoy. Un área no queda debajo de sí misma ni de las que cuelgan de ella, y el árbol admite hasta 10 niveles.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TreeWrite)
            .AcceptIdempotencyKey()
            .RequireIfMatch()
            .Produces<DepartmentView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/departments/{departmentId:guid}/deactivate", DeactivateDepartmentAsync).WithName("Departments_Deactivate")
            .WithSummary("Desactivar un área sin áreas activas debajo (nunca se elimina)")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TreeWrite)
            .AcceptIdempotencyKey()
            .RequireIfMatch()
            .Produces<DepartmentView>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/teams", ListTeamsAsync).WithName("Teams_List")
            .WithSummary("Equipos de la organización, por nombre")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), TreeRead)
            .Produces<TeamPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/teams", CreateTeamAsync).WithName("Teams_Create")
            .WithSummary("Registrar un equipo")
            .WithDescription("Un equipo da alcance de consulta, no autoridad de aprobación: esa sale del jefe directo (D38), y su responsable no lo sustituye.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TreeWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<TeamView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/teams/{teamId:guid}", GetTeamAsync).WithName("Teams_Get")
            .WithSummary("Un equipo")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), TreeRead)
            .ReturnsEntityTag()
            .Produces<TeamView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/teams/{teamId:guid}", UpdateTeamAsync).WithName("Teams_Update")
            .WithSummary("Reemplazar los datos de un equipo")
            .WithDescription("El responsable es un trabajador sin baja; no sustituye al jefe directo de los miembros (D38).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TreeWrite)
            .RequireIfMatch()
            .Produces<TeamView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/teams/{teamId:guid}/members", ListTeamMembersAsync).WithName("TeamMembers_List")
            .WithSummary("Miembros de un equipo con su vigencia, por nombre")
            .WithDescription("Incluye las membresías terminadas: el historial de cada trabajador en orden. Solo aparecen los trabajadores de tu alcance.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TeamMembersContract)
            .Produces<TeamMemberPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/teams/{teamId:guid}/members", AddTeamMemberAsync).WithName("TeamMembers_Add")
            .WithSummary("Agregar un trabajador a un equipo desde una fecha")
            .WithDescription("Un trabajador puede estar en varios equipos a la vez, nunca dos veces en el mismo (D38).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TeamMembersContract)
            .RequireIdempotencyKey()
            .Produces<TeamMemberView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/teams/{teamId:guid}/members/{employeeId:guid}/end", EndTeamMemberAsync).WithName("TeamMembers_End")
            .WithSummary("Terminar la membresía vigente de un trabajador en un equipo")
            .WithDescription("validTo es el primer día fuera del equipo; la membresía queda en el historial.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), TeamMembersContract)
            .RequireIdempotencyKey()
            .Produces<TeamMemberView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> ListDepartmentsAsync(string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListDepartmentsQuery(status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateDepartmentAsync(
        DepartmentDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateDepartmentCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/departments/{view.Id}", view)));
    }

    private static async Task<IResult> GetDepartmentAsync(Guid departmentId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetDepartmentQuery(departmentId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateDepartmentAsync(
        Guid departmentId,
        DepartmentEdit edit,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateDepartmentCommand(Person(user), scope, departmentId, ifMatch, edit), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> MoveDepartmentAsync(
        Guid departmentId,
        DepartmentMove move,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new MoveDepartmentCommand(Person(user), scope, departmentId, ifMatch, move), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> DeactivateDepartmentAsync(
        Guid departmentId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new DeactivateDepartmentCommand(Person(user), scope, departmentId, ifMatch), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> ListTeamsAsync(string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListTeamsQuery(status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateTeamAsync(
        TeamDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateTeamCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/teams/{view.Id}", view)));
    }

    private static async Task<IResult> GetTeamAsync(Guid teamId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetTeamQuery(teamId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateTeamAsync(
        Guid teamId,
        TeamDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateTeamCommand(Person(user), scope, teamId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> ListTeamMembersAsync(
        Guid teamId, int? limit, string? cursor, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListTeamMembersQuery(scope, teamId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> AddTeamMemberAsync(
        Guid teamId, TeamMemberDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new AddTeamMemberCommand(Person(user), scope, teamId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/teams/{teamId}/members", view));
    }

    private static async Task<IResult> EndTeamMemberAsync(
        Guid teamId, Guid employeeId, TeamMemberEnd draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Send(new EndTeamMemberCommand(Person(user), scope, teamId, employeeId, draft), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();
    }
}
