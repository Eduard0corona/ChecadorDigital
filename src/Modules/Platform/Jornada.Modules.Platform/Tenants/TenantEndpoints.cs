using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Platform.Tenants;

/// <summary>
/// API-Platform, tenants (07: <c>/platform/tenants</c>; RF-PLT-001 assisted onboarding, the list and the detail of RF-PLT-006). SUPUESTO: the realm of
/// the platform (RF-PLT-006) arrives with BLK-F3-007; until then nobody holds <c>Platform.View</c> or <c>Platform.Manage</c> (a tenant never assigns a
/// role of the platform), so these operations answer 403 to every caller and the tests reach them with fixed roles, as the regulatory catalogue does.
/// The plan, the usage and the aggregated health of each tenant arrive with their blocks (BLK-F3-007, BLK-F3-008).
/// </summary>
internal static class TenantEndpoints
{
    // SEC-028: a tenant as the platform sees it carries no data of workers; SEC-029: the matrix of permissions. x-rf stays empty: the onboarding fulfils
    // no acceptance criterion of RF-PLT-001 yet (CA1 needs the first TenantAdmin entering the wizard; CA2 the trial of the self-service sign-up).
    private static readonly ContractExtensions Read = new([], ["SEC-028", "SEC-029"], ["PLA", "SUP"]);
    private static readonly ContractExtensions Write = new([], ["SEC-028", "SEC-029"], ["PLA"]);

    public static IEndpointRouteBuilder MapTenantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var platform = endpoints.MapGroup("/api/v1/platform").WithTags("API-Platform");
        platform.MapGet("/tenants", ListAsync).WithName("Tenants_List")
            .WithSummary("Tenants por nombre comercial, con su estado (sin datos de trabajadores)")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), Read)
            .Produces<TenantPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        platform.MapGet("/tenants/{tenantId:guid}", GetAsync).WithName("Tenants_Get")
            .WithSummary("Un tenant")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformView), Read)
            .Produces<TenantView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        platform.MapPost("/tenants", CreateAsync).WithName("Tenants_Create")
            .WithSummary("Alta asistida de un tenant")
            .WithDescription(
                "El superadmin crea el tenant de un cliente con contrato (RF-PLT-001): activo, sin prueba, con sus datos en Mexico Central (D12), un código " +
                "corto libre y el nombre de su KEK en Key Vault, que crea el runbook del alta. Su primer TenantAdmin llega con la activación de BLK-F1-009.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PlatformManage), Write)
            .RequireIdempotencyKey()
            .Produces<TenantView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListTenantsQuery(limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> GetAsync(Guid tenantId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetTenantQuery(tenantId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(TenantDraft draft, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateTenantCommand(draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(static tenant => TypedResults.Created($"/api/v1/platform/tenants/{tenant.Id}", tenant));
    }
}
