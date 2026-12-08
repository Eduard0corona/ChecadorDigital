using System.Globalization;
using System.Security.Claims;
using System.Text;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Compliance.Agreements;

/// <summary>
/// API-Agreement, the agreement as the person answers it (07: <c>GET /me/agreement</c>, <c>POST /me/agreement/accept</c>, <c>POST /me/agreement/decline</c>,
/// <c>GET /me/agreement/versions/{versionId}/document</c>, "EMP"; RF-ADM-013, RN-168, RN-189, D15; BLK-F1-020 part 20f-1). All take
/// <c>Agreement.AcceptOwn</c>, which every person has over themselves (07 §2.3).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 20f-1): the document of a version is its exact text in Markdown (<c>text/markdown</c>), whose SHA-256 is the evidence of what was
/// accepted: downloading it reproduces the hash. The PDF of 07 and UX-003 comes in a later part, with QuestPDF (BLK-F1-020 note, "Descarga de lo aceptado").
/// </remarks>
internal static class MyAgreementEndpoints
{
    internal const string Prefix = "/api/v1";

    private const string MarkdownType = "text/markdown";

    private static readonly ContractExtensions ReadContract = new(["RF-ADM-013"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // SEC-045: the act is in the audit log, with the IP kept for a year.
    private static readonly ContractExtensions AnswerContract = new(["RF-ADM-013"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029", "SEC-045"], []);

    public static IEndpointRouteBuilder MapMyAgreementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Agreement");

        group.MapGet("/me/agreement", GetAsync).WithName("MyAgreement_Get")
            .WithSummary("Tu convenio de registro de jornada y lo que tienes pendiente de él")
            .WithDescription(
                "El convenio de la razón social de tu relación laboral vigente hoy (la contratación más reciente si tienes varias) y tu estado: "
                + "WithoutAgreement (nunca aceptaste una versión), Accepted, PendingReacceptance (aceptaste una versión anterior y hay una nueva sustancial) "
                + "o Declined (declinaste la versión pendiente; no bloquea tu registro). accepted es la última versión que aceptaste; pending, la que "
                + "tienes por responder, con su texto exacto y su SHA-256, que es lo que se acepta. Sin relación laboral vigente, 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), ReadContract)
            .Produces<MyAgreementView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/me/agreement/accept", AcceptAsync).WithName("MyAgreement_Accept")
            .WithSummary("Aceptar la versión pendiente de tu convenio")
            .WithDescription(
                "versionId y contentSha256 son los de la versión que leíste con GET /me/agreement. Queda la evidencia: quién, la hora confiable del "
                + "servidor, el compromiso de tu IP y el hash del texto, encadenada en tu registro (AgreementAccepted). Una versión que no es la pendiente, "
                + "o nada pendiente, da 409 InvalidStateTransition; un hash que no es el de la versión, 409 AgreementContentMismatch; una versión que no es "
                + "de tu convenio, 404. Pide Idempotency-Key: reenviar la misma llave devuelve la misma aceptación.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<AgreementActView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/me/agreement/decline", DeclineAsync).WithName("MyAgreement_Decline")
            .WithSummary("Declinar la versión pendiente de tu convenio")
            .WithDescription(
                "Declinar no bloquea tu registro de jornada (D15): tu empresa verá que está pendiente y puedes aceptarla después. Si habías aceptado una "
                + "versión anterior, tus registros siguen ligados a ella. Queda la misma evidencia que al aceptar. Declinar otra vez la misma versión, o "
                + "una que no es la pendiente, da 409 InvalidStateTransition; un hash que no es el de la versión, 409 AgreementContentMismatch. Pide "
                + "Idempotency-Key.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<AgreementActView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapGet("/me/agreement/versions/{versionId:guid}/document", GetDocumentAsync).WithName("MyAgreement_GetDocument")
            .WithSummary("Descargar el texto exacto de una versión de tu convenio")
            .WithDescription(
                "El texto en Markdown de una versión que aceptaste (de cualquiera de tus razones sociales y por cualquier canal) o de la que tienes "
                + "pendiente: su SHA-256 es el contentSha256 de la versión, y va también en Repr-Digest. Cualquier otra versión da 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.AgreementAcceptOwn), ReadContract)
            .Produces<string>(StatusCodes.Status200OK, MarkdownType)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetMyAgreementQuery(Person(user)), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static Task<IResult> AcceptAsync(AgreementAnswerDraft answer, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        AnswerAsync(AgreementAction.Accepted, answer, user, dispatcher, cancellationToken);

    private static Task<IResult> DeclineAsync(AgreementAnswerDraft answer, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        AnswerAsync(AgreementAction.Declined, answer, user, dispatcher, cancellationToken);

    private static async Task<IResult> AnswerAsync(
        AgreementAction action, AgreementAnswerDraft answer, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Send(new AnswerAgreementCommand(Person(user), action, answer), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(act => TypedResults.Created($"{Prefix}/me/agreement", act));
    }

    private static async Task<IResult> GetDocumentAsync(
        Guid versionId, ClaimsPrincipal user, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetMyAgreementDocumentQuery(Person(user), versionId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(document =>
        {
            // RFC 9530: the digest of the representation is the SHA-256 of the text, the contentSha256 of the version.
            response.Headers["Repr-Digest"] = $"sha-256=:{Convert.ToBase64String(Convert.FromHexString(document.ContentSha256))}:";
            response.Headers.ContentDisposition = string.Create(CultureInfo.InvariantCulture, $"attachment; filename=\"convenio-v{document.VersionNumber}.md\"");
            return TypedResults.Text(document.ContentMarkdown, MarkdownType, Encoding.UTF8);
        });
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
