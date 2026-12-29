using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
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
/// one of them with the document shown and its <c>contentSha256</c> (<c>GET /api/v1/me/timesheets/{timesheetId}</c>), with <c>Timesheet.View</c>. And the
/// reads of HR (part 28f-1): the progress of conformity of a week (<c>GET /api/v1/timesheets</c>, <c>Timesheet.View</c> in the current scope, D63) and the
/// cases of objection (<c>GET /api/v1/timesheet-objection-cases</c> and its detail, <c>Timesheet.Manage</c>). And the transitions of a case by HR (part
/// 28f-1b-2): take it (<c>POST …/{caseId}/assign</c>) and close it (<c>POST …/{caseId}/resolve</c>), with <c>Timesheet.Manage</c> and an
/// <c>Idempotency-Key</c>.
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

    // RF-COR-009 and RF-REP-010: the progress of conformity of a week, with the counts of MET-046 (D54 DD-4). SEC-002 and SEC-003: of its tenant only, and a
    // work site of another tenant is a 404; SEC-028 and SEC-029: the matrix decides who reads it and the backend bounds it to the current scope (D63).
    private static readonly ContractExtensions ProgressContract = new(["RF-COR-009", "RF-REP-010"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-COR-009 (CA2, adapted to D29): the cases of objection HR resolves. SEC-002 and SEC-003: of its tenant only, and a case of another tenant or out of
    // the scope is a 404; SEC-028 and SEC-029: HR and the administration of the matrix, within their scope.
    private static readonly ContractExtensions CaseContract = new(["RF-COR-009"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-COR-009 (CA2, adapted to D29): HR takes and closes the case an objection opened. SEC-002 and SEC-003: of its tenant only, and a case of another
    // tenant or out of the scope (today or on the dates of its week, D63) is a 404; SEC-028 and SEC-029: HR and the administration of the matrix, within
    // their scope, never over their own objection.
    private static readonly ContractExtensions TransitionContract = new(["RF-COR-009"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    private const string TransitionErrors =
        "Un caso de un trabajador fuera de tu alcance (hoy o en las fechas de su semana), de otra empresa o que no existe da 404. Nadie actúa sobre el caso "
        + "de su propia objeción: 403 ConflictOfInterest. Una transición que el estado del caso no permite da 409 InvalidStateTransition, y si otro cambio "
        + "del resumen o del caso de esa semana estaba en curso, 409 TimesheetBusy sin escribir nada. Cada transición queda como un evento que no se borra, "
        + "con quién y cuándo por el reloj del servidor. Pide Idempotency-Key: reenviar la misma llave con el mismo cuerpo devuelve la misma respuesta; con "
        + "otro cuerpo, 422 IdempotencyKeyReused.";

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
        timesheets.MapGet("/timesheets", ProgressAsync).WithName("Timesheets_Progress")
            .WithSummary("El avance de conformidad de una semana: conteos y la última versión de cada trabajador a tu alcance")
            .WithDescription(
                "Para la semana de weekStart (aaaa-mm-dd, obligatorio: el primer día de la semana de los resúmenes), los trabajadores que alcanzas hoy "
                + "con Timesheet.View y también en alguna fecha de esa semana (D63: el jefe nuevo desde la semana del traslado, el anterior ninguna; RH, "
                + "nómina y auditoría su alcance), y con workSiteId solo los adscritos hoy a ese "
                + "centro (uno que no existe da 404). counts trae los conteos de MET-046 sobre la última versión de cada uno: issued, pending, "
                + "acknowledged, objected, noResponse, closed (respondidos o vencidos, el denominador de los porcentajes), acknowledgedAnyVersion "
                + "(alguna versión de la semana confirmada) y objectedDates; los porcentajes los calcula quien los muestra. items trae, en páginas con "
                + "cursor (limit de 1 a 200, 50 por omisión) y por id del trabajador, la última versión de cada uno con su trabajador, su número, su "
                + "estado, su entrega, su plazo y el caso de objeción que abrió. Una versión Pending con el plazo vencido cuenta y se muestra como "
                + "NoResponse aunque el sistema aún no la marque: nunca se da por aceptada (D14). status filtra los items por uno o varios estados; los "
                + "conteos no cambian con él. Un parámetro inválido, o un cursor de una consulta con otros filtros, da 400 ValidationFailed. "
                + Quota)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetView), ProgressContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<TimesheetProgress>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        timesheets.MapGet("/timesheet-objection-cases", ListCasesAsync).WithName("TimesheetObjectionCases_List")
            .WithSummary("Los casos de objeción del resumen semanal a tu alcance, del más reciente al más antiguo")
            .WithDescription(
                "Los casos que abrieron las objeciones de los trabajadores que alcanzas hoy con Timesheet.Manage y en alguna fecha de la semana del caso "
                + "(D29, D63), del abierto más reciente al más "
                + "antiguo, en páginas con cursor (limit de 1 a 200, 50 por omisión). status filtra por uno o varios estados (Open, InProgress, "
                + "Resolved). Cada uno con su versión, su trabajador, su semana, las fechas objetadas, su estado, quién de RH lo tomó, cuándo se abrió y, "
                + "cerrado, cuándo y cómo. Un parámetro inválido, o un cursor de una consulta con otros filtros, da 400 ValidationFailed. "
                + Quota)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetManage), CaseContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<ObjectionCasePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        timesheets.MapGet("/timesheet-objection-cases/{caseId:guid}", GetCaseAsync).WithName("TimesheetObjectionCases_Get")
            .WithSummary("Un caso de objeción del resumen semanal, con la versión que objeta y sus transiciones")
            .WithDescription(
                "El caso (D29) con lo mismo que la lista y la versión objetada como está ahora: su número, su estado (Superseded si un cambio de la "
                + "semana emitió otra), el contentSha256 que el trabajador objetó y la versión que la reemplazó. history son las transiciones más recientes de RH "
                + "(hasta 100, siempre con el cierre), de la más antigua a la más reciente; historyComplete es false si se omitieron anteriores: qué "
                + "pasó, el estado anterior y el nuevo, cuándo, el nombre de quien actuó (solo si su membresía está activa o suspendida; si no, null: "
                + "«Identidad no disponible») y, en un cierre con explicación, su estado "
                + "(Available con el texto, Suppressed si la retención lo borró, Missing si falta: una inconsistencia). La apertura sale de la objeción "
                + "(openedAt). El caso y sus transiciones se leen en una misma instantánea. Un caso de un trabajador fuera de tu alcance, de otra empresa o que no existe da 404. "
                + Quota)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetManage), CaseContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<ObjectionCaseDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        timesheets.MapPost("/timesheet-objection-cases/{caseId:guid}/assign", AssignCaseAsync).WithName("TimesheetObjectionCases_Assign")
            .WithSummary("Tomar un caso de objeción del resumen semanal (Open o InProgress → InProgress)")
            .WithDescription(
                "Te asignas el caso (D29, RN-188): queda InProgress contigo como responsable. Un caso que ya tomó otra persona de RH se reasigna igual, "
                + "y un caso cerrado no cambia. Sin cuerpo. Responde el caso, su evento, el estado anterior y el nuevo, y cuándo. " + TransitionErrors)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetManage), TransitionContract)
            .RequireIdempotencyKey()
            .Produces<ObjectionCaseTransition>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        timesheets.MapPost("/timesheet-objection-cases/{caseId:guid}/resolve", ResolveCaseAsync).WithName("TimesheetObjectionCases_Resolve")
            .WithSummary("Cerrar un caso de objeción del resumen semanal (InProgress → Resolved)")
            .WithDescription(
                "Cierras un caso que ya se tomó (D29, RN-188). resolutionCode es NoChangeNeeded, con explanation (de 1 a 1,000 caracteres, obligatoria) "
                + "cuando el registro no necesita cambios, o CorrectionsResolved cuando las correcciones ligadas al caso quedaron resueltas y al menos una "
                + "cambió el registro (sin explanation). Por ahora ninguna corrección se liga a un caso (POST /corrections aún no acepta objectionCaseId), "
                + "así que CorrectionsResolved da 409 InvalidStateTransition. La explicación queda aparte, como texto que el trabajador recibe en su "
                + "acceso a sus datos, y el cierre la referencia. Un cuerpo fuera de forma da 400 ValidationFailed. Responde el caso, su evento, el "
                + "estado anterior y el nuevo, cuándo y el código. " + TransitionErrors)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetManage), TransitionContract)
            .RequireIdempotencyKey()
            .Produces<ObjectionCaseTransition>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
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

    private static async Task<IResult> ProgressAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? weekStart,
        string[]? status,
        Guid? workSiteId,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.TimesheetView, cancellationToken).ConfigureAwait(false);
        var query = new ListTimesheetProgressQuery(scope, weekStart, status ?? [], workSiteId, limit, cursor);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ListCasesAsync(
        ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, string[]? status, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.TimesheetManage, cancellationToken).ConfigureAwait(false);
        var query = new ListObjectionCasesQuery(scope, status ?? [], limit, cursor);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> GetCaseAsync(
        Guid caseId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.TimesheetManage, cancellationToken).ConfigureAwait(false);
        var query = new GetObjectionCaseQuery(scope, caseId);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> AssignCaseAsync(
        Guid caseId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.TimesheetManage, cancellationToken).ConfigureAwait(false);
        var command = new AssignObjectionCaseCommand(WorkdayEndpoints.Person(user), scope, caseId);
        return (await dispatcher.Send(command, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ResolveCaseAsync(
        Guid caseId, ObjectionCaseResolutionRequest request, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.TimesheetManage, cancellationToken).ConfigureAwait(false);
        var command = new ResolveObjectionCaseCommand(WorkdayEndpoints.Person(user), scope, caseId, request.ResolutionCode, request.Explanation);
        return (await dispatcher.Send(command, cancellationToken).ConfigureAwait(false)).ToHttpResult();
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
