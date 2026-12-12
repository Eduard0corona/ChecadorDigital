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
/// API-Admin-Organization, the groups of policies of BLK-F1-005 part 5c (07: <c>/policy-groups</c>, its members and its impact, "ADM", K / E; RF-ADM-012,
/// RN-220). A group and its members are written with <c>Policy.Configure</c> (the administrator); the group is read with <c>Policy.View</c>, like the rules
/// of verification, because it holds nothing personal. Its members show workers, so reading them is <c>Organization.Manage</c> over the workers in the scope,
/// as the members of a team. The impact is a count for the administrator who is about to save a change.
/// </summary>
internal static class PolicyGroupEndpoints
{
    private static readonly ContractExtensions GroupRead = new(["RF-ADM-012"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions GroupWrite = new(["RF-ADM-012"], ["SEC-028", "SEC-029"], ["ADM"]);
    private static readonly ContractExtensions MembersRead = new(["RF-ADM-012"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapPolicyGroupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization");

        group.MapGet("/policy-groups", ListAsync).WithName("PolicyGroups_List")
            .WithSummary("Grupos de políticas de la organización, por nombre")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), GroupRead)
            .Produces<PolicyGroupPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/policy-groups", CreateAsync).WithName("PolicyGroups_Create")
            .WithSummary("Crear un grupo de políticas con su prioridad")
            .WithDescription(
                "Entre dos grupos de un trabajador que fijan la misma clave gana el de mayor prioridad (RN-220); un empate se resuelve por el menor id y se "
                + "marca como ambiguo. Los miembros se agregan uno por uno (Manual).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), GroupWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<PolicyGroupView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/policy-groups/{policyGroupId:guid}", GetAsync).WithName("PolicyGroups_Get")
            .WithSummary("Un grupo de políticas")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), GroupRead)
            .ReturnsEntityTag()
            .Produces<PolicyGroupView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/policy-groups/{policyGroupId:guid}", UpdateAsync).WithName("PolicyGroups_Update")
            .WithSummary("Reemplazar el nombre y la prioridad de un grupo de políticas")
            .WithDescription("Pide antes su impacto: un cambio de prioridad puede cambiar qué grupo gana para sus miembros.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), GroupWrite)
            .RequireIfMatch()
            .Produces<PolicyGroupView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/policy-groups/{policyGroupId:guid}/members", ListMembersAsync).WithName("PolicyGroupMembers_List")
            .WithSummary("Miembros de un grupo de políticas con su vigencia, por nombre")
            .WithDescription("Incluye las membresías terminadas: el historial de cada trabajador en orden. Solo aparecen los trabajadores de tu alcance.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), MembersRead)
            .Produces<PolicyGroupMemberPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/policy-groups/{policyGroupId:guid}/members", AddMemberAsync).WithName("PolicyGroupMembers_Add")
            .WithSummary("Agregar un trabajador a un grupo de políticas desde una fecha")
            .WithDescription("Un trabajador puede estar en varios grupos a la vez, nunca dos veces en el mismo. La baja termina sus membresías.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), GroupWrite)
            .RequireIdempotencyKey()
            .Produces<PolicyGroupMemberView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/policy-groups/{policyGroupId:guid}/members/{employeeId:guid}/end", EndMemberAsync).WithName("PolicyGroupMembers_End")
            .WithSummary("Terminar la membresía vigente de un trabajador en un grupo de políticas")
            .WithDescription("validTo es el primer día fuera del grupo; la membresía queda en el historial.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), GroupWrite)
            .RequireIdempotencyKey()
            .Produces<PolicyGroupMemberView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/policy-groups/{policyGroupId:guid}/impact", ImpactAsync).WithName("PolicyGroups_Impact")
            .WithSummary("Cuántos trabajadores alcanza un cambio del grupo desde una fecha (\"afecta a 1,240\")")
            .WithDescription(
                "Cuenta los miembros vigentes ese día con relación laboral vigente ese día, antes de guardar un cambio (RF-ADM-012 CA1). Solo calcula: no "
                + "guarda nada, así que no pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyConfigure), GroupWrite)
            .Produces<PolicyGroupImpactView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListPolicyGroupsQuery(status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        PolicyGroupDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreatePolicyGroupCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/policy-groups/{view.Id}", view)));
    }

    private static async Task<IResult> GetAsync(Guid policyGroupId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetPolicyGroupQuery(policyGroupId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid policyGroupId,
        PolicyGroupDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new UpdatePolicyGroupCommand(Person(user), policyGroupId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> ListMembersAsync(
        Guid policyGroupId, int? limit, string? cursor, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListPolicyGroupMembersQuery(scope, policyGroupId, limit, cursor), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();
    }

    private static async Task<IResult> AddMemberAsync(
        Guid policyGroupId, PolicyGroupMemberDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyConfigure, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new AddPolicyGroupMemberCommand(Person(user), scope, policyGroupId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => TypedResults.Created($"{Prefix}/policy-groups/{policyGroupId}/members", view));
    }

    private static async Task<IResult> EndMemberAsync(
        Guid policyGroupId,
        Guid employeeId,
        PolicyGroupMemberEnd draft,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyConfigure, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Send(new EndPolicyGroupMemberCommand(Person(user), scope, policyGroupId, employeeId, draft), cancellationToken)
            .ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ImpactAsync(
        Guid policyGroupId, PolicyGroupImpactDraft draft, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetPolicyGroupImpactQuery(policyGroupId, draft), cancellationToken).ConfigureAwait(false)).ToHttpResult();
}
