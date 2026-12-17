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

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// API-Privacy-Admin, the legal hold (07: <c>GET · POST /legal-holds</c>, "ADM, HR (con permiso) — reauth", K; <c>POST /legal-holds/{id}/release</c>,
/// "Liberar con motivo", "ADM — reauth"; RF-AUT-008, D28; BLK-F1-033 part 33d). The holds are read with <c>Retention.View</c>, placed with
/// <c>LegalHold.Manage</c> (06 ENT-LegalHold) and released with <c>Retention.Manage</c>, the administrator's; every write asks for a recent
/// authentication and an <c>Idempotency-Key</c>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33d): 07 names only these three operations. A hold is not read alone (each item of the list carries its <c>etag</c>, which is
/// what the release needs), and its review (<c>POST /legal-holds/{id}/review</c>) stays a proposal to 07 (§6 of the note of BLK-F1-033) until the
/// documentation adds it. The release carries <c>If-Match</c>, as every transition of a resource of configuration, so the hold released is the one read.
/// </remarks>
internal static class LegalHoldEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions HoldRead = new(["RF-AUT-008"], ["SEC-028", "SEC-029"], ["HR", "ADM", "AUD"]);
    private static readonly ContractExtensions HoldPlace = new(["RF-AUT-008"], ["SEC-028", "SEC-029", "SEC-045"], ["HR", "ADM"]);
    private static readonly ContractExtensions HoldRelease = new(["RF-AUT-008"], ["SEC-028", "SEC-029", "SEC-045"], ["ADM"]);

    public static IEndpointRouteBuilder MapLegalHoldEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Privacy-Admin");

        group.MapGet("/legal-holds", ListAsync).WithName("LegalHolds_List")
            .WithSummary("Las retenciones legales, de la más reciente a la más antigua")
            .WithDescription(
                "Cada una con sus categorías, su periodo, su expediente, su motivo y, si se liberó, quién, cuándo y por qué. Con un alcance más estrecho "
                + "que la organización, solo las de los trabajadores, centros de trabajo y razones sociales que alcanzas. Con scopeId (y su scopeType), "
                + "solo las de ese sujeto; uno que no existe o que no alcanzas es 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RetentionView), HoldRead)
            .Produces<LegalHoldPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/legal-holds", PlaceAsync).WithName("LegalHolds_Create")
            .WithSummary("Colocar una retención legal sobre categorías de datos de un trabajador, un centro, una razón social o la organización")
            .WithDescription(
                "Mientras está activa, ningún proceso suprime los datos de esas categorías del sujeto en el periodo (D28): la supresión los omite y lo "
                + "registra. categories es obligatorio (al menos una, D56). Un centro o una razón social cubren a quien estuvo adscrito o empleado ahí "
                + "en los días del dato. El expediente y el motivo no van a la bitácora, solo su huella. Pide una autenticación reciente.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.LegalHoldManage), HoldPlace)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<LegalHoldView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/legal-holds/{legalHoldId:guid}/release", ReleaseAsync).WithName("LegalHolds_Release")
            .WithSummary("Liberar una retención legal, con motivo (nunca se elimina)")
            .WithDescription(
                "Desde ese momento la retención deja de congelar la supresión; lo que ya omitió no se suprime solo. Una retención liberada no se libera "
                + "otra vez (409 InvalidStateTransition). Pide una autenticación reciente y el If-Match de la retención leída.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.RetentionManage), HoldRelease)
            .RequireRecentAuthentication()
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<LegalHoldView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        string? status,
        string? scopeType,
        Guid? scopeId,
        int? limit,
        string? cursor,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.RetentionView, cancellationToken).ConfigureAwait(false);
        var query = new ListLegalHoldsQuery(scope, status, scopeType, scopeId, limit, cursor);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> PlaceAsync(
        PlaceLegalHoldDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.LegalHoldManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new PlaceLegalHoldCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/legal-holds?scopeType={view.ScopeType}&scopeId={view.ScopeId:D}", view)));
    }

    private static async Task<IResult> ReleaseAsync(
        Guid legalHoldId,
        ReleaseLegalHoldDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new ReleaseLegalHoldCommand(Person(user), legalHoldId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static IResult Tagged(HttpResponse response, string etag, IResult result)
    {
        response.Headers.ETag = etag;
        return result;
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
