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

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// API-Approvals, the delegations (07: <c>GET /approval-delegations · POST · POST /{id}/end</c>, "Delegaciones propias (o de un jefe, por RH)"; RN-202;
/// BLK-F2-004 part 4c-1). Written and read with <c>Approval.Decide</c>, as the rest of API-Approvals (07 §2.3: "bandeja, decisiones y delegaciones").
/// </summary>
internal static class ApprovalDelegationEndpoints
{
    private const string Prefix = "/api/v1";

    // RF-ADM-010 without x-rf until 4c-2 applies the delegations to the steps (its criteria are about who decides) and its tests cover them.
    private static readonly ContractExtensions DelegationContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapApprovalDelegationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var api = endpoints.MapGroup(Prefix).WithTags("API-Approvals");
        api.MapGet("/approval-delegations", ListAsync).WithName("ApprovalDelegations_List")
            .WithSummary("Delegaciones de aprobación que ves")
            .WithDescription(
                "Las delegaciones que das o recibes y, como RH, las de los jefes de tu alcance (el administrador, las de toda la organización): activas, " +
                "programadas, pasadas y terminadas, la de primer día más reciente primero, en páginas con cursor. Cada una con su jefe y su delegado (id y " +
                "nombre), sus días (los dos se incluyen, en la zona del centro de trabajo del jefe), los tipos de solicitud que cubre, si reasigna los " +
                "pendientes, su estado (Active o Ended) y su etag para terminarla.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), DelegationContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<ApprovalDelegationPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        api.MapPost("/approval-delegations", CreateAsync).WithName("ApprovalDelegations_Create")
            .WithSummary("Delegar aprobaciones en otra persona por unos días")
            .WithDescription(
                "Un jefe delega sus aprobaciones (delegatorEmployeeId vacío: las propias) o RH lo hace por un jefe de su alcance: a quién " +
                "(delegateEmployeeId), del primer al último día, ambos incluidos, en la zona del centro de trabajo del jefe (el primero es hoy o después), " +
                "qué tipos de solicitud (subjectKinds, al menos uno, por su nombre) y si reasigna los pendientes (reassignPending). Un jefe fuera de tu " +
                "alcance o un trabajador que no existe da 404; un jefe o un delegado sin relación laboral vigente, 409 InvalidStateTransition; una " +
                "delegación que comparte un tipo y un día con otra activa del mismo jefe, 409 ApprovalDelegationOverlap. Nunca es una delegación por " +
                "defecto. Pide Idempotency-Key: reenviar la misma llave devuelve la misma delegación.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), DelegationContract)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<ApprovalDelegationView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        api.MapPost("/approval-delegations/{delegationId:guid}/end", EndAsync).WithName("ApprovalDelegations_End")
            .WithSummary("Terminar una delegación antes de su último día")
            .WithDescription(
                "La termina su jefe, o RH de su alcance: queda Ended con sus días como estaban. Una que no existe o fuera de tu alcance da 404 (el " +
                "delegado no la termina); una ya terminada o cuyo último día ya pasó, 409 InvalidStateTransition. Pide If-Match con su etag (412 si " +
                "cambió) e Idempotency-Key, como las decisiones de la bandeja: reenviar la misma llave devuelve la misma respuesta.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ApprovalDecide), DelegationContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<ApprovalDelegationView>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        HttpContext http, IScopeResolver scopes, IDispatcher dispatcher, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new ListApprovalDelegationsQuery(Person(user), scope, limit, cursor), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> CreateAsync(
        ApprovalDelegationDraft draft, HttpContext http, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateApprovalDelegationCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
        {
            http.Response.Headers.ETag = view.ETag;
            return TypedResults.Created($"{Prefix}/approval-delegations/{view.Id}", view);
        });
    }

    private static async Task<IResult> EndAsync(
        Guid delegationId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var scope = await scopes.ResolveAsync(user, Permissions.ApprovalDecide, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new EndApprovalDelegationCommand(Person(user), scope, delegationId, ifMatch), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view =>
        {
            http.Response.Headers.ETag = view.ETag;
            return TypedResults.Ok(view);
        });
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
