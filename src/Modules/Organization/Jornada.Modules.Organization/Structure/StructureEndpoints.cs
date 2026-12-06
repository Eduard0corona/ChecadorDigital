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

namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// API-Admin-Organization, the structure of BLK-F1-002 (07): <c>/employers</c>, <c>/employers/{employerId}/registrations</c> and <c>/work-sites</c>
/// (RF-ADM-002, RF-ADM-003), and <c>/departments</c> and <c>/teams</c> (RF-ADM-005, in <c>StructureEndpoints.Tree.cs</c>). Reading is
/// <c>Organization.View</c> for the whole tenant: the structure holds no data of workers, and human resources and auditors need it to place people
/// (SUPUESTO, also for the registrations, which 07 lists for ADM: the employment of BLK-F1-002 names one). An employer and its registrations are changed
/// with <c>Employer.Manage</c> (the administrator); a work site, a department or a team with <c>Organization.Manage</c>, bounded by the organizational
/// scope of the caller (07 §2.3, "ADM, HR (O)").
/// </summary>
internal static partial class StructureEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions EmployerRead = new(["RF-ADM-002"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions EmployerWrite = new(["RF-ADM-002"], ["SEC-029"], ["ADM"]);
    private static readonly ContractExtensions WorkSiteRead = new(["RF-ADM-003"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions WorkSiteWrite = new(["RF-ADM-003"], ["SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapStructureEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization");

        group.MapGet("/employers", ListEmployersAsync).WithName("Employers_List")
            .WithSummary("Razones sociales de la organización, por nombre")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), EmployerRead)
            .Produces<EmployerPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/employers", CreateEmployerAsync).WithName("Employers_Create")
            .WithSummary("Registrar una razón social (RFC con formato válido y único)")
            .WithDescription("El RFC de una persona moral lleva 12 caracteres y el de una persona física 13, con una fecha que exista (RF-ADM-002 CA1).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.EmployerManage), EmployerWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<EmployerView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/employers/{employerId:guid}", GetEmployerAsync).WithName("Employers_Get")
            .WithSummary("Una razón social")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), EmployerRead)
            .ReturnsEntityTag()
            .Produces<EmployerView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/employers/{employerId:guid}", UpdateEmployerAsync).WithName("Employers_Update")
            .WithSummary("Reemplazar los datos de una razón social")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.EmployerManage), EmployerWrite)
            .RequireIfMatch()
            .Produces<EmployerView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/employers/{employerId:guid}/deactivate", DeactivateEmployerAsync).WithName("Employers_Deactivate")
            .WithSummary("Desactivar una razón social (con historial no se elimina)")
            .WithDescription("Conserva sus datos y su historial; de una razón social inactiva no cuelga nada nuevo (RF-ADM-002 CA2). Desactivar una inactiva no cambia nada.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.EmployerManage), EmployerWrite)
            .AcceptIdempotencyKey()
            .RequireIfMatch()
            .Produces<EmployerView>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/employers/{employerId:guid}/registrations", ListRegistrationsAsync).WithName("EmployerRegistrations_List")
            .WithSummary("Registros patronales IMSS de una razón social")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), EmployerRead)
            .Produces<EmployerRegistrationPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employers/{employerId:guid}/registrations", CreateRegistrationAsync).WithName("EmployerRegistrations_Create")
            .WithSummary("Agregar un registro patronal IMSS a una razón social activa")
            .WithDescription("Si es de un centro de trabajo, la razón social debe operar en ese centro.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.EmployerManage), EmployerWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<EmployerRegistrationView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/employers/{employerId:guid}/registrations/{registrationId:guid}/deactivate", DeactivateRegistrationAsync)
            .WithName("EmployerRegistrations_Deactivate")
            .WithSummary("Desactivar un registro patronal (nunca se elimina)")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.EmployerManage), EmployerWrite)
            .AcceptIdempotencyKey()
            .Produces<EmployerRegistrationView>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/work-sites", ListWorkSitesAsync).WithName("WorkSites_List")
            .WithSummary("Centros de trabajo de la organización, por nombre")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), WorkSiteRead)
            .Produces<WorkSitePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/work-sites", CreateWorkSiteAsync).WithName("WorkSites_Create")
            .WithSummary("Registrar un centro de trabajo con las razones sociales que operan ahí")
            .WithDescription("Sin municipalityCode, el municipio es aquel donde caen la latitud y la longitud, si es de la entidad del domicilio (geocodificación local, sin servicios externos). Sin zona horaria se sugiere la del municipio o, sin él, la de la entidad del domicilio (un domicilio en Sonora da America/Hermosillo, RF-ADM-003 CA1; el municipio 08037, Juárez, da America/Ciudad_Juarez); RH puede cambiarla.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), WorkSiteWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<WorkSiteView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/work-sites/{workSiteId:guid}", GetWorkSiteAsync).WithName("WorkSites_Get")
            .WithSummary("Un centro de trabajo")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationView), WorkSiteRead)
            .ReturnsEntityTag()
            .Produces<WorkSiteView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/work-sites/{workSiteId:guid}", UpdateWorkSiteAsync).WithName("WorkSites_Update")
            .WithSummary("Reemplazar los datos de un centro de trabajo")
            .WithDescription("Las razones sociales que se agregan operan desde hoy y las que se quitan dejan de operar hoy, en la zona del centro.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), WorkSiteWrite)
            .RequireIfMatch()
            .Produces<WorkSiteView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/work-sites/{workSiteId:guid}/deactivate", DeactivateWorkSiteAsync).WithName("WorkSites_Deactivate")
            .WithSummary("Desactivar un centro de trabajo (con historial no se elimina)")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), WorkSiteWrite)
            .AcceptIdempotencyKey()
            .RequireIfMatch()
            .Produces<WorkSiteView>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        MapDepartmentsAndTeams(group);
        return endpoints;
    }

    private static async Task<IResult> ListEmployersAsync(string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListEmployersQuery(status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateEmployerAsync(
        EmployerDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateEmployerCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/employers/{view.Id}", view)));
    }

    private static async Task<IResult> GetEmployerAsync(Guid employerId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetEmployerQuery(employerId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateEmployerAsync(
        Guid employerId,
        EmployerDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new UpdateEmployerCommand(Person(user), employerId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> DeactivateEmployerAsync(
        Guid employerId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new DeactivateEmployerCommand(Person(user), employerId, ifMatch), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> ListRegistrationsAsync(
        Guid employerId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListEmployerRegistrationsQuery(employerId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateRegistrationAsync(
        Guid employerId, EmployerRegistrationDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateEmployerRegistrationCommand(Person(user), employerId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/employers/{employerId}/registrations/{view.Id}", view)));
    }

    private static async Task<IResult> DeactivateRegistrationAsync(
        Guid employerId, Guid registrationId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Send(new DeactivateEmployerRegistrationCommand(Person(user), employerId, registrationId), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();

    private static async Task<IResult> ListWorkSitesAsync(
        string? status, Guid? employerId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListWorkSitesQuery(status, employerId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateWorkSiteAsync(
        WorkSiteDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateWorkSiteCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/work-sites/{view.Id}", view)));
    }

    private static async Task<IResult> GetWorkSiteAsync(Guid workSiteId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetWorkSiteQuery(workSiteId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateWorkSiteAsync(
        Guid workSiteId,
        WorkSiteDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateWorkSiteCommand(Person(user), scope, workSiteId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> DeactivateWorkSiteAsync(
        Guid workSiteId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new DeactivateWorkSiteCommand(Person(user), scope, workSiteId, ifMatch), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    /// <summary>The response with the <c>ETag</c> of the resource it returns (07 §1.6).</summary>
    internal static IResult Tagged(HttpResponse response, string etag, IResult result)
    {
        response.Headers.ETag = etag;
        return result;
    }

    internal static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
