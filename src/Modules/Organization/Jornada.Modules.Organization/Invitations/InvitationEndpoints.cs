using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using static Jornada.Modules.Organization.Structure.StructureEndpoints;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// API-Admin-Organization, the invitations of the workers (07: "Invitación (correo, SMS, código impreso/QR)", RF-ADM-008; BLK-F1-009 part 9b): print
/// their activation codes and follow who activated. <c>Organization.Manage</c> (07: "HR, ADM"), bounded by the organizational scope of the caller.
/// </summary>
internal static class InvitationEndpoints
{
    private static readonly ContractExtensions Contract = new(["RF-ADM-008"], ["SEC-027", "SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapInvitationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization");

        group.MapGet("/invitations", ListAsync).WithName("Invitations_List")
            .WithSummary("Invitaciones de los trabajadores de tu alcance, el envío más antiguo primero")
            .WithDescription(
                "status es Sent, Activated, Expired o Revoked; olderThanDays deja las enviadas hace al menos esos días (RF-ADM-008 CA2: sin activar a los "
                + "3 días). Nunca el código.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), Contract)
            .Produces<InvitationPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/invitations/print", PrintAsync).WithName("Invitations_Print")
            .WithSummary("Imprimir el código de activación de hasta 100 trabajadores")
            .WithDescription(
                "Cada trabajador recibe un código nuevo de 7 días con su QR y el anterior deja de servir; su invitación abierta lo sigue y cuenta un "
                + "recordatorio, o se abre una. Todos o ninguno. Sin Idempotency-Key: la respuesta lleva los códigos en claro y no se guarda; repetirla "
                + "imprime códigos nuevos. Un trabajador solo de kiosco no tiene cuenta que activar (422 EmployeeKioskOnly). Mientras la organización no "
                + "acepte el contrato de encargo vigente (GET /dpa), 409 DpaNotAccepted (PRV-001).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), Contract)
            .Produces<PrintedInvitations>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        string? status, int? olderThanDays, int? limit, string? cursor, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListInvitationsQuery(scope, status, olderThanDays, limit, cursor), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();
    }

    private static async Task<IResult> PrintAsync(
        PrintInvitationsDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new PrintInvitationsCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);

        // The codes are the secret of each worker: no cache keeps them (RFC 9111 §5.2.2.5).
        response.Headers.CacheControl = "no-store";
        return result.ToHttpResult();
    }
}
