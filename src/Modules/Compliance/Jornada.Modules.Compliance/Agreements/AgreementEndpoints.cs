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

namespace Jornada.Modules.Compliance.Agreements;

/// <summary>
/// API-Admin-Policies, the agreement of the electronic record of each employer (07: <c>GET/POST /agreements</c>, <c>POST /{id}/versions</c>,
/// <c>POST /{id}/publish</c>, "ADM", K; RF-ADM-013, RN-189; BLK-F1-020 part 20d). All take <c>Agreement.Manage</c>, the permission of the administrator,
/// but the progress (<c>Agreement.View</c>, part 20d-2) and the acceptance that HR registers on paper, CCT or regulation
/// (<c>POST /employees/{employeeId}/agreement-acceptances</c>, <c>Agreement.RecordAcceptance</c>, part 20g).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 20d): the draft lives in the agreement (part 20b), so <c>POST /{id}/versions</c> saves the draft of the next version and
/// <c>POST /{id}/publish</c> turns it into the version in force. The changes carry <c>If-Match</c> besides the <c>Idempotency-Key</c> of 07: two
/// administrators editing the same draft must not overwrite each other, and what is published is the draft that was reviewed. <c>GET /{id}</c>,
/// <c>GET /{id}/versions/{versionId}</c> and <c>POST /{id}/retire</c> are not in 07: the editor of UX-097 reads the agreement and its versions, and the machine
/// of RN-189 lets the administrator withdraw the version in force.
/// </remarks>
internal static class AgreementEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions AgreementContract = new(["RF-ADM-013"], ["SEC-029", "SEC-045"], ["ADM"]);

    private static readonly ContractExtensions ProgressContract = new(["RF-ADM-013"], ["SEC-003", "SEC-029"], ["HR", "ADM", "AUD"]);

    // SEC-045: the registration is in the audit log, with the IP of HR kept for a year.
    private static readonly ContractExtensions AcceptanceContract = new(["RF-ADM-013"], ["SEC-003", "SEC-029", "SEC-045"], ["HR", "ADM"]);

    public static IEndpointRouteBuilder MapAgreementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/agreements", ListAsync).WithName("Agreements_List")
            .WithSummary("Los convenios de registro electrónico de las razones sociales")
            .WithDescription("Por título, con la versión vigente de cada uno. Con employerId, solo el de esa razón social.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .Produces<AgreementPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/agreements", CreateAsync).WithName("Agreements_Create")
            .WithSummary("Crear el convenio de una razón social")
            .WithDescription(
                "Una razón social tiene un solo convenio (409 DuplicateAgreement). draftMarkdown es el primer borrador, opcional: Markdown con las secciones "
                + "obligatorias (## Título {#clave}) y las variables del convenio ({razon_social}).")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<AgreementView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/agreements/{agreementId:guid}", GetAsync).WithName("Agreements_Get")
            .WithSummary("Un convenio con su borrador y sus versiones")
            .WithDescription(
                "draftSections dice qué secciones obligatorias de NRM-015 tiene ya el borrador; variables, qué variables se pueden insertar y cuáles se "
                + "pueden llenar hoy al publicar. versions va de la más reciente a la más antigua, sin su texto.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .ReturnsEntityTag()
            .Produces<AgreementView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/agreements/{agreementId:guid}/versions/{versionId:guid}", GetVersionAsync).WithName("AgreementVersions_Get")
            .WithSummary("Una versión publicada del convenio con su texto exacto")
            .WithDescription("contentMarkdown es el texto con sus variables resueltas; contentSha256, su SHA-256, es la evidencia de lo que se acepta.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .Produces<AgreementVersionView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/agreements/{agreementId:guid}/versions", SaveDraftAsync).WithName("Agreements_SaveDraft")
            .WithSummary("Guardar el borrador de la siguiente versión del convenio")
            .WithDescription(
                "Reemplaza el título y el borrador guardados. Una variable que el convenio no tiene se rechaza al guardar; una que todavía no se puede llenar "
                + "se acepta, pero impide publicar.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<AgreementView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        group.MapPost("/agreements/{agreementId:guid}/publish", PublishAsync).WithName("Agreements_Publish")
            .WithSummary("Publicar el borrador como la versión vigente del convenio")
            .WithDescription(
                "Exige todas las secciones de NRM-015 (422 AgreementSectionsMissing) y solo variables que se pueden llenar (422 TemplateVariableUnavailable). "
                + "Las variables se resuelven una vez, al publicar, y el texto queda fijo con su SHA-256. La versión vigente pasa a Superseded. isSubstantial "
                + "es obligatorio desde la segunda versión: si es true, quienes aceptaron una versión anterior tendrán que aceptar esta; la primera siempre "
                + "es sustancial. Sin borrador, 409 InvalidStateTransition.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<AgreementView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        group.MapPost("/agreements/{agreementId:guid}/retire", RetireAsync).WithName("Agreements_Retire")
            .WithSummary("Retirar la versión vigente del convenio sin publicar otra")
            .WithDescription(
                "Nadie queda con algo por aceptar; las aceptaciones ya dadas siguen siendo la evidencia de los registros hechos con ellas. Sin versión "
                + "vigente, 409 InvalidStateTransition.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementManage), AgreementContract)
            .RequireIdempotencyKey()
            .RequireIfMatch()
            .Produces<AgreementView>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        group.MapGet("/agreements/{agreementId:guid}/acceptance-progress", ProgressAsync).WithName("Agreements_AcceptanceProgress")
            .WithSummary("El avance de la aceptación del convenio entre los trabajadores de su razón social")
            .WithDescription(
                "Los trabajadores con relación laboral vigente hoy en la razón social del convenio y a tu alcance (RH en su alcance, la administración y "
                + "el auditor), por número de empleado, cada uno con su estado: WithoutAgreement (nunca aceptó), Accepted, PendingReacceptance (aceptó una "
                + "versión anterior y tiene una sustancial pendiente) o Declined, con la versión que aceptó y la que tiene pendiente. totals cuenta a todos "
                + "los que alcanzas, sin el filtro status. El estado sigue a una publicación o a un retiro un momento después. Un convenio que no existe da "
                + "404; un cursor de otro convenio o con otro filtro, 400.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementView), ProgressContract)
            .Produces<AgreementProgress>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/employees/{employeeId:guid}/agreement-acceptances", RecordAcceptanceAsync).WithName("AgreementAcceptances_Record")
            .WithSummary("Registrar que un trabajador aceptó el convenio en papel, por el contrato colectivo o por el reglamento interior")
            .WithDescription(
                "RN-189: RH registra la versión que el trabajador tiene pendiente, con el canal (Paper, Cct o InternalRegulation) y la referencia de la "
                + "evidencia: la cláusula del contrato o del reglamento, o el papel firmado y dónde se archiva (el documento escaneado llegará con los "
                + "adjuntos). contentSha256 es el hash del texto de la versión que lleva el papel. Queda la misma evidencia que cuando el trabajador acepta: "
                + "quién registró, la hora confiable del servidor, el compromiso de la IP y el hash, encadenada en el registro del trabajador "
                + "(AgreementAccepted). La referencia se guarda con el acto y nunca entra a la cadena, ni como hash: es texto libre que puede nombrar a "
                + "alguien. Un trabajador que no existe o fuera de tu alcance, o una versión que no existe, da "
                + "404; sin relación laboral vigente con la razón social del convenio, una versión que no es la pendiente o nada pendiente, 409 "
                + "InvalidStateTransition; un hash que no es el de la versión, 409 AgreementContentMismatch. Pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementRecordAcceptance), AcceptanceContract)
            .RequireIdempotencyKey()
            .Produces<AgreementActView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> RecordAcceptanceAsync(
        Guid employeeId, AgreementAcceptanceDraft draft, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.AgreementRecordAcceptance, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new RecordAgreementAcceptanceCommand(Person(user), scope, employeeId, draft), cancellationToken).ConfigureAwait(false);
        // No Location: 07 has no route that reads one acceptance; the progress of the agreement shows the standing it leaves.
        return result.ToHttpResult(view => TypedResults.Created((string?)null, view));
    }

    private static async Task<IResult> ProgressAsync(
        Guid agreementId, string? status, int? limit, string? cursor, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.AgreementView, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new GetAgreementProgressQuery(agreementId, scope, status, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ListAsync(Guid? employerId, int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListAgreementsQuery(employerId, limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        CreateAgreementDraft draft, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new CreateAgreementCommand(Person(user), draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/agreements/{view.Id}", view)));
    }

    private static async Task<IResult> GetAsync(Guid agreementId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetAgreementQuery(agreementId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> GetVersionAsync(Guid agreementId, Guid versionId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetAgreementVersionQuery(agreementId, versionId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> SaveDraftAsync(
        Guid agreementId,
        AgreementDraftEdit edit,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new SaveAgreementDraftCommand(Person(user), agreementId, ifMatch, edit), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> PublishAsync(
        Guid agreementId,
        PublishAgreementDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new PublishAgreementCommand(Person(user), agreementId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> RetireAsync(
        Guid agreementId,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new RetireAgreementVersionCommand(Person(user), agreementId, ifMatch), cancellationToken).ConfigureAwait(false);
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
