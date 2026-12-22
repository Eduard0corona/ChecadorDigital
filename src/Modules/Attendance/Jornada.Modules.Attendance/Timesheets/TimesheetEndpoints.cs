using System.Security.Claims;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Attendance.Workdays;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// The answers of the worker to their weekly summary (07 API-Timesheets, "EMP", <c>Timesheet.RespondOwn</c>; BLK-F1-028 part 28e-1): "Estoy de acuerdo"
/// (<c>POST /api/v1/me/timesheets/{timesheetId}/acknowledge</c>) and the objection by days, which opens one case for HR (<c>/object</c>, D29). Both take an
/// <c>Idempotency-Key</c>. The reads of the summary (<c>GET /me/timesheets</c> and its detail) come in part 28e-2.
/// </summary>
internal static class TimesheetEndpoints
{
    // RF-COR-009: the answer of the worker to the weekly summary (its screen, UX-024, comes in part 28g-1). SEC-002 and SEC-003: of its tenant only, and a
    // version of another tenant or another worker is a 404; SEC-028 and SEC-029: the matrix decides who answers, and the worker is the one of the session.
    private static readonly ContractExtensions AnswerContract = new(["RF-COR-009"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private const string Errors =
        "Un resumen que no es tuyo, de otra empresa o que no existe da 404. Si la versión ya fue reemplazada por una nueva, o el contentSha256 no es el "
        + "de la versión, 409 TimesheetContentMismatch: consulta la vigente. Si ya la respondiste, o su plazo de 5 días naturales venció (aunque el "
        + "sistema todavía no la haya marcado NoResponse), 422 InvalidStateTransition: nunca hay aceptación tácita (D14). Si otro cambio del resumen de esa "
        + "semana estaba en curso, 409 TimesheetBusy sin escribir nada. La respuesta queda como evidencia de esa versión exacta: quién, cuándo por el reloj "
        + "del servidor, el hash que viste y el compromiso de la IP, encadenada en tu ledger como TimesheetAcknowledged. Pide Idempotency-Key: reenviar la "
        + "misma llave con el mismo cuerpo devuelve la misma respuesta; con otro cuerpo, 422 IdempotencyKeyReused.";

    public static IEndpointRouteBuilder MapTimesheetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var timesheets = endpoints.MapGroup(WorkdayEndpoints.Prefix).WithTags("API-Timesheets");
        timesheets.MapPost("/me/timesheets/{timesheetId:guid}/acknowledge", AcknowledgeAsync).WithName("Timesheets_Acknowledge")
            .WithSummary("\"Estoy de acuerdo\" con una versión de tu resumen semanal (Pending → Acknowledged)")
            .WithDescription(
                "Confirmas la versión de tu resumen semanal que viste, con su contentSha256 (RN-188). Responde el id y el estado Acknowledged. " + Errors)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetRespondOwn), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<TimesheetAcknowledgement>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        timesheets.MapPost("/me/timesheets/{timesheetId:guid}/object", ObjectAsync).WithName("Timesheets_Object")
            .WithSummary("Objetar días de una versión de tu resumen semanal (Pending → Objected, un caso para RH)")
            .WithDescription(
                "Objetas uno o más días de la versión que viste, con su contentSha256: days lleva de 1 a 7 elementos, cada uno con su date (aaaa-mm-dd) de "
                + "la semana del resumen; una fecha repetida cuenta una vez. Abre un solo caso para RH con todos los días objetados (D29), que RH resuelve "
                + "proponiéndote correcciones o cerrándolo con una explicación; la objeción no crea correcciones. Responde el id, el estado Objected, el "
                + "objectionCaseId y objectedDays. Por ahora cada día lleva solo su fecha: reasonCode, comment y punchId esperan su catálogo y el almacén "
                + "de notas, y un día que los manda da 400 como cualquier miembro que el cuerpo no conoce. Una fecha de otra semana da 400. " + Errors)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetRespondOwn), AnswerContract)
            .RequireIdempotencyKey()
            .Produces<TimesheetObjection>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static async Task<IResult> AcknowledgeAsync(
        Guid timesheetId, TimesheetAcknowledgementRequest request, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var command = new AcknowledgeTimesheetCommand(WorkdayEndpoints.Person(user), timesheetId, request.ContentSha256);
        return (await dispatcher.Send(command, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ObjectAsync(
        Guid timesheetId, TimesheetObjectionRequest request, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var command = new ObjectTimesheetCommand(WorkdayEndpoints.Person(user), timesheetId, request.ContentSha256, request.Days);
        return (await dispatcher.Send(command, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }
}
