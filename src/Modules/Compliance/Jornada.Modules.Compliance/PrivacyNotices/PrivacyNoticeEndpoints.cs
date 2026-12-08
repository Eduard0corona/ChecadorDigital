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

namespace Jornada.Modules.Compliance.PrivacyNotices;

/// <summary>
/// API-Admin-Policies, the privacy notice of each employer (07: <c>GET/POST /privacy-notices</c>, <c>POST /{id}/publish</c>, "ADM", K; RF-ADM-014, PRV-004,
/// PRV-007, PRV-036; BLK-F1-020 part 20e). All take <c>Agreement.Manage</c>, the permission of the administrator over the agreement and the notice (07 §2.3).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 20e): 07 names only the list, the creation and the publication. The editor of UX-097 also reads the notice and its versions
/// (<c>GET /{id}</c>, <c>GET /{id}/versions/{versionId}</c>) and saves the contact of the data and the drafts (<c>PUT /{id}</c>, with <c>If-Match</c>, as the
/// rows "GET/POST · PUT" of 07); the publication also carries <c>If-Match</c>, so what is published is the draft that was reviewed.
/// </remarks>
internal static class PrivacyNoticeEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions NoticeContract = new(["RF-ADM-014"], ["SEC-029", "SEC-045"], ["ADM"]);

    public static IEndpointRouteBuilder MapPrivacyNoticeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/privacy-notices", ListAsync).WithName("PrivacyNotices_List")
            .WithSummary("Los avisos de privacidad de las razones sociales")
            .WithDescription("En un orden estable (por id, el del cursor), con la versión vigente del aviso integral y del simplificado. Con employerId, solo el de esa razón social.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), NoticeContract)
            .Produces<PrivacyNoticePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/privacy-notices", CreateAsync).WithName("PrivacyNotices_Create")
            .WithSummary("Crear el aviso de privacidad de una razón social")
            .WithDescription(
                "Una razón social tiene un solo aviso (409 DuplicatePrivacyNotice). Un borrador que no se envía es el que genera el producto: el integral con "
                + "las seis secciones del art. 15 (## Título {#clave}) y el simplificado, con las variables del aviso donde va la configuración. dataContact "
                + "es la persona o el departamento de datos personales; sin él no se publica nada (PRV-036).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), NoticeContract)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<PrivacyNoticeView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/privacy-notices/{privacyNoticeId:guid}", GetAsync).WithName("PrivacyNotices_Get")
            .WithSummary("Un aviso de privacidad con su contacto de datos, sus borradores y sus versiones")
            .WithDescription(
                "fullDraftSections dice qué secciones del art. 15 tiene ya el borrador integral; variables, qué variables se pueden insertar y cuáles se "
                + "pueden llenar hoy al publicar. versions trae las de los dos tipos, de la más reciente a la más antigua, sin su texto.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), NoticeContract)
            .ReturnsEntityTag()
            .Produces<PrivacyNoticeView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/privacy-notices/{privacyNoticeId:guid}/versions/{versionId:guid}", GetVersionAsync).WithName("PrivacyNoticeVersions_Get")
            .WithSummary("Una versión publicada del aviso de privacidad con su texto exacto")
            .WithDescription("contentMarkdown es el texto con sus variables resueltas; contentSha256, su SHA-256, es la evidencia de lo que se mostró.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), NoticeContract)
            .Produces<PrivacyNoticeVersionView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/privacy-notices/{privacyNoticeId:guid}", SaveAsync).WithName("PrivacyNotices_Save")
            .WithSummary("Guardar el contacto de datos y los borradores del aviso de privacidad")
            .WithDescription(
                "Reemplaza el contacto de datos y los dos borradores guardados; null en un borrador lo quita. Una variable que el aviso no tiene se rechaza "
                + "al guardar; una que todavía no se puede llenar se acepta, pero impide publicar.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), NoticeContract)
            .RequireIfMatch()
            .Produces<PrivacyNoticeView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        group.MapPost("/privacy-notices/{privacyNoticeId:guid}/publish", PublishAsync).WithName("PrivacyNotices_Publish")
            .WithSummary("Publicar el borrador integral o el simplificado como su versión vigente")
            .WithDescription(
                "kind es Full o Simplified. Sin contacto de datos, 422 DataContactMissing (PRV-036). Solo con variables que se pueden llenar (422 "
                + "TemplateVariableUnavailable). El integral exige las seis secciones del art. 15 (422 PrivacyNoticeSectionsMissing). Las variables se "
                + "resuelven una vez, al publicar, y el texto queda fijo con su SHA-256. La versión vigente de ese tipo pasa a Superseded. isSubstantial es "
                + "obligatorio desde la segunda versión de cada tipo: si es true, quienes vieron una versión anterior la verán de nuevo antes de registrar; la "
                + "primera siempre es sustancial. Sin borrador de ese tipo, 409 InvalidStateTransition.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), NoticeContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<PrivacyNoticeView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(Guid? employerId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListPrivacyNoticesQuery(employerId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        CreatePrivacyNoticeDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreatePrivacyNoticeCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/privacy-notices/{view.Id}", view)));
    }

    private static async Task<IResult> GetAsync(Guid privacyNoticeId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetPrivacyNoticeQuery(privacyNoticeId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> GetVersionAsync(Guid privacyNoticeId, Guid versionId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetPrivacyNoticeVersionQuery(privacyNoticeId, versionId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> SaveAsync(
        Guid privacyNoticeId,
        PrivacyNoticeEdit edit,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new SavePrivacyNoticeCommand(Person(user), privacyNoticeId, ifMatch, edit), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> PublishAsync(
        Guid privacyNoticeId,
        PublishPrivacyNoticeDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new PublishPrivacyNoticeCommand(Person(user), privacyNoticeId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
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
