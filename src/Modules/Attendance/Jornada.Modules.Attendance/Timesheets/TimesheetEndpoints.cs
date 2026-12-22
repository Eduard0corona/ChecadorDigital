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
/// <c>Idempotency-Key</c>. And its reads (part 28e-2): the versions of the summary of the worker (<c>GET /api/v1/me/timesheets?status=&amp;from=</c>) and
/// one of them with the document shown and its <c>contentSha256</c> (<c>GET /api/v1/me/timesheets/{timesheetId}</c>), with <c>Timesheet.View</c>.
/// </summary>
/// <remarks>
/// SUPUESTO: 07 gives the reads to "EMP". The matrix has no permission of its own for the reads of the worker, so they take <c>Timesheet.View</c>, which it
/// gives each worker over their own summaries (S), as <c>GET /me/corrections</c> takes <c>Correction.View</c>: whoever else holds it (the manager, HR,
/// payroll...) reads here only the summaries of their own employee record, and the summaries of others come with <c>GET /timesheets</c> (part 28f). The quota
/// is <c>read</c> of the person (07 §1.7) and no cache on the way keeps them (<c>no-store</c>): they hold the record of a person.
/// </remarks>
internal static class TimesheetEndpoints
{
    // RF-COR-009: the answer of the worker to the weekly summary (its screen, UX-024, comes in part 28g-1). SEC-002 and SEC-003: of its tenant only, and a
    // version of another tenant or another worker is a 404; SEC-028 and SEC-029: the matrix decides who answers, and the worker is the one of the session.
    private static readonly ContractExtensions AnswerContract = new(["RF-COR-009"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-COR-009: what the worker reads to answer (the version, its days and its hash; its screen, UX-024, comes in part 28g-1). SEC-002 and SEC-003: of its
    // tenant only, and a version of another tenant or another worker is a 404; SEC-028 and SEC-029: the matrix decides who reads, and the worker is the one of
    // the session, never a parameter.
    private static readonly ContractExtensions ReadContract = new(["RF-COR-009"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private const string Quota = "Cache-Control: no-store. Cuota read de la persona: 600 lecturas por minuto; más allá, 429 RateLimited con Retry-After.";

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
        timesheets.MapGet("/me/timesheets", ListMineAsync).WithName("Timesheets_ListMine")
            .WithSummary("Las versiones de tu resumen semanal, de la semana más reciente a la más antigua")
            .WithDescription(
                "Las versiones del resumen semanal de tu expediente en esta empresa, en páginas con cursor (limit de 1 a 200, 50 por omisión): de la "
                + "semana más reciente a la más antigua y, en cada semana, de la versión más nueva a la más vieja; también las reemplazadas (Superseded), "
                + "que quedan como evidencia de lo que viste. status filtra por uno o varios estados (status=Pending son las que esperan tu respuesta); "
                + "from (aaaa-mm-dd, del 2000 al 2099) deja las semanas que terminan ese día o después. Cada una con su semana, su número, su estado, "
                + "cuándo se entregó, su plazo para responder y la versión que la reemplazó; el contenido y su contentSha256 vienen en el detalle. Sin "
                + "expediente vinculado, la lista viene vacía. Un parámetro inválido, o un cursor de una lista con otros filtros, da 400 ValidationFailed. "
                + Quota)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetView), ReadContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<TimesheetPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        timesheets.MapGet("/me/timesheets/{timesheetId:guid}", GetMineAsync).WithName("Timesheets_GetMine")
            .WithSummary("Una versión de tu resumen semanal: sus días, su contentSha256, su versión y su plazo")
            .WithDescription(
                "La versión como la viste (RN-169): content es el documento que se generó, miembro por miembro (v, employeeId, weekStart, days con "
                + "cada fecha, sus jornadas con sus marcajes vigentes, minutos, banderas e incidencias y sus correcciones con su estado, version y "
                + "chainHead, la cabeza de tu cadena al generarla, o null), y contentSha256 es el SHA-256 de sus bytes canónicos (JCS) en base64url sin "
                + "relleno: el que mandas al responder. Una hora isEstimated nunca es certificada. responseDueAt es el último instante para responder "
                + "(5 días naturales desde la entrega, D37). answer trae la respuesta de la versión (Acknowledged u Objected con sus fechas, o "
                + "NoResponse si venció sin respuesta: nunca se da por aceptada, D14) y objectionCase el caso para RH que abrió tu objeción con su "
                + "estado; null sin ellos. Una versión reemplazada, respondida o vencida se lee igual, como evidencia. Un resumen que no es tuyo, de "
                + "otra empresa o que no existe da 404. "
                + Quota)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetView), ReadContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<TimesheetDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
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

    private static async Task<IResult> ListMineAsync(
        ClaimsPrincipal user, IDispatcher dispatcher, string[]? status, string? from, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var query = new ListMyTimesheetsQuery(WorkdayEndpoints.Person(user), status ?? [], from, limit, cursor);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> GetMineAsync(Guid timesheetId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var query = new GetMyTimesheetQuery(WorkdayEndpoints.Person(user), timesheetId);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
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
