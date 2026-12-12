using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Reports;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>
/// The boards of today (07: <c>GET /dashboards/today</c> of API-Reports, "Tablero del día (presencia, retardos, faltantes, en revisión; MET-005, REP-003)",
/// BLK-F1-032 part 32c-1; and <c>GET /team/today</c> of API-Team, "Mi equipo hoy" (UX-050), part 32c-2; MGR, HR, ADM; RF-REP-001, RNF-011). The roles of
/// 07 are exactly those of <c>Team.View</c> (S9: <c>Report.View</c> would also open them to payroll, the auditor and the executive viewer). Both are polled
/// every 30 seconds: never stored by a cache on the way (<c>no-store</c>), a 304 to the tag of the previous answer, and the quota of 07 §1.7 (<c>reports</c>
/// of the tenant for the board, <c>read</c> of the person for the team). The CSV of the list (<c>GET /team/today/export</c>, 04 REP-003, part 32e-2) is
/// of <c>Team.Export</c>: those roles without the read of support, after a recent authentication and with an audit entry.
/// </summary>
internal static class DashboardEndpoints
{
    /// <summary>The header of a conditional read (RFC 9110 §13.1.2).</summary>
    internal const string IfNoneMatchHeader = "If-None-Match";

    // RF-REP-001: the board of the day, within reach (CA2); RF-REP-011: the scope applied in the server (CA1). SEC-002 and SEC-003: of its tenant only, and
    // a work site or a department of another tenant is a 404; SEC-028 and SEC-029: the matrix decides who reads it, the backend applies the scope.
    private static readonly ContractExtensions TodayContract = new(["RF-REP-001", "RF-REP-011"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-REP-001: the list of today by urgency, within reach (CA2), and the shift of 22:00 on its date (CA1); RF-REP-011: the scope applied in the server.
    // SEC-002: of its tenant only; SEC-028 and SEC-029: the matrix decides who reads it, the backend applies the scope.
    private static readonly ContractExtensions TeamTodayContract = new(["RF-REP-001", "RF-REP-011"], ["SEC-002", "SEC-028", "SEC-029"], []);

    // RF-REP-001 and RF-REP-012: the CSV of the list of today (04 REP-003, "CSV de la lista"), within reach; SEC-002: of its tenant only; SEC-028 and
    // SEC-029: the matrix decides who exports (Team.Export), the backend applies the scope; SEC-054: a recent authentication and an audit entry each time.
    private static readonly ContractExtensions TeamTodayExportContract =
        new(["RF-REP-001", "RF-REP-011", "RF-REP-012"], ["SEC-002", "SEC-028", "SEC-029", "SEC-054"], []);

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

        endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Team")
            .MapGet("/team/today", TeamTodayAsync).WithName("Team_Today")
            .WithSummary("Mi equipo hoy: quién está, quién no ha registrado y quién está en revisión, por urgencia")
            .WithDescription(
                "Contadores (MET-005, met/v1) y lista de las personas de tu alcance con día de asistencia en la fecha, ordenada por urgencia: sin "
                + "registrar, por llegar, trabajando, en pausa, salió y no programado; dentro de cada estado, por hora de entrada. Cada persona trae su "
                + "nombre, iniciales, estado, primera entrada, hora de entrada, modalidad, banderas (UnderReview, MissingPunch, WithoutAgreement) y el "
                + "bloque local con las horas HH:mm en la zona de su centro. scope=direct (tu equipo directo) o scope=chain (tu cadena) limitan la lista "
                + "a tu equipo dentro de tu alcance; shift=HH:mm, a un turno por su hora de entrada (shifts lista los turnos de la fecha), y entonces "
                + "scheduled son todos los programados del turno; date=aaaa-mm-dd admite hoy o ayer (el turno de 22:00 después de medianoche); sin date, "
                + "hoy es la fecha de cada trabajador en la zona de su centro. La lista va en páginas de hasta 200 (limit, 200 sin él; nextCursor da la "
                + "siguiente) y los contadores son de todo el alcance. late, lateNotified, absentJustified, traveling y alerts son null mientras no exista "
                + "su fuente: no disponible, nunca 0. Se calcula cada 30 segundos a lo más (asOf dice cuándo); con If-None-Match y el ETag de la "
                + "respuesta anterior, 304 si nada cambió. Cache-Control: no-store. Cuota read de la persona: 600 lecturas por minuto; más allá, 429 "
                + "RateLimited con Retry-After.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TeamView), TeamTodayContract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .NoStore()
            .Produces<TeamTodayView>()
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Team")
            .MapGet("/team/today/export", TeamTodayExportAsync).WithName("Team_TodayExport")
            .WithSummary("Exporta la lista de Mi equipo hoy a CSV (UTF-8 con BOM): todas las personas, por urgencia, con los mismos filtros")
            .WithDescription(
                "La lista de GET /team/today con los mismos parámetros scope, shift y date (sin limit ni cursor: van todas las personas, en el orden de "
                + "urgencia), en un CSV UTF-8 con BOM y fin de línea CR LF que una hoja de cálculo en es-MX abre con sus acentos (REP-003, CSV de la "
                + "lista). Una línea por persona: id del trabajador, nombre, estado (Sin registrar, Por llegar, Trabajando, En pausa, Salió, No "
                + "programado hoy), entrada y entrada programada en HH:mm de la zona de su centro, la zona, modalidad y las banderas en revisión, "
                + "marcaje faltante y sin convenio (Sí/No); los contadores no van. separator=comma|semicolon|tab (comma sin él). Más de 10,000 personas "
                + "da 422 ReportTooLarge. Exportan el jefe (su equipo), RH y el administrador (Team.Export); el soporte no. Requiere autenticación "
                + "reciente (401 ReauthenticationRequired). Cada exportación queda en la bitácora con su fecha, sus filtros, sus líneas y el SHA-256 "
                + "del archivo. Cache-Control: no-store. Cuota reports del tenant.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.TeamExport), TeamTodayExportContract)
            .RequireRecentAuthentication()
            .RequireRateLimiting(RateLimitPolicies.Reports)
            .NoStore()
            .Produces<Stream>(StatusCodes.Status200OK, "text/csv")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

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

    private static async Task<IResult> TeamTodayAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? scope,
        string? shift,
        string? date,
        int? limit,
        string? cursor,
        [FromHeader(Name = IfNoneMatchHeader)] string? ifNoneMatch,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var reach = await scopes.ResolveAsync(user, Permissions.TeamView, cancellationToken).ConfigureAwait(false);
        var query = new GetTeamTodayQuery(Person(user), reach, scope, shift, date, limit, cursor);
        var result = await dispatcher.Query(query, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(team =>
        {
            var tag = TeamToday.Tag(team);
            http.Response.Headers.ETag = tag;
            return TodayBoard.Matches(ifNoneMatch, tag) ? Results.StatusCode(StatusCodes.Status304NotModified) : TypedResults.Ok(team);
        });
    }

    private static async Task<IResult> TeamTodayExportAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string? scope,
        string? shift,
        string? date,
        string? separator,
        CancellationToken cancellationToken)
    {
        var user = http.User;
        var reach = await scopes.ResolveAsync(user, Permissions.TeamExport, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new ExportTeamTodayCommand(Person(user), reach, scope, shift, date, separator), cancellationToken)
            .ConfigureAwait(false);
        return result.ToHttpResult(static file => TypedResults.File(file.Content, ReportExports.CsvContentType, file.FileName));
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint of a person ran without the subject of the caller.");
}
