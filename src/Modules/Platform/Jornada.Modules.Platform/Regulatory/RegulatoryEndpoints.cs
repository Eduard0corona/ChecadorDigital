using System.Security.Claims;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>
/// API-Platform, regulatory catalogue (07: <c>/platform/regulatory-parameter-sets</c>, <c>/platform/statutory-holidays</c>; RF-PLT-008, RN-243), and
/// API-Admin-Policies <c>GET /legal-parameters</c> (read only for the tenant). SUPUESTO: the realm of the platform (RF-PLT-006) arrives with its block;
/// until then nobody holds <c>Platform.View</c> or <c>Platform.Manage</c> (a tenant never assigns a role of the platform), so the platform operations
/// answer 403 to every caller (deny by default) and the tests reach them with fixed roles.
/// </summary>
internal static class RegulatoryEndpoints
{
    // SEC-028: the platform reaches no data of workers (the catalogue has none); SEC-029: the matrix of permissions.
    private static readonly ContractExtensions PlatformRead = new(["RF-PLT-008"], ["SEC-028", "SEC-029"], ["PLA", "SUP"]);
    private static readonly ContractExtensions PlatformWrite = new(["RF-PLT-008"], ["SEC-028", "SEC-029"], ["PLA"]);
    private static readonly ContractExtensions TenantRead = new(["RF-PLT-008"], ["SEC-029"], ["HR", "ADM", "PAY", "AUD"]);

    public static IEndpointRouteBuilder MapRegulatoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var platform = endpoints.MapGroup("/api/v1/platform").WithTags("API-Platform");
        platform.MapGet("/regulatory-parameter-sets", ListAsync).WithName("RegulatoryParameterSets_List")
            .WithSummary("Versiones del catálogo normativo, en todos sus estados")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), PlatformRead)
            .Produces<RegulatoryParameterSetPage>();
        platform.MapGet("/regulatory-parameter-sets/{setId:guid}", GetAsync).WithName("RegulatoryParameterSets_Get")
            .WithSummary("Una versión del catálogo con sus parámetros y días de descanso")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), PlatformRead)
            .Produces<RegulatoryParameterSetDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        platform.MapPost("/regulatory-parameter-sets", CreateAsync).WithName("RegulatoryParameterSets_Create")
            .WithSummary("Crear una versión del catálogo como borrador")
            .WithDescription("Entra en vigor solo después de dos aprobaciones de personas distintas y su publicación (RF-PLT-008 CA2). Una corrección es una versión nueva con otro código: una versión publicada no cambia (RN-222).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), PlatformWrite)
            .RequireIdempotencyKey()
            .Produces<RegulatoryParameterSetDetail>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        platform.MapPost("/regulatory-parameter-sets/{setId:guid}/approve", ApproveAsync).WithName("RegulatoryParameterSets_Approve")
            .WithSummary("Aprobar una versión del catálogo (dos veces, por personas distintas)")
            .WithDescription("La primera aprobación cierra el borrador: sus filas ya no cambian, así que la segunda persona aprueba lo mismo que vio la primera. La misma persona no aprueba dos veces (403 ConflictOfInterest).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), PlatformWrite)
            .AcceptIdempotencyKey()
            .Produces<RegulatoryParameterSetSummary>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        platform.MapPost("/regulatory-parameter-sets/{setId:guid}/publish", PublishAsync).WithName("RegulatoryParameterSets_Publish")
            .WithSummary("Publicar una versión del catálogo aprobada dos veces")
            .WithDescription("Sus filas entran en vigor en sus fechas, sin desplegar código: al momento en esta instancia y en ≤ 5 min en las demás (RNF-027).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), PlatformWrite)
            .AcceptIdempotencyKey()
            .Produces<RegulatoryParameterSetSummary>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        platform.MapGet("/statutory-holidays", ListHolidaysAsync).WithName("StatutoryHolidays_List")
            .WithSummary("Días de descanso obligatorio del art. 74 vigentes en un año, con las jornadas electorales")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), PlatformRead)
            .Produces<StatutoryHolidayPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        platform.MapPost("/statutory-holidays", CreateAsync).WithName("StatutoryHolidays_Create")
            .WithSummary("Crear una versión del catálogo con días de descanso (borrador, con la misma doble aprobación)")
            .WithDescription("Igual que crear una versión del catálogo: un set de días (por ejemplo, las jornadas electorales locales de un año) que entra en vigor con dos aprobaciones y su publicación. De cada año, clave y entidad cuentan los días de la versión publicada al último.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), PlatformWrite)
            .RequireIdempotencyKey()
            .Produces<RegulatoryParameterSetDetail>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapGroup("/api/v1").WithTags("API-Admin-Policies")
            .MapGet("/legal-parameters", ListLegalParametersAsync).WithName("LegalParameters_List")
            .WithSummary("Parámetros legales vigentes en una fecha (solo lectura para el tenant)")
            .WithDescription("Valores del catálogo normativo con su nivel (F fijo, M mínimo mejorable, S STPS pendiente, I informativo), su fundamento y la versión de la que vienen. Sin fecha, hoy en la zona de referencia.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.LegalParameterView), TenantRead)
            .Produces<LegalParameterPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListRegulatoryParameterSetsQuery(), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> GetAsync(Guid setId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetRegulatoryParameterSetQuery(setId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(RegulatoryParameterSetDraft draft, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateRegulatoryParameterSetCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(static detail => TypedResults.Created($"/api/v1/platform/regulatory-parameter-sets/{detail.Set.Id}", detail));
    }

    private static async Task<IResult> ApproveAsync(Guid setId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new ApproveRegulatoryParameterSetCommand(Person(user), setId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> PublishAsync(Guid setId, ClaimsPrincipal user, IDispatcher dispatcher, LegalCatalog catalog, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new PublishRegulatoryParameterSetCommand(Person(user), setId), cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            // After the commit of the command (Send returns once its transaction ends): a reload of this instance can no longer read the catalogue without
            // the publication, and a load in flight is not kept (its generation is older).
            catalog.Invalidate();
        }

        return result.ToHttpResult();
    }

    private static async Task<IResult> ListHolidaysAsync(int? year, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListStatutoryHolidaysQuery(year), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> ListLegalParametersAsync(string? date, string? key, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListLegalParametersQuery(date, key), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
