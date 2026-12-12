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

namespace Jornada.Modules.Organization.Geofences;

/// <summary>
/// API-Geofences, their administration (07: <c>/work-sites/{workSiteId}/geofences</c> and <c>/geofences/{geofenceId}</c>, "HR, ADM (reauth)", K / E;
/// RF-ADM-004, BLK-F1-010 part 10b-1). They are read with <c>Geofence.View</c> and written with <c>Geofence.Manage</c>, a recent authentication and the
/// scope of the author over the work site. A change of shape is a new version, never an edit of the old one (RF-ADM-004 CA2). The simulation
/// (<c>POST /geofences/evaluate</c>, part 10b-2) evaluates a point as a punch would be.
/// </summary>
internal static class GeofenceEndpoints
{
    private static readonly ContractExtensions GeofenceRead = new(["RF-ADM-004"], ["SEC-028", "SEC-029"], ["HR", "ADM", "AUD", "DEV", "SUP"]);
    private static readonly ContractExtensions GeofenceWrite = new(["RF-ADM-004"], ["SEC-024", "SEC-028", "SEC-029", "SEC-045"], ["HR", "ADM"]);
    private static readonly ContractExtensions GeofenceSimulate = new(["RF-ADM-004"], ["SEC-028", "SEC-029"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapGeofenceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Geofences");

        group.MapGet("/work-sites/{workSiteId:guid}/geofences", ListAsync).WithName("Geofences_List")
            .WithSummary("Geocercas de un centro de trabajo y su versión vigente, por nombre")
            .WithDescription("Un centro que no existe es 404. Una geocerca desactivada no tiene versión vigente; su historial sigue en /geofences/{id}/versions.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.GeofenceView), GeofenceRead)
            .Produces<GeofencePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/work-sites/{workSiteId:guid}/geofences", CreateAsync).WithName("Geofences_Create")
            .WithSummary("Nueva geocerca de un centro de trabajo: un círculo o un polígono GeoJSON")
            .WithDescription(
                "Un centro puede tener varias (edificio, estacionamiento), con nombres distintos entre las activas. El círculo lleva centro y radio de 50 a "
                + "2,000 m; el polígono, un anillo simple de 3 a 50 vértices dentro de México. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.GeofenceManage), GeofenceWrite)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<GeofenceView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPut("/geofences/{geofenceId:guid}", UpdateAsync).WithName("Geofences_Update")
            .WithSummary("Nueva versión de una geocerca (la anterior se conserva para los marcajes históricos)")
            .WithDescription(
                "La versión vigente se cierra en este momento y la nueva empieza a contar: un marcaje ya evaluado conserva la versión con la que se "
                + "evaluó. Si solo cambia el nombre, no hay versión nueva. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.GeofenceManage), GeofenceWrite)
            .RequireRecentAuthentication()
            .RequireIfMatch()
            .Produces<GeofenceView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/geofences/{geofenceId:guid}/deactivate", DeactivateAsync).WithName("Geofences_Deactivate")
            .WithSummary("Desactivar una geocerca (nunca se elimina)")
            .WithDescription("Su versión vigente se cierra en este momento; las versiones se conservan. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.GeofenceManage), GeofenceWrite)
            .RequireRecentAuthentication()
            .RequireIfMatch()
            .Produces<GeofenceView>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/geofences/{geofenceId:guid}/versions", VersionsAsync).WithName("Geofences_Versions")
            .WithSummary("Historial de versiones de una geocerca, la más reciente primero")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.GeofenceView), GeofenceRead)
            .Produces<GeofenceVersionPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/geofences/evaluate", EvaluateAsync).WithName("Geofences_Evaluate")
            .WithSummary("Simular un marcaje en un punto de un centro de trabajo (\"Dentro\" / \"Fuera, a 120 m del borde\")")
            .WithDescription(
                "Lo que RN-142 diría de un marcaje en ese punto con esa precisión, contra las versiones de las geocercas del centro vigentes en at (ahora "
                + "si falta), con max_accuracy_m y margin_m del centro o de la organización. distanceM es la distancia fuera del borde redondeada a 10 m, 0 "
                + "dentro. Solo calcula: no guarda nada, así que no pide Idempotency-Key ni una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.GeofenceManage), GeofenceSimulate)
            .Produces<GeofenceSimulationView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        Guid workSiteId, string? status, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListGeofencesQuery(workSiteId, status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        Guid workSiteId,
        GeofenceDraft draft,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.GeofenceManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateGeofenceCommand(Person(user), scope, workSiteId, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/geofences/{view.Id}", view)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid geofenceId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        GeofenceDraft draft,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.GeofenceManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateGeofenceCommand(Person(user), scope, geofenceId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> DeactivateAsync(
        Guid geofenceId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.GeofenceManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new DeactivateGeofenceCommand(Person(user), scope, geofenceId, ifMatch), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> VersionsAsync(
        Guid geofenceId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListGeofenceVersionsQuery(geofenceId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> EvaluateAsync(GeofenceSimulation simulation, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new EvaluateGeofencesQuery(simulation), cancellationToken).ConfigureAwait(false)).ToHttpResult();
}
