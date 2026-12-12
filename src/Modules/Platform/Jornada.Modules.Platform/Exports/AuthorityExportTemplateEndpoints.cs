using System.Security.Claims;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Platform.Exports;

/// <summary>
/// API-Platform, authority export templates (07: <c>GET/POST · /publish /platform/authority-export-templates</c>, PLA, K; RF-AUT-006, RN-242). As the
/// regulatory catalogue, until the realm of the platform (RF-PLT-006) arrives nobody holds <c>Platform.View</c> or <c>Platform.Manage</c>, so these
/// operations answer 403 to every caller and the tests reach them with fixed roles. <c>SUPUESTO</c>: 07 lists the list, the creation and the publication;
/// the detail with the definition (<c>GET /{templateId}</c>) is added so the console shows what it publishes.
/// </summary>
internal static class AuthorityExportTemplateEndpoints
{
    // SEC-028: the platform reaches no data of workers (a template has none); SEC-029: the matrix of permissions.
    private static readonly ContractExtensions PlatformRead = new(["RF-AUT-006"], ["SEC-028", "SEC-029"], ["PLA", "SUP"]);
    private static readonly ContractExtensions PlatformWrite = new(["RF-AUT-006"], ["SEC-028", "SEC-029"], ["PLA"]);

    public static IEndpointRouteBuilder MapAuthorityExportTemplateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var platform = endpoints.MapGroup("/api/v1/platform/authority-export-templates").WithTags("API-Platform");
        platform.MapGet(string.Empty, ListAsync).WithName("AuthorityExportTemplates_List")
            .WithSummary("Versiones de las plantillas de exportación para la autoridad, en todos sus estados")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), PlatformRead)
            .Produces<AuthorityExportTemplatePage>();
        platform.MapGet("/{templateId:guid}", GetAsync).WithName("AuthorityExportTemplates_Get")
            .WithSummary("Una versión de una plantilla con su definición")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), PlatformRead)
            .Produces<AuthorityExportTemplateDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        platform.MapPost(string.Empty, CreateAsync).WithName("AuthorityExportTemplates_Create")
            .WithSummary("Crear una versión de una plantilla como borrador")
            .WithDescription("La definición se valida al guardar: cada problema con su ruta. La versión es la siguiente de su código; una versión no cambia, y una corrección es otra versión (RN-242).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), PlatformWrite)
            .RequireIdempotencyKey()
            .Produces<AuthorityExportTemplateDetail>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        platform.MapPost("/{templateId:guid}/publish", PublishAsync).WithName("AuthorityExportTemplates_Publish")
            .WithSummary("Publicar un borrador de una plantilla")
            .WithDescription("Se ofrece a los tenants en los días de su vigencia sin desplegar código (RF-AUT-006 CA1). Su versión del catálogo ya debe estar publicada (RN-243), y su vigencia no comparte días con otra versión publicada de su código.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), PlatformWrite)
            .AcceptIdempotencyKey()
            .Produces<AuthorityExportTemplateSummary>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListAuthorityExportTemplatesQuery(), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> GetAsync(Guid templateId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetAuthorityExportTemplateQuery(templateId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(AuthorityExportTemplateDraft draft, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateAuthorityExportTemplateCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(static detail => TypedResults.Created($"/api/v1/platform/authority-export-templates/{detail.Template.Id}", detail));
    }

    private static async Task<IResult> PublishAsync(Guid templateId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new PublishAuthorityExportTemplateCommand(Person(user), templateId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
