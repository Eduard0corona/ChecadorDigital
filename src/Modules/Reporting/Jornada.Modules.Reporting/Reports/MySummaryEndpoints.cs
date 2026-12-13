using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The summary of the worker (07 <c>GET /me/summary?granularity=week|month&amp;from=&amp;to=</c> of API-Me and its alias <c>GET /me/reports/summary</c> of
/// API-Reports, "EMP"; RF-MAR-013, UX-020; BLK-F1-027 part 27b-2): one handler, the same answer on both routes. The worker is the caller, never a
/// parameter; <c>Report.View</c> decides who reads it (its grant <c>S</c> is the worker's own records) and its scope must reach their record.
/// </summary>
/// <remarks>
/// SUPUESTO: the quota is <c>read</c> of the person (07 §1.7), not <c>reports</c> of the tenant: the summary reads one worker, and every worker of a tenant
/// opening their history must not use up the reports of the tenant. Never stored by a cache on the way (<c>no-store</c>): it holds the days of a person.
/// </remarks>
internal static class MySummaryEndpoints
{
    // RF-MAR-013: the history of the worker by week and by month (worked against scheduled). SEC-002: of its tenant only; SEC-028 and SEC-029: the matrix
    // decides who reads it, the backend applies the scope (the worker of the session, never another one).
    private static readonly ContractExtensions SummaryContract = new(["RF-MAR-013"], ["SEC-002", "SEC-028", "SEC-029"], []);

    private const string Description =
        "Tus jornadas de rep.DailyEmployeeFact de from a to (aaaa-mm-dd, obligatorios, del 2000 al 2099 y en orden), por semana (granularity=week, "
        + "31 días a lo más; la semana empieza el día del catálogo, lunes por omisión) o por mes (granularity=month, 12 meses a lo más). periods trae "
        + "cada semana o mes del rango en orden, el primero y el último recortados al rango, tengan días o no; totals, todo el rango. Cada periodo "
        + "cuenta los días por su fecha de jornada en la zona de tu centro. Las cifras son métricas met/v1 con numerador y cuántos días "
        + "provisionales (provisional) y en disputa (disputed) incluyen: días programados y trabajados, horas programadas y trabajadas (value en horas, "
        + "numerator en minutos) con su parte provisional y en disputa, differenceMinutes (trabajado menos programado: no son horas extra), días sin "
        + "registro (programados, con su evaluación cerrada y sin marcaje vigente: Sin registro, nunca Falta), en revisión, corregidos, en disputa e "
        + "incompletos. lates, notifiedLates, overtimeHours y authorizedAbsenceDays son null mientras no exista su fuente: no disponible, nunca 0; "
        + "notices trae la leyenda (AuthorizedAbsencesNotRecorded, AuthorizedOvertimeNotRecorded). Solo ves lo tuyo: tu expediente en esta empresa; "
        + "sin expediente vinculado, los periodos vienen sin días. Un parámetro inválido da 400 ValidationFailed. Cache-Control: no-store. Cuota read "
        + "de la persona: 600 lecturas por minuto; más allá, 429 RateLimited con Retry-After.";

    public static IEndpointRouteBuilder MapMySummaryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Me")
            .MapGet("/me/summary", GetAsync).WithName("Me_GetSummary")
            .WithSummary("Tu resumen por semana o por mes: trabajado contra programado, días sin registro, en revisión, corregidos, en disputa e incompletos")
            .WithDescription(Description)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ReportView), SummaryContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<MySummaryView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Reports")
            .MapGet("/me/reports/summary", GetAsync).WithName("Reports_GetMySummary")
            .WithSummary("Tu resumen propio por semana o por mes (alias de GET /me/summary, con la misma respuesta)")
            .WithDescription("Alias de GET /me/summary con los mismos parámetros y la misma respuesta. " + Description)
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ReportView), SummaryContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<MySummaryView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return endpoints;
    }

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? granularity,
        string? from,
        string? to,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.ReportView, cancellationToken).ConfigureAwait(false);
        var query = new GetMySummaryQuery(Person(user), scope, granularity, from, to);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint of a person ran without the subject of the caller.");
}
