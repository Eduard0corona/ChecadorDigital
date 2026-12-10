using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>The reports of 04 §4 that <c>GET /reports/{reportCode}</c> answers (BLK-F1-032 parts 32d-1 and 32d-2).</summary>
internal enum ReportKind
{
    /// <summary>
    /// REP-005 "Resumen de asistencia por periodo", alias <c>attendance</c> (MET-002, 003, 004, 058, 059), and its matrix REP-004 "Matriz de asistencia"
    /// (<c>attendance</c> with <c>view=matrix</c>; BLK-F1-032 part 32d-1b).
    /// </summary>
    Attendance,

    /// <summary>REP-010 "Horas trabajadas vs. programadas", alias <c>worked-vs-scheduled</c> (MET-017, 018, 020).</summary>
    WorkedVsScheduled,

    /// <summary>
    /// REP-019 "Cumplimiento del registro electrónico", alias <c>record-quality</c>, in the part the daily fact carries (MET-020, 041, 043 in part, 044,
    /// 045, 058 and 059) and with the work sites under the threshold of MET-045 highlighted with their list (RF-REP-010 CA1; BLK-F1-032 part 32d-2).
    /// </summary>
    RecordQuality,
}

/// <summary>The periods a report splits its dates into (07 <c>granularity</c>); <see cref="Whole"/> without one.</summary>
internal enum ReportGranularity
{
    /// <summary>The whole range, one period.</summary>
    Whole,

    /// <summary>Each date (<c>day</c>).</summary>
    Day,

    /// <summary>Each week, from the first day of the week of the catalogue (<c>week</c>, RN-006).</summary>
    Week,

    /// <summary>Each calendar month (<c>month</c>).</summary>
    Month,
}

/// <summary>The unit a report breaks its rows down by (07 <c>groupBy</c>); <see cref="None"/> for the whole scope.</summary>
internal enum ReportGroupBy
{
    /// <summary>The whole scope, one group.</summary>
    None,

    /// <summary>The employer of the date of each row.</summary>
    Employer,

    /// <summary>The work site of the date of each row.</summary>
    WorkSite,

    /// <summary>The department of the date of each row.</summary>
    Department,

    /// <summary>Each team the worker is in on the date (a worker in two teams counts in both).</summary>
    Team,

    /// <summary>The direct manager of the date of each row.</summary>
    Manager,

    /// <summary>Each worker.</summary>
    Employee,
}

/// <summary>
/// The vocabulary of <c>GET /reports/{reportCode}</c>: the codes and aliases of the reports, and the values of its parameters as 07 writes them. A value
/// outside them is a 400, never a default; the ones 07 names that have no source yet (<c>mode=asClosed</c>, <c>granularity=year|payPeriod</c>) are a 422.
/// </summary>
internal static class ReportCatalog
{
    /// <summary>The longest range of one report (S1: the fact is read and aggregated on the fly, without <c>rep.PeriodUnitFact</c>).</summary>
    public const int MaxDays = 92;

    /// <summary>
    /// The first date a report may ask for. SUPUESTO: the calendar of NodaTime ends in the years 1 and 9999, and a week or a month of a range near
    /// either end would leave it (500 instead of 400); no record of a tenant is that old or that far, so a report asks for dates of 2000–2099 only.
    /// </summary>
    public static readonly LocalDate MinDate = new(2000, 1, 1);

    /// <summary>The last date a report may ask for (<see cref="MinDate"/>).</summary>
    public static readonly LocalDate MaxDate = new(2099, 12, 31);

    private static readonly Role[] RecordQualityAudience = [Roles.HrGeneralist, Roles.TenantAdmin, Roles.Auditor, Roles.ExecutiveViewer];

    /// <summary>The most rows a report shows on screen (07: more → <c>422 ReportTooLarge</c>, RNF-011).</summary>
    public const int MaxRows = 10_000;

    /// <summary>The code of the attendance matrix (04 REP-004): <c>attendance</c> with <c>view=matrix</c>.</summary>
    public const string MatrixCode = "REP-004";

    /// <summary>The report of a code (<c>REP-005</c>) or an alias (<c>attendance</c>), with both; false for one that does not exist or is not built yet.</summary>
    public static bool TryFind(string? code, out ReportKind kind, out string reportCode, out string alias)
    {
        (var found, kind, reportCode, alias) = code switch
        {
            "attendance" or "REP-005" => (true, ReportKind.Attendance, "REP-005", "attendance"),
            MatrixCode => (true, ReportKind.Attendance, MatrixCode, "attendance"),
            "worked-vs-scheduled" or "REP-010" => (true, ReportKind.WorkedVsScheduled, "REP-010", "worked-vs-scheduled"),
            "record-quality" or "REP-019" => (true, ReportKind.RecordQuality, "REP-019", "record-quality"),
            _ => (false, default, string.Empty, string.Empty),
        };
        return found;
    }

    /// <summary>
    /// The roles a report is for when 04 §4 narrows it below the roles that hold <c>Report.View</c>, or null when it is for all of them. REP-019 is of
    /// "RH · Dir (agregado) · Aud": its highlights name the workers without an accepted agreement, so the manager, payroll, the worker and support never
    /// read it (a 404, as a report that does not exist: SEC-003). SUPUESTO: the <c>TenantAdmin</c> reads it as HR does (ADM holds every reach of HR in
    /// the matrix); the executive reaches no employee (aggregates, D40) and reads it empty until the aggregates exist. SUPUESTO: REP-005 and REP-010 keep
    /// every role of <c>Report.View</c> until the owner sets their audiences of 04 against the matrix (PREGUNTA ABIERTA of BLK-F1-032).
    /// </summary>
    public static IReadOnlyCollection<Role>? AudienceOf(ReportKind kind) => kind == ReportKind.RecordQuality ? RecordQualityAudience : null;

    /// <summary>The answer for a report that does not exist or that is not for the caller.</summary>
    public static Error Unknown() => Error.NotFound(ErrorCodes.NotFound, "No encontramos ese reporte.");

    /// <summary>
    /// <c>view</c>: nothing, <c>summary</c> or <c>matrix</c>, and whether the report of <paramref name="reportCode"/> (a code or alias that exists) is shown as
    /// the matrix REP-004. <paramref name="error"/> says why a view does not go with the report: the matrix is <c>REP-004</c>, or <c>attendance</c> with
    /// <c>view=matrix</c>; <c>REP-004</c> is never a summary.
    /// </summary>
    /// <returns>False for a value outside the vocabulary; <paramref name="error"/> is then null.</returns>
    public static bool TryParseView(string? view, string reportCode, out bool matrix, out string? error)
    {
        error = null;
        bool? asked = view switch
        {
            null or "" => null,
            "summary" => false,
            "matrix" => true,
            _ => default(bool?),
        };
        matrix = false;
        if (asked is null && view is not (null or ""))
        {
            return false;
        }

        (matrix, error) = (reportCode, asked) switch
        {
            (MatrixCode, false) => (false, "REP-004 es la matriz de asistencia; para el resumen usa REP-005 o attendance."),
            (MatrixCode, _) => (true, null),
            ("attendance", true) => (true, null),
            (_, true) => (false, "La vista de matriz es de la asistencia: usa REP-004, o attendance con view=matrix."),
            _ => (false, null),
        };
        return true;
    }

    /// <summary>A date <c>yyyy-MM-dd</c>.</summary>
    public static bool TryParseDate(string? text, out LocalDate date)
    {
        var result = text is null ? null : LocalDatePattern.Iso.Parse(text);
        date = result is { Success: true } ? result.Value : default;
        return result is { Success: true };
    }

    /// <summary>
    /// <c>granularity</c>: nothing (the whole range), <c>day</c>, <c>week</c> or <c>month</c>; <paramref name="later"/> for <c>year</c> and <c>payPeriod</c>,
    /// which wait for <c>rep.PeriodUnitFact</c> (BLK-F3-003) and the pay periods (BLK-F3-001).
    /// </summary>
    public static bool TryParseGranularity(string? text, out ReportGranularity granularity, out bool later)
    {
        later = text is "year" or "payPeriod";
        (var valid, granularity) = text switch
        {
            null or "" => (true, ReportGranularity.Whole),
            "day" => (true, ReportGranularity.Day),
            "week" => (true, ReportGranularity.Week),
            "month" => (true, ReportGranularity.Month),
            _ => (later, ReportGranularity.Whole),
        };
        return valid;
    }

    /// <summary><c>groupBy</c>: nothing, <c>employer</c>, <c>workSite</c>, <c>department</c>, <c>team</c>, <c>manager</c> or <c>employee</c>.</summary>
    public static bool TryParseGroupBy(string? text, out ReportGroupBy groupBy)
    {
        (var valid, groupBy) = text switch
        {
            null or "" => (true, ReportGroupBy.None),
            "employer" => (true, ReportGroupBy.Employer),
            "workSite" => (true, ReportGroupBy.WorkSite),
            "department" => (true, ReportGroupBy.Department),
            "team" => (true, ReportGroupBy.Team),
            "manager" => (true, ReportGroupBy.Manager),
            "employee" => (true, ReportGroupBy.Employee),
            _ => (false, ReportGroupBy.None),
        };
        return valid;
    }

    /// <summary><c>mode</c>: nothing or <c>current</c>; <paramref name="asClosed"/> for <c>asClosed</c>, which waits for the pay periods (S13).</summary>
    public static bool TryParseMode(string? text, out bool asClosed)
    {
        asClosed = text == "asClosed";
        return text is null or "" or "current" or "asClosed";
    }

    /// <summary><c>managerReach</c>: nothing or <c>direct</c> (the direct reports of the date), or <c>chain</c> (the chain under the manager today).</summary>
    public static bool TryParseManagerReach(string? text, out ManagerReach reach)
    {
        (var valid, reach) = text switch
        {
            null or "" or "direct" => (true, ManagerReach.DirectReports),
            "chain" => (true, ManagerReach.WholeChain),
            _ => (false, ManagerReach.DirectReports),
        };
        return valid;
    }

    /// <summary><c>workMode</c>: nothing, <c>onSite</c>, <c>remote</c> or <c>field</c> (the effective work mode of the date, RN-140).</summary>
    public static bool TryParseWorkMode(string? text, out WorkMode? mode)
    {
        (var valid, mode) = text switch
        {
            null or "" => (true, (WorkMode?)null),
            "onSite" => (true, WorkMode.OnSite),
            "remote" => (true, WorkMode.Remote),
            "field" => (true, WorkMode.Field),
            _ => (false, null),
        };
        return valid;
    }
}

/// <summary>The codes of the business rules of <c>GET /reports/{reportCode}</c> (422).</summary>
internal static class ReportErrors
{
    /// <summary>More than <see cref="ReportCatalog.MaxRows"/> rows (07 §1.6, RNF-011).</summary>
    public const string TooLarge = "ReportTooLarge";

    /// <summary>An option 07 names whose source does not exist yet (<c>mode=asClosed</c>, <c>granularity=year|payPeriod</c>, S13).</summary>
    public const string OptionNotAvailable = "ReportOptionNotAvailable";
}
