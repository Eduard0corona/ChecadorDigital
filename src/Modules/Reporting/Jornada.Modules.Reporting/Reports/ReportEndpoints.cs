using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The reports on screen (07 <c>GET /reports/{reportCode}</c> of API-Reports; MGR (T), HR, ADM, PAY, AUD; EXE (G); RF-REP-003…011; BLK-F1-032 parts
/// 32d-1, 32d-2 and 32d-1b): attendance (REP-005) and its matrix (REP-004), worked against scheduled (REP-010) and the quality of the register
/// (REP-019). <c>Report.View</c> decides who reads them and its scope what they see, applied in the server on the structure of the date of each row
/// (RF-REP-011); a report whose audience of 04 §4 is narrower (REP-019, <see cref="ReportCatalog.AudienceOf"/>) is read only by the roles of it, with
/// their reach alone. Never stored by a cache on the way (<c>no-store</c>); the quota <c>reports</c> of the tenant (07 §1.7).
/// </summary>
internal static class ReportEndpoints
{
    // RF-REP-003: the attendance of a period with its totals, and its matrix of statuses with a legend and the totals of each worker (CA1, REP-004);
    // RF-REP-006: scheduled against worked (CA1 without the authorized part, DD-3) and the filter by work mode (CA2); RF-REP-010: the quality of the
    // register, with the work site under the threshold of the agreement highlighted with its list (CA1); RF-REP-011: the scope applied in the server
    // (CA1). SEC-002 and SEC-003: of its tenant only, an id of another tenant is a 404; SEC-028 and SEC-029: the matrix decides who reads it, the
    // backend applies the scope.
    private static readonly ContractExtensions ReportContract = new(
        ["RF-REP-003", "RF-REP-006", "RF-REP-010", "RF-REP-011"], ["SEC-002", "SEC-003", "SEC-028", "SEC-029"], []);

    // RF-REP-012 (CA2: the accents of a CSV in a spreadsheet in es-MX) and RF-REP-011 (the scope applied in the server); SEC-028 and SEC-029: the matrix
    // decides who exports (Report.Export: the roles of POST /exports/reports in 07), the backend applies the scope; SEC-054: a recent authentication and an
    // audit entry for each export.
    private static readonly ContractExtensions ExportContract = new(["RF-REP-011", "RF-REP-012"], ["SEC-002", "SEC-028", "SEC-029", "SEC-054"], []);

    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Reports")
            .MapGet("/reports/{reportCode}", GetAsync).WithName("Reports_Get")
            .WithSummary(
                "Reporte en pantalla: asistencia (REP-005) o su matriz (REP-004), trabajado contra programado (REP-010) o calidad del registro (REP-019) de tu alcance")
            .WithDescription(
                "reportCode es el código de 04 (REP-004, REP-005, REP-010, REP-019) o su alias (attendance, worked-vs-scheduled, record-quality); otro da "
                + "404. view=matrix (con attendance) o REP-004 da la matriz de asistencia: una fila por trabajador con una celda por fecha del rango, su "
                + "estado (Attended, Incomplete, UnderReview, WithoutRecord, Pending, Rest, Holiday, Remote, NoSchedule, Exempt o NotInForce, en el orden "
                + "de legend), si trabajó y sus banderas, cuántos días tiene de cada estado y sus métricas de asistencia; columns trae los programados, "
                + "presentes y sin registro de cada fecha. La matriz no lleva granularity (salvo day) ni groupBy (salvo employee), y view=matrix con otro "
                + "reporte, o view=summary con REP-004, da 400. from y to (aaaa-mm-dd) "
                + "son obligatorios y abarcan 92 días a lo más. granularity=day|week|month parte el periodo (la semana empieza el día del catálogo; el "
                + "primer y el último periodo se recortan al rango); sin ella, un solo periodo. groupBy=employer|workSite|department|team|manager|employee "
                + "agrupa por la unidad de la fecha de cada fila (por equipo, en cada equipo del trabajador ese día, o en el grupo sin equipo). Filtros: "
                + "employerId, workSiteId, departmentId (con sus subáreas), teamId, managerId con managerReach=direct|chain, employeeId y "
                + "workMode=onSite|remote|field, siempre contra la estructura de la fecha de cada fila; un id que no existe da 404. Ves las filas de los "
                + "trabajadores de tu alcance de hoy cuya unidad o jefe de esa fecha también está en tu alcance. Cada fila y los totales traen sus métricas "
                + "met/v1 con numerador, denominador y cuántos días provisionales (n_prov) y en disputa (n_disp) incluyen, y las banderas provisional, "
                + "corrected, disputed y noAgreement como número de días. Una métrica sin fuente es null (no disponible), nunca 0: las ausencias "
                + "autorizadas aún no se registran, así que un día programado sin marcaje es Sin registro, nunca Falta. record-quality trae MET-020, "
                + "MET-041, MET-043 (jornadas corregidas), MET-044, MET-045 al corte (la última fecha de cada periodo, u hoy en uno en curso), MET-058 y "
                + "MET-059, y en highlights los centros con menos de 95 % de convenio aceptado al corte de los totales, cada uno con sus trabajadores sin "
                + "convenio aceptado (hasta 200 entre todos); la exigibilidad de cada razón social aún no se evalúa (aviso EnforceabilityNotEvaluated). "
                + "record-quality es de RH, administración, auditoría y dirección (04 §4): para otro rol da 404 como un reporte que no existe, y se lee "
                + "solo con el alcance de esos roles (el equipo de un jefe que además es RH no cuenta). "
                + "mode=current; asClosed, year y "
                + "payPeriod dan 422 ReportOptionNotAvailable mientras no existan los periodos de nómina. Más de 10,000 filas da 422 ReportTooLarge. Las "
                + "filas van en páginas de hasta 200 (limit, 50 sin él; nextCursor da la siguiente). Cache-Control: no-store. Cuota reports del tenant: "
                + "120 lecturas por minuto; más allá, 429 RateLimited con Retry-After.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ReportView), ReportContract)
            .RequireRateLimiting(RateLimitPolicies.Reports)
            .NoStore()
            .Produces<ReportView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        endpoints.MapGroup(ExportEndpoints.Prefix).WithTags("API-Reports")
            .MapGet("/reports/{reportCode}/export", ExportAsync).WithName("Reports_Export")
            .WithSummary("Exporta un reporte en pantalla a CSV (UTF-8 con BOM), con los mismos filtros y hasta 10,000 líneas")
            .WithDescription(
                "El mismo reporte que GET /reports/{reportCode} con los mismos parámetros (salvo limit y cursor: van todas las filas), en un CSV UTF-8 con "
                + "BOM y fin de línea CR LF que una hoja de cálculo en es-MX abre con sus acentos. format=csv (xlsx y pdf dan 422 ReportOptionNotAvailable: "
                + "el XLSX se pide en segundo plano con POST /exports/reports); separator=comma|semicolon|tab (comma sin él). Un resumen trae una línea por "
                + "fila del reporte (grupo y periodo) y una última línea Total; la matriz (REP-004 o attendance con view=matrix) va en formato largo, una "
                + "línea por trabajador y fecha con su estado, su abreviatura y sus banderas. Más de 10,000 líneas da 422 ReportTooLarge. Exportan el jefe "
                + "(su equipo), RH, el administrador, nómina y el auditor (Report.Export, los roles de POST /exports/reports); el trabajador con solo sus "
                + "registros y la dirección con solo agregados no exportan (403). record-quality (REP-019) solo lo exportan RH, el administrador y el "
                + "auditor, con el alcance de esos roles (04 §4): para el jefe o nómina da 404 como un reporte que no existe. Requiere autenticación "
                + "reciente (401 ReauthenticationRequired). Cada exportación queda en la bitácora con sus filtros, sus líneas y el SHA-256 del archivo. "
                + "Cache-Control: no-store. Cuota reports del tenant.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.ReportExport), ExportContract)
            .RequireRecentAuthentication()
            .RequireRateLimiting(RateLimitPolicies.Reports)
            .NoStore()
            .Produces<Stream>(StatusCodes.Status200OK, "text/csv")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return endpoints;
    }

    private static async Task<IResult> ExportAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string reportCode,
        string? from,
        string? to,
        string? granularity,
        string? groupBy,
        string? mode,
        string? view,
        Guid? employerId,
        Guid? workSiteId,
        Guid? departmentId,
        Guid? teamId,
        Guid? managerId,
        string? managerReach,
        Guid? employeeId,
        string? workMode,
        string? format,
        string? separator,
        CancellationToken cancellationToken)
    {
        var scope = await ScopeForAsync(scopes, http.User, Permissions.ReportExport, reportCode, cancellationToken).ConfigureAwait(false);
        if (scope is null)
        {
            return ((Result<ReportFile>)ReportCatalog.Unknown()).ToHttpResult();
        }

        var report = new GetReportQuery(
            scope, reportCode, from, to, granularity, groupBy, mode, view, employerId, workSiteId, departmentId, teamId, managerId, managerReach, employeeId, workMode,
            Limit: null, Cursor: null);
        var result = await dispatcher.Send(new ExportReportCommand(report, format, separator), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(static file => TypedResults.File(file.Content, ReportExports.CsvContentType, file.FileName));
    }

    private static async Task<IResult> GetAsync(
        HttpContext http,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        string reportCode,
        string? from,
        string? to,
        string? granularity,
        string? groupBy,
        string? mode,
        string? view,
        Guid? employerId,
        Guid? workSiteId,
        Guid? departmentId,
        Guid? teamId,
        Guid? managerId,
        string? managerReach,
        Guid? employeeId,
        string? workMode,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var scope = await ScopeForAsync(scopes, http.User, Permissions.ReportView, reportCode, cancellationToken).ConfigureAwait(false);
        if (scope is null)
        {
            return ((Result<ReportView>)ReportCatalog.Unknown()).ToHttpResult();
        }

        var query = new GetReportQuery(
            scope, reportCode, from, to, granularity, groupBy, mode, view, employerId, workSiteId, departmentId, teamId, managerId, managerReach, employeeId, workMode,
            limit, cursor);
        return (await dispatcher.Query(query, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    /// <summary>
    /// The scope of the caller under <paramref name="permission"/> for a report: a report whose audience of 04 §4 is narrower than the permission
    /// (REP-019, <see cref="ReportCatalog.AudienceOf"/>) is read and exported with the reach of the roles of its audience only, and is null (a 404, as a
    /// report that does not exist) for anyone else. A code that does not exist goes on to the handler, which answers the same 404.
    /// </summary>
    internal static async ValueTask<EmployeeScope?> ScopeForAsync(
        IScopeResolver scopes, ClaimsPrincipal user, PermissionCode permission, string reportCode, CancellationToken cancellationToken) =>
        ReportCatalog.TryFind(reportCode, out var kind, out _, out _) && ReportCatalog.AudienceOf(kind) is { } audience
            ? await scopes.ResolveAmongAsync(user, permission, audience, cancellationToken).ConfigureAwait(false)
            : await scopes.ResolveAsync(user, permission, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The scope of <c>Report.Export</c> of the caller for the file of an exported report (BLK-F1-032 part 32i-1, D54): as <see cref="ScopeForAsync"/>, but
    /// null too when no role of the session holds the permission at all, so a file whose report holds nobody is not served to whoever lost it.
    /// </summary>
    internal static async ValueTask<EmployeeScope?> ExportScopeForAsync(
        IScopeResolver scopes, ClaimsPrincipal user, string reportCode, CancellationToken cancellationToken) =>
        await scopes.ResolveAmongAsync(
            user,
            Permissions.ReportExport,
            ReportCatalog.TryFind(reportCode, out var kind, out _, out _) && ReportCatalog.AudienceOf(kind) is { } audience
                ? audience
                : PermissionMatrix.RolesWith(Permissions.ReportExport),
            cancellationToken).ConfigureAwait(false);
}
