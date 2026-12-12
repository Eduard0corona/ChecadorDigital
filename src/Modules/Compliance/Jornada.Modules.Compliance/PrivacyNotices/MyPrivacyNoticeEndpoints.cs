using System.Globalization;
using System.Security.Claims;
using System.Text;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Compliance.Domain.Privacy;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Compliance.PrivacyNotices;

/// <summary>
/// API-Privacy, the privacy notice and the consents as the person sees them (07: <c>GET /me/privacy-notice</c>, <c>POST /me/privacy-notice/acknowledge</c>,
/// <c>GET /me/consents</c>, <c>POST /me/consents/{purpose}/grant</c> and <c>/revoke</c>, "EMP"; RF-ADM-014, PRV-005, PRV-006, PRV-007; BLK-F1-020 part
/// 20f-2). All take <c>Agreement.AcceptOwn</c>, the row of 07 §2.3 for API-Agreement and API-Privacy, which every person has over themselves.
/// </summary>
internal static class MyPrivacyNoticeEndpoints
{
    internal const string Prefix = "/api/v1";

    private const string MarkdownType = "text/markdown";

    private static readonly ContractExtensions ReadContract = new(["RF-ADM-014"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // SEC-045: the event is in the audit log, with the IP kept for a year.
    private static readonly ContractExtensions RecordContract = new(["RF-ADM-014"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029", "SEC-045"], []);

    public static IEndpointRouteBuilder MapMyPrivacyNoticeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Privacy");

        group.MapGet("/me/privacy-notice", GetAsync).WithName("MyPrivacyNotice_Get")
            .WithSummary("El aviso de privacidad de tu empresa y si debes verlo antes de registrar")
            .WithDescription(
                "El aviso de la razón social de tu relación laboral vigente hoy (la contratación más reciente si tienes varias): simplified es la versión "
                + "vigente del aviso simplificado con su texto exacto y su SHA-256; full, la del aviso integral, que se descarga con su ruta de documento; "
                + "dataContact, a quién acudir para ejercer tus derechos. mustAcknowledge dice si debes ver el simplificado antes de cualquier captura: nunca "
                + "viste uno, o hay una versión sustancial posterior a la última que viste. Sin aviso publicado, sus campos son null y no hay nada que ver. "
                + "Sin relación laboral vigente, 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), ReadContract)
            .Produces<MyPrivacyNoticeView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/me/privacy-notice/acknowledge", AcknowledgeAsync).WithName("MyPrivacyNotice_Acknowledge")
            .WithSummary("Registrar que viste el aviso de privacidad simplificado vigente")
            .WithDescription(
                "versionId y contentSha256 son los del aviso simplificado que viste con GET /me/privacy-notice. No es una aceptación: el registro de jornada "
                + "no se basa en tu consentimiento. Queda la evidencia: quién, la hora confiable del servidor y el hash del texto, encadenada en tu registro "
                + "(ConsentRecorded), y tu IP en la bitácora. Una versión que no es la vigente da 409 InvalidStateTransition; un hash que no es el de la versión, "
                + "409 PrivacyNoticeContentMismatch; una versión que no es del aviso de tu empresa, 404. Si ya habías visto esa versión, responde 200 con ese "
                + "registro y no registra nada. Pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), RecordContract)
            .RequireIdempotencyKey()
            .Produces<NoticeAcknowledgementView>()
            .Produces<NoticeAcknowledgementView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/me/privacy-notice/versions/{versionId:guid}/document", GetDocumentAsync).WithName("MyPrivacyNotice_GetDocument")
            .WithSummary("Descargar el texto exacto de una versión del aviso de privacidad")
            .WithDescription(
                "El texto en Markdown de una versión vigente del aviso de tu empresa (integral o simplificado), o de una que viste o sobre la que otorgaste o "
                + "revocaste un consentimiento: su SHA-256 es el contentSha256 de la versión, y va también en Repr-Digest. Cualquier otra versión da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), ReadContract)
            .Produces<string>(StatusCodes.Status200OK, MarkdownType)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/me/consents", GetConsentsAsync).WithName("MyConsents_Get")
            .WithSummary("Tus consentimientos y cuándo cambió cada uno")
            .WithDescription(
                "Location (ubicación informativa) y Communications (comunicaciones), separados y revocables: si están otorgados, cuándo los otorgaste o "
                + "revocaste por última vez y la versión del aviso integral a la que se refiere ese cambio, ante la razón social de tu relación vigente: lo que "
                + "otorgaste a otra razón social no cuenta para esta. Uno que nunca otorgaste no está otorgado. Sin relación laboral vigente, 404. La biometría "
                + "llega en la Fase 2.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), ReadContract)
            .Produces<MyConsentsView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/me/consents/{purpose}/grant", GrantAsync).WithName("MyConsents_Grant")
            .WithSummary("Otorgar un consentimiento")
            .WithDescription(
                "purpose es Location o Communications. versionId y contentSha256 son los del aviso integral vigente que leíste, el que dice para qué se usan "
                + "tus datos. Queda la evidencia encadenada en tu registro (ConsentRecorded) y tu IP en la bitácora. Si ya estaba otorgado, responde 200 con su "
                + "estado y no registra nada. Sin aviso integral publicado, 409 PrivacyNoticeNotPublished; otra versión, 409 InvalidStateTransition; otro hash, "
                + "409 PrivacyNoticeContentMismatch. Pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), RecordContract)
            .RequireIdempotencyKey()
            .Produces<MyConsentView>()
            .Produces<MyConsentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/me/consents/{purpose}/revoke", RevokeAsync).WithName("MyConsents_Revoke")
            .WithSummary("Revocar un consentimiento")
            .WithDescription(
                "purpose es Location o Communications. Revocar no pide cuerpo ni depende del aviso vigente: queda registrado contra la versión del "
                + "consentimiento que terminas, encadenado en tu registro, y tu IP en la bitácora. Si no estaba otorgado, responde 200 con su estado y no "
                + "registra nada. Pide Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), RecordContract)
            .RequireIdempotencyKey()
            .Produces<MyConsentView>()
            .Produces<MyConsentView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetMyPrivacyNoticeQuery(Person(user)), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> AcknowledgeAsync(
        NoticeReadingDraft? reading, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new AcknowledgePrivacyNoticeCommand(Person(user), reading), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(acknowledged => acknowledged.Created
            ? TypedResults.Created($"{Prefix}/me/privacy-notice", acknowledged.View)
            : TypedResults.Ok(acknowledged.View));
    }

    private static async Task<IResult> GetDocumentAsync(
        Guid versionId, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetMyPrivacyNoticeDocumentQuery(Person(user), versionId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(document =>
        {
            // RFC 9530: the digest of the representation is the SHA-256 of the text, the contentSha256 of the version.
            response.Headers["Repr-Digest"] = $"sha-256=:{Convert.ToBase64String(Convert.FromHexString(document.ContentSha256))}:";
            var name = document.Kind == nameof(PrivacyNoticeKind.Full) ? "aviso-de-privacidad-integral" : "aviso-de-privacidad-simplificado";
            response.Headers.ContentDisposition = string.Create(CultureInfo.InvariantCulture, $"attachment; filename=\"{name}-v{document.VersionNumber}.md\"");
            return TypedResults.Text(document.ContentMarkdown, MarkdownType, Encoding.UTF8);
        });
    }

    private static async Task<IResult> GetConsentsAsync(ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetMyConsentsQuery(Person(user)), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static Task<IResult> GrantAsync(
        string purpose, NoticeReadingDraft? reading, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        ChangeAsync(new ChangeConsentCommand(Person(user), purpose, ConsentAction.Granted, reading), dispatcher, cancellationToken);

    private static Task<IResult> RevokeAsync(string purpose, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        ChangeAsync(new ChangeConsentCommand(Person(user), purpose, ConsentAction.Revoked, Reading: null), dispatcher, cancellationToken);

    private static async Task<IResult> ChangeAsync(ChangeConsentCommand command, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(command, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(changed => changed.Created
            ? TypedResults.Created($"{Prefix}/me/consents", changed.View)
            : TypedResults.Ok(changed.View));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
