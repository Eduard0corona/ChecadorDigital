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
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// The boards of API-Reports (07: <c>GET /dashboards/today</c>, "Tablero del día (presencia, retardos, faltantes, en revisión; MET-005, REP-003)", MGR, HR,
/// ADM; RF-REP-001, RNF-011; BLK-F1-032 part 32c-1). The roles of 07 are exactly those of <c>Team.View</c> (S9: <c>Report.View</c> would also open it to
/// payroll, the auditor and the executive viewer). The board is polled every 30 seconds: it is never stored by a cache on the way (<c>no-store</c>), it
/// answers 304 to the tag of the previous answer, and it counts against the quota <c>reports</c> of the tenant (07 §1.7).
/// </summary>
internal static class DashboardEndpoints
{
    /// <summary>The header of a conditional read (RFC 9110 §13.1.2).</summary>
    internal const string IfNoneMatchHeader = "If-None-Match";

    // RF-REP-001: the board of the day, within reach (CA2); RF-REP-011: the scope applied in the server (CA1). SEC-002 and SEC-003: of its tenant only, and
    // a work site or a department of another tenant is a 404; SEC-028 and SEC-029: the matrix decides who reads it, the backend applies the scope.
    private static readonly ContractExtensions TodayContract = new(["RF-REP-001", "RF-REP-011"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Reports");

        group.MapGet("/dashboards/today", TodayAsync).WithName("Dashboards_Today")
            .WithSummary("Tablero del día: programados, presentes, sin registrar, en revisión, faltantes y sin convenio de tu alcance")
            .WithDescription(
                "Contadores de personas de hoy (MET-005, met/v1) de los trabajadores de tu alcance que tienen día de asistencia hoy, cada uno en la fecha de "
                + "hoy de la zona de su centro. scheduled: programados cuya hora de entrada ya llegó; present (working + onBreak): trabajando o en pausa "
                + "ahora, programados o no; notRegistered: programados sin entrada pasada su hora y su tolerancia; remote; underReview: con marcajes de hoy "
                + "en revisión; missingPunches: con faltantes de hoy abiertos; withoutAgreement: sin convenio vigente; presenceRate: presentes entre los "
                + "programados. late, lateNotified, absentJustified, traveling, alerts y kiosksOffline son null mientras no exista su fuente: no "
                + "disponible, nunca 0. scope=direct (tu equipo directo) o scope=chain (tu cadena) limitan el tablero a tu equipo dentro de tu alcance; "
                + "workSiteId y departmentId, al centro o al área del día de cada trabajador (el área exacta, sin sus subáreas). Un centro o un área que "
                + "no existe da 404. Se calcula cada 30 segundos a lo más (asOf dice cuándo); con If-None-Match y el ETag de la respuesta anterior, 304 "
                + "si los contadores no cambiaron. Cache-Control: no-store. Cuota reports del tenant: 120 lecturas por minuto; más allá, 429 RateLimited "
                + "con Retry-After.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TeamView), TodayContract)
            .RequireRateLimiting(RateLimitPolicies.Reports)
            .NoStore()
            .Produces<TodayBoardView>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<IResult> TodayAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? scope,
        Guid? workSiteId,
        Guid? departmentId,
        [FromHeader(Name = IfNoneMatchHeader)] string? ifNoneMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var reach = await scopes.ResolveAsync(user, Permissions.TeamView, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Query(new GetTodayBoardQuery(Person(user), reach, scope, workSiteId, departmentId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(board =>
        {
            var tag = TodayBoard.Tag(board);
            http.Response.Headers.ETag = tag;
            return TodayBoard.Matches(ifNoneMatch, tag) ? Results.StatusCode(StatusCodes.Status304NotModified) : TypedResults.Ok(board);
        });
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint of a person ran without the subject of the caller.");
}
