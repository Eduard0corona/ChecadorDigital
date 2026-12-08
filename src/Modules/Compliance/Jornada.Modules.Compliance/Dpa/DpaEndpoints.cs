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

namespace Jornada.Modules.Compliance.Dpa;

/// <summary>
/// API-Admin-Policies, the data processing agreement of the tenant (07: <c>GET /dpa</c> and <c>POST /dpa/accept</c>, "ADM", K; PRV-001; BLK-F1-020 part
/// 20c). <c>SUPUESTO</c>: both take <c>Agreement.Manage</c>, the permission of the administrator over the documents of compliance (07 §2.3, "convenio y aviso,
/// administración"), because only the administrator has the two routes in 07 and §2.3 gives them no row of their own.
/// </summary>
internal static class DpaEndpoints
{
    internal const string Prefix = "/api/v1";

    // x-sec only takes SEC-*: PRV-001 goes in the descriptions, and the RF is RF-PLT-001, whose trace is PRV-001 (02 §8.15). SEC-045: the acceptance is in
    // the audit log with its IP.
    private static readonly ContractExtensions DpaContract = new(["RF-PLT-001"], ["SEC-029", "SEC-045"], ["ADM"]);

    public static IEndpointRouteBuilder MapDpaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/dpa", GetAsync).WithName("Dpa_Get")
            .WithSummary("El contrato de encargo vigente y si la organización ya lo aceptó")
            .WithDescription(
                "El texto exacto de la versión vigente del contrato de encargo del tratamiento de datos (PRV-001) y su SHA-256, que es lo que se acepta. "
                + "acceptance es la aceptación de esa versión por la organización, o null si nadie la ha aceptado. Mientras no se acepte, no se pueden dar "
                + "de alta trabajadores ni enviarles invitaciones (409 DpaNotAccepted).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), DpaContract)
            .Produces<DpaView>();
        group.MapPost("/dpa/accept", AcceptAsync).WithName("Dpa_Accept")
            .WithSummary("Aceptar la versión vigente del contrato de encargo en nombre de la organización")
            .WithDescription(
                "version y contentSha256 son los de la versión que se leyó con GET /dpa; si el contrato cambió desde entonces, 409 DpaContentMismatch. "
                + "signatoryName y signatoryRole son el nombre y el cargo de quien firma. Queda la evidencia: quién, cuándo, qué versión, el hash del "
                + "texto y la IP, en la bitácora de auditoría. La organización acepta cada versión una vez: si ya estaba aceptada, responde 200 con esa "
                + "aceptación y no registra nada.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), DpaContract)
            .RequireIdempotencyKey()
            .Produces<DpaAcceptanceView>()
            .Produces<DpaAcceptanceView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> GetAsync(IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetDpaQuery(), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> AcceptAsync(AcceptDpaDraft draft, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new AcceptDpaCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(accepted => accepted.Created
            ? TypedResults.Created($"{Prefix}/dpa", accepted.View)
            : TypedResults.Ok(accepted.View));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
