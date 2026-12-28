using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The reads of the calculated workday (BLK-F1-022 part 22a): the history of the worker (07 <c>GET /me/workdays?from=&amp;to=</c> of API-Me, "EMP";
/// RF-MAR-013, RN-031, UX-020) and the view of a worker for their manager and HR (07 <c>GET /employees/{employeeId}/workdays?from=&amp;to=</c> of API-Team,
/// "MGR, HR, ADM, PAY, AUD"; UX-055); and the detail of one day of each (<c>/{workdayDate}</c>, part 22a-2; RF-MAR-013, RF-COR-007, UX-021, UX-055).
/// </summary>
/// <remarks>
/// SUPUESTO: the matrix of 07 §2.3 has no permission of its own for them, so each takes the one of the punches it shows: <c>Punch.ViewOwn</c> (API-Me,
/// "historial propio", every person but the kiosk) for the own history, and <c>Punch.View</c> (API-Punches: the manager over their team, HR, the
/// administrator, payroll, the auditor and support) for the view of a worker, whose roles are exactly those of the row of 07 (support reads only by
/// grant). <c>Team.View</c> was not taken: it leaves payroll and the auditor out. The quota is <c>read</c> of the person (07 §1.7) and no cache on the way
/// keeps them (<c>no-store</c>): they hold the workdays of a person.
/// </remarks>
internal static class WorkdayEndpoints
{
    /// <summary>The prefix of the API (07 §1.1).</summary>
    internal const string Prefix = "/api/v1";

    // RF-MAR-013: the daily view of the history of the worker (punches, breaks, total, incidents, state). SEC-002: of its tenant only; SEC-028 and
    // SEC-029: the matrix decides who reads it, and the worker is the one of the session, never a parameter.
    private static readonly ContractExtensions MineContract = new(["RF-MAR-013"], ["SEC-002", "SEC-028", "SEC-029"], []);

    // SEC-002 and SEC-003: of its tenant only, and a worker of another tenant is a 404; SEC-028 and SEC-029: the matrix decides who reads it and the
    // backend applies the scope, by worker and by the structure of each date (D54 DD-1, D63).
    private static readonly ContractExtensions EmployeeContract = new([], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-MAR-013 and RF-COR-007: the day with its punches (original and in force), its corrections with who and when, and the notes of the worker.
    // SEC-002, SEC-028 and SEC-029 as the history.
    private static readonly ContractExtensions MyDayContract = new(["RF-MAR-013", "RF-COR-007"], ["SEC-002", "SEC-028", "SEC-029"], []);

    private const string DayShape =
        "workdays trae las jornadas calculadas de la fecha (aaaa-mm-dd, del 2000 al 2099) como las listas, por su lugar en la fecha. punches trae cada "
        + "marcaje de esas jornadas, también los invalidados, por su hora vigente: folio, canal, original (el valor registrado, que nunca cambia) e inForce "
        + "(el valor vigente con las correcciones aceptadas y resueltas), cada uno con su tipo, su hora (occurredAt en UTC y referenceTime en la zona de "
        + "referencia), timeEvidenceStatus e isEstimated (una hora que declaró una corrección es UnanchoredEstimate: nunca se muestra como certificada); "
        + "occurredAtSource y timeBound de la hora registrada, captureTime en la zona de captura, el estado vigente e isCorrected e isDisputed. "
        + "corrections trae las correcciones del día, por cuándo se propusieron: tipo, origen, estado, los marcajes que tocan, el valor propuesto, quién la "
        + "propuso y cuándo, y cada paso (steps) con su actor y su hora; sus textos (motivo, comentarios, justificación y evidencia) están en "
        + "GET /corrections/{correctionId}. annotations trae las notas del trabajador sobre esos marcajes (text en null si la retención la suprimió). "
        + "Una fecha sin jornada calculada a tu alcance da 404; una fecha inválida, 400 ValidationFailed. Cache-Control: no-store. Cuota read de la "
        + "persona: 600 lecturas por minuto; más allá, 429 RateLimited con Retry-After.";

    private const string Shape =
        "Cada jornada calculada de from a to (aaaa-mm-dd, obligatorios, del 2000 al 2099, en orden y 31 días a lo más), por fecha y luego por su lugar en "
        + "la fecha (ordinal 2 o más: doble turno), con su zona de referencia, el tipo de día, la modalidad y el tipo de jornada. segments trae cada tramo "
        + "con su entrada, su salida y sus pausas; cada marcaje con su valor vigente (occurredAt en UTC y referenceTime en la zona de la jornada), su "
        + "estado, timeEvidenceStatus e isEstimated (true si la hora no la observó el servidor: se muestra como estimada, nunca como certificada) e "
        + "isCorrected e isDisputed. Una salida faltante va en null y la jornada no estima horas por ella. totals trae los minutos (programados, brutos, "
        + "pausas computables y no computables, llegada anticipada excluida, efectivos, provisionales, en disputa, duración de las pausas sin clasificar y "
        + "nocturnos); unclassifiedBreakMinutes es la duración real cerrada de las pausas sin clasificar, no su aporte provisional a los efectivos, que ya "
        + "va dentro de provisionalMinutes y cuyo desglose está pendiente; "
        + "deductedBreaks, las pausas del horario descontadas sin marcarse; unclassifiedBreaks, las pausas marcadas sin tipo («pausa sin clasificar, "
        + "cálculo provisional»: ni se descuentan de los efectivos ni se acreditan como pausa de un tipo hasta que RH las clasifique), con su inicio y su "
        + "fin; pendingBreaks, las pausas del horario que esas pausas tocan, pendientes de clasificación (tipo, ventana y minutos esperados), que no se "
        + "descuentan ni dan alerta. unclassifiedBreaks, pendingBreaks y totals.unclassifiedBreakMinutes van en null en una jornada calculada antes de "
        + "conocerlas: desconocido, nunca cero. incidents, MissingPunch, OutOfSequence, BreakNotRecorded y BreakOverrun; flags, las banderas Open, "
        + "Incomplete, Provisional, Corrected, Disputed, PostClose, NoAgreement, Exempt y UnclassifiedBreakPending (la causa de Provisional por una pausa "
        + "sin clasificar) que tenga. Solo se listan las fechas con jornada calculada. "
        + "nextCursor es null. Un parámetro inválido da 400 ValidationFailed. Cache-Control: no-store. Cuota read de la persona: 600 lecturas por "
        + "minuto; más allá, 429 RateLimited con Retry-After.";

    public static IEndpointRouteBuilder MapWorkdayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(Prefix).WithTags("API-Me")
            .MapGet("/me/workdays", ListMineAsync).WithName("Me_ListWorkdays")
            .WithSummary("Tus jornadas calculadas por día: tramos, pausas, totales, incidencias y banderas")
            .WithDescription(
                "Tus jornadas: las de tu expediente en esta empresa; sin expediente vinculado, la lista viene vacía. " + Shape)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchViewOwn), MineContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<WorkdayPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        endpoints.MapGroup(Prefix).WithTags("API-Me")
            .MapGet("/me/workdays/{workdayDate}", GetMineAsync).WithName("Me_GetWorkday")
            .WithSummary("El detalle de un día tuyo: marcajes con su valor original y vigente, correcciones y notas")
            .WithDescription("Un día de tu expediente en esta empresa; sin expediente vinculado, 404. " + DayShape)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchViewOwn), MyDayContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<WorkdayDetail>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapGroup(Prefix).WithTags("API-Team")
            .MapGet("/employees/{employeeId:guid}/workdays", ListOfEmployeeAsync).WithName("Employees_ListWorkdays")
            .WithSummary("Jornadas calculadas de un trabajador a tu alcance (vista de jefe y RH)")
            .WithDescription(
                "Las jornadas de un trabajador que alcanzas, cada una vista con la estructura de su fecha: el jefe ve las de su equipo desde que el "
                + "trabajador llegó a él, y deja de ver las de quien se fue (D63); RH, el administrador, nómina y el auditor, según su alcance. Un "
                + "trabajador fuera de tu alcance, de otra empresa o que no existe da 404. " + Shape)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView), EmployeeContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<WorkdayPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapGroup(Prefix).WithTags("API-Team")
            .MapGet("/employees/{employeeId:guid}/workdays/{workdayDate}", GetOfEmployeeAsync).WithName("Employees_GetWorkday")
            .WithSummary("El detalle de un día de un trabajador a tu alcance (vista de jefe y RH)")
            .WithDescription(
                "Un día de un trabajador que alcanzas, con el alcance de la lista: solo las jornadas cuya fecha cae en tu alcance (el jefe, desde que el "
                + "trabajador llegó a su equipo y hasta que se fue, D63). Un trabajador fuera de tu alcance, de otra empresa o que no existe da 404, y "
                + "también una fecha fuera de tu alcance. " + DayShape)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView), EmployeeContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<WorkdayDetail>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<IResult> GetMineAsync(ClaimsPrincipal user, IDispatcher dispatcher, string workdayDate, CancellationToken cancellationToken)
    {
        var query = new GetMyWorkdayQuery(Person(user), workdayDate);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> GetOfEmployeeAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid employeeId,
        string workdayDate,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchView, cancellationToken).ConfigureAwait(false);
        var query = new GetEmployeeWorkdayQuery(scope, employeeId, workdayDate);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ListMineAsync(ClaimsPrincipal user, IDispatcher dispatcher, string? from, string? to, CancellationToken cancellationToken)
    {
        var query = new ListMyWorkdaysQuery(Person(user), from, to);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ListOfEmployeeAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        Guid employeeId,
        string? from,
        string? to,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PunchView, cancellationToken).ConfigureAwait(false);
        var query = new ListEmployeeWorkdaysQuery(scope, employeeId, from, to);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    /// <summary>The person of the session (its subject), never a parameter of the request.</summary>
    internal static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint of a person ran without the subject of the caller.");
}
