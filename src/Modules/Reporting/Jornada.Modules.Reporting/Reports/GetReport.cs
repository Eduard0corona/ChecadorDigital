using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>A report on screen (07 <c>GET /reports/{reportCode}?from=&amp;to=&amp;granularity=&amp;groupBy=&amp;mode=&amp;…</c>), its parameters as received.</summary>
/// <param name="Scope">The scope of <c>Report.View</c> of the caller.</param>
/// <param name="ReportCode">The code of 04 §4 or its alias.</param>
/// <param name="From">The first date, <c>yyyy-MM-dd</c>.</param>
/// <param name="To">The last date, <c>yyyy-MM-dd</c>.</param>
/// <param name="Granularity"><c>day</c>, <c>week</c>, <c>month</c> or nothing (the whole range).</param>
/// <param name="GroupBy"><c>employer</c>, <c>workSite</c>, <c>department</c>, <c>team</c>, <c>manager</c>, <c>employee</c> or nothing.</param>
/// <param name="Mode"><c>current</c> or nothing.</param>
/// <param name="View"><c>summary</c> (or nothing) or <c>matrix</c>: the attendance as the matrix of REP-004, a worker by row and a date by column.</param>
/// <param name="EmployerId">Only the rows of this employer.</param>
/// <param name="WorkSiteId">Only the rows of this work site.</param>
/// <param name="DepartmentId">Only the rows of this department and those under it.</param>
/// <param name="TeamId">Only the rows of the members of this team on their date.</param>
/// <param name="ManagerId">Only the rows whose manager of the date is this one (or under them, with <paramref name="ManagerReach"/>).</param>
/// <param name="ManagerReach"><c>direct</c> or <c>chain</c>, with <paramref name="ManagerId"/>.</param>
/// <param name="EmployeeId">Only the rows of this worker.</param>
/// <param name="WorkMode"><c>onSite</c>, <c>remote</c> or <c>field</c>.</param>
/// <param name="Limit">The size of the page, from 1 to 200 (50 without it).</param>
/// <param name="Cursor">The cursor of the next page given by the previous one.</param>
/// <param name="EveryRow">
/// Every row in one page, without a cursor: the export of the report (part 32e-1), never the API, whose page is at most 200 (<paramref name="Limit"/>).
/// </param>
internal sealed record GetReportQuery(
    EmployeeScope Scope,
    string ReportCode,
    string? From,
    string? To,
    string? Granularity,
    string? GroupBy,
    string? Mode,
    string? View,
    Guid? EmployerId,
    Guid? WorkSiteId,
    Guid? DepartmentId,
    Guid? TeamId,
    Guid? ManagerId,
    string? ManagerReach,
    Guid? EmployeeId,
    string? WorkMode,
    int? Limit,
    string? Cursor,
    bool EveryRow = false) : IQuery<ReportView>
{
    /// <summary>The parameters its cursor is bound to: all but the page.</summary>
    public string Filters => string.Join(
        '|',
        ReportCode,
        From,
        To,
        Granularity,
        GroupBy,
        Mode,
        View,
        Id(EmployerId),
        Id(WorkSiteId),
        Id(DepartmentId),
        Id(TeamId),
        Id(ManagerId),
        ManagerReach,
        Id(EmployeeId),
        WorkMode);

    private static string Id(Guid? id) => id?.ToString("N", CultureInfo.InvariantCulture) ?? "-";
}

/// <summary>
/// The shape of a report: the dates (both, in order, at most <see cref="ReportCatalog.MaxDays"/> days), the vocabularies of 07, the page and a cursor of
/// this query. Whether the report exists, and whether an option of 07 is available yet, are the handler's (404 and 422).
/// </summary>
internal sealed class GetReportValidator : IValidator<GetReportQuery>
{
    private const string OutOfCalendar = "Un reporte abarca fechas del 1 de enero de 2000 al 31 de diciembre de 2099.";

    public IReadOnlyList<Error> Validate(GetReportQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        var hasFrom = ReportCatalog.TryParseDate(instance.From, out var from);
        var hasTo = ReportCatalog.TryParseDate(instance.To, out var to);
        if (!hasFrom)
        {
            errors.Add(Invalid("from", "La fecha inicial es obligatoria y va en formato aaaa-mm-dd."));
        }
        else if (!InCalendar(from))
        {
            errors.Add(Invalid("from", OutOfCalendar));
            hasFrom = false;
        }

        if (!hasTo)
        {
            errors.Add(Invalid("to", "La fecha final es obligatoria y va en formato aaaa-mm-dd."));
        }
        else if (!InCalendar(to))
        {
            errors.Add(Invalid("to", OutOfCalendar));
        }
        else if (hasFrom && to < from)
        {
            errors.Add(Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }
        else if (hasFrom && Period.DaysBetween(from, to) >= ReportCatalog.MaxDays)
        {
            errors.Add(Invalid("to", "Un reporte en pantalla abarca 92 días a lo más; acorta el periodo."));
        }

        // The view goes with the report: a code that does not exist is the handler's 404, whatever the view.
        var matrix = false;
        if (ReportCatalog.TryFind(instance.ReportCode, out _, out var reportCode, out var alias))
        {
            var code = instance.ReportCode == alias ? alias : reportCode;
            if (!ReportCatalog.TryParseView(instance.View, code, out matrix, out var wrongView))
            {
                errors.Add(Invalid("view", "La vista es summary o matrix."));
            }
            else if (wrongView is not null)
            {
                errors.Add(Invalid("view", wrongView));
            }
        }
        else if (!ReportCatalog.TryParseView(instance.View, string.Empty, out _, out _))
        {
            errors.Add(Invalid("view", "La vista es summary o matrix."));
        }

        if (!ReportCatalog.TryParseGranularity(instance.Granularity, out _, out _))
        {
            errors.Add(Invalid("granularity", "La granularidad es day, week o month."));
        }
        else if (matrix && instance.Granularity is not (null or "" or "day"))
        {
            errors.Add(Invalid("granularity", "La matriz va por día: no lleva otra granularidad."));
        }

        if (!ReportCatalog.TryParseGroupBy(instance.GroupBy, out _))
        {
            errors.Add(Invalid("groupBy", "La agrupación es employer, workSite, department, team, manager o employee."));
        }
        else if (matrix && instance.GroupBy is not (null or "" or "employee"))
        {
            errors.Add(Invalid("groupBy", "La matriz va por trabajador: no lleva otra agrupación."));
        }

        if (!ReportCatalog.TryParseMode(instance.Mode, out _))
        {
            errors.Add(Invalid("mode", "El modo es current."));
        }

        if (!ReportCatalog.TryParseManagerReach(instance.ManagerReach, out _))
        {
            errors.Add(Invalid("managerReach", "El alcance del jefe es direct (su equipo directo) o chain (toda su cadena)."));
        }
        else if (instance.ManagerReach is not (null or "") && instance.ManagerId is null)
        {
            errors.Add(Invalid("managerReach", "El alcance del jefe va con el jefe (managerId)."));
        }

        if (!ReportCatalog.TryParseWorkMode(instance.WorkMode, out _))
        {
            errors.Add(Invalid("workMode", "La modalidad es onSite, remote o field."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        // 07 §1.5: a cursor of another query (other filters) is a 400, not a page that starts somewhere else.
        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, instance.Filters) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido para esta consulta; vuelve a la primera página."));
        }

        return errors;
    }

    private static bool InCalendar(LocalDate date) => date >= ReportCatalog.MinDate && date <= ReportCatalog.MaxDate;

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Answers a report: the filters checked against the structure of the tenant (an id it does not have is a 404), the rows of the daily fact of the range
/// that the caller sees (<see cref="ReportReach"/>) and that pass the filters, split with <see cref="ReportBuilder"/>, and the page asked for with the names
/// of its groups.
/// </summary>
/// <remarks>
/// <para>
/// One read of the rows (a seek on the clustered key by date, with the workers of the scope as one parameter, and the filters that the columns carry); the
/// rest is checked in memory, row by row, with the structure of its date. SUPUESTO (S1): without <c>rep.PeriodUnitFact</c> it aggregates on the fly and
/// without a cache: a report is asked for, not polled.
/// </para>
/// <para>
/// SUPUESTO: the weeks start on the <c>week_start_day</c> in force on <c>from</c> for the whole report; the closing of the evaluation (<c>CERR</c>) takes the
/// largest policies in force in the range (S5); the names of the managers are shown only of the ones the scope reaches; the cut of MET-045 of
/// <c>record-quality</c> is the last date of each period, or today in the default zone of the tenant while it is in progress (S7).
/// </para>
/// </remarks>
internal sealed class GetReportHandler(
    ReportingDbContext context,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IReportStructure structure,
    ReportReaches reaches,
    ILegalParameters legal,
    IClock clock)
    : IQueryHandler<GetReportQuery, ReportView>
{
    private static readonly InstantPattern InstantText = TodayBoard.InstantText;

    public async Task<Result<ReportView>> Handle(GetReportQuery query, CancellationToken cancellationToken)
    {
        var answered = await AnswerAsync(query, ReportCatalog.MaxRows, cancellationToken).ConfigureAwait(false);
        return answered.IsFailure ? answered.Error! : answered.Value!.View;
    }

    /// <summary>
    /// What refuses <paramref name="query"/> before its rows are read, as <see cref="Handle"/> answers it: a report that does not exist (404), an option of 07
    /// not available yet (422) or a filter the tenant does not have (404); null when it can be read. The asynchronous export checks its request with it
    /// (BLK-F1-032 part 32i-1), so the request and the file refuse the same.
    /// </summary>
    internal async Task<Error?> RefusalAsync(GetReportQuery query, CancellationToken cancellationToken) =>
        (await PrepareAsync(query, cancellationToken).ConfigureAwait(false)).Error;

    /// <summary>
    /// The report of <paramref name="query"/> and the workers its rows hold (BLK-F1-032 part 32i-1): those of the rows it sees, and the managers it names by
    /// group. More than <paramref name="maxRows"/> rows is 422 <c>ReportTooLarge</c>; null bounds nothing (the asynchronous export bounds its file itself).
    /// </summary>
    internal async Task<Result<ReportAnswer>> AnswerAsync(GetReportQuery query, int? maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (prepared, refusal) = await PrepareAsync(query, cancellationToken).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        var (kind, reportCode, alias, matrix, from, to, granularity, groupBy, managerReach, filter) = prepared!;
        var dates = new DateInterval(from, to);
        var now = clock.GetCurrentInstant();
        var weekStart = granularity == ReportGranularity.Week
            ? await ReportCalendar.WeekStartAsync(legal, from, cancellationToken).ConfigureAwait(false)
            : (IsoDayOfWeek?)null;
        var periods = new ReportPeriods(from, to, granularity, weekStart ?? IsoDayOfWeek.Monday);
        var within = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        var (rows, dataAsOf, memberships) = await ReadAsync(query.Scope, within, filter, dates, groupBy, cancellationToken).ConfigureAwait(false);
        var lines = ReportBuilder.Lines(rows, periods, groupBy, memberships, filter.TeamId);
        if (lines.Count > maxRows)
        {
            return Error.BusinessRule(ReportErrors.TooLarge, "El reporte pasa de 10,000 filas; acota el periodo, los filtros o la agrupación.");
        }

        var closing = kind is ReportKind.Attendance or ReportKind.RecordQuality
            ? await ReportCalendar.ClosingAsync(structure, dates, cancellationToken).ConfigureAwait(false)
            : null;
        var filters = query.Filters;
        var (page, next) = query.EveryRow
            ? (lines, null)
            : ReportBuilder.Page(lines, NameCursor.Decode(query.Cursor, filters), query.Limit ?? NameCursor.DefaultLimit);
        var names = await NamesAsync(groupBy, page, within, cancellationToken).ConfigureAwait(false);

        // The cut of MET-045 is the last date of each period, or today while it is in progress (S7: today in the default zone of a tenant); a period that has
        // not started has none, and REP-019 then highlights nothing.
        var today = now.InZone(TodayBoard.AnchorZone).Date;
        var cut = ReportBuilder.CutOf(dates, today);
        var totals = ReportBuilder.Figures(kind, rows, closing, now, cut);
        var highlights = kind == ReportKind.RecordQuality ? await HighlightsAsync(rows, cut, cancellationToken).ConfigureAwait(false) : null;
        IReadOnlyList<ReportMatrixColumnView>? columns = matrix
            ? [.. AttendanceMatrix.Columns(rows, dates, closing!, now).Select(static column => ReportMatrixColumnView.Of(column))]
            : null;
        var view = new ReportView(
            reportCode,
            alias,
            MetricVersion.Current,
            InstantText.Format(now),
            dataAsOf is { } updated ? InstantText.Format(updated) : null,
            LocalDatePattern.Iso.Format(from),
            LocalDatePattern.Iso.Format(to),
            matrix ? "day" : granularity == ReportGranularity.Whole ? "period" : query.Granularity!,
            matrix ? "employee" : groupBy == ReportGroupBy.None ? null : query.GroupBy,
            "current",
            matrix ? "matrix" : "summary",
            weekStart?.ToString(),
            new ReportFiltersView(
                query.EmployerId, query.WorkSiteId, query.DepartmentId, query.TeamId, query.ManagerId, query.ManagerId is null ? null : Reach(managerReach),
                query.EmployeeId, query.WorkMode is null or "" ? null : query.WorkMode),
            Notices(kind),
            totals.Flags.Provisional,
            totals.Flags.Disputed,
            totals,
            highlights,
            matrix ? [.. AttendanceMatrix.Legend.Select(static status => status.ToString())] : null,
            columns,
            lines.Count,
            [
                .. page.Select(line => new ReportRowView(
                    line.GroupId,
                    line.GroupId is { } group ? names.GetValueOrDefault(group) : null,
                    LocalDatePattern.Iso.Format(line.Period.Start),
                    LocalDatePattern.Iso.Format(line.Period.End),
                    ReportBuilder.Figures(kind, line.Rows, closing, now, ReportBuilder.CutOf(line.Period, today)),
                    matrix ? Cells(line.Rows, dates, closing!, now) : null)),
            ],
            next?.Encode(filters));

        // Whose data the report holds: the worker of each row it sees, and the managers named as a group (only those the scope reaches have a name).
        HashSet<EmployeeId> employees = [.. rows.Select(static row => row.Employee)];
        if (groupBy is ReportGroupBy.Employee or ReportGroupBy.Manager)
        {
            employees.UnionWith(names.Keys.Select(EmployeeId.From));
        }

        return new ReportAnswer(view, [.. employees]);
    }

    /// <summary>
    /// The parameters of <paramref name="query"/> parsed, its report found and its filters checked against the tenant, or what refuses it (the start of
    /// <see cref="Handle"/>).
    /// </summary>
    private async Task<(PreparedReport? Prepared, Error? Error)> PrepareAsync(GetReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!ReportCatalog.TryFind(query.ReportCode, out var kind, out var reportCode, out var alias))
        {
            return (null, ReportCatalog.Unknown());
        }

        // The validator already checked the shapes and that the view goes with the report: these parse.
        _ = ReportCatalog.TryParseView(query.View, query.ReportCode == alias ? alias : reportCode, out var matrix, out _);
        _ = ReportCatalog.TryParseDate(query.From, out var from);
        _ = ReportCatalog.TryParseDate(query.To, out var to);
        _ = ReportCatalog.TryParseGranularity(query.Granularity, out var granularity, out var later);
        _ = ReportCatalog.TryParseGroupBy(query.GroupBy, out var groupBy);
        _ = ReportCatalog.TryParseMode(query.Mode, out var asClosed);
        _ = ReportCatalog.TryParseManagerReach(query.ManagerReach, out var managerReach);
        _ = ReportCatalog.TryParseWorkMode(query.WorkMode, out var workMode);
        if (asClosed)
        {
            return (null, Error.BusinessRule(ReportErrors.OptionNotAvailable, "Los reportes de periodos cerrados (asClosed) aún no están disponibles; usa current."));
        }

        if (later)
        {
            return (null, Error.BusinessRule(ReportErrors.OptionNotAvailable, "Las granularidades year y payPeriod aún no están disponibles; usa day, week o month."));
        }

        // The matrix of REP-004: a row by worker over the whole range, and a cell by date in it.
        if (matrix)
        {
            (reportCode, groupBy, granularity) = (ReportCatalog.MatrixCode, ReportGroupBy.Employee, ReportGranularity.Whole);
        }

        var (filter, notFound) = await FilterAsync(query, managerReach, workMode, cancellationToken).ConfigureAwait(false);
        return notFound is not null
            ? (null, notFound)
            : (new PreparedReport(kind, reportCode, alias, matrix, from, to, granularity, groupBy, managerReach, filter!), null);
    }

    private static string Reach(ManagerReach reach) => reach == ManagerReach.WholeChain ? "chain" : "direct";

    private static ReportMatrixView Cells(IReadOnlyList<FactRow> rows, DateInterval dates, EvaluationClosing closing, Instant now)
    {
        var cells = AttendanceMatrix.Cells(rows, dates, closing, now);
        return new ReportMatrixView(
            [.. cells.Select(static cell => ReportMatrixCellView.Of(cell))],
            [.. AttendanceMatrix.Counts(cells).Select(static count => new ReportStatusCountView(count.Status.ToString(), count.Days))]);
    }

    // What each report needs the reader to know: the absences (and the overtime) authorized are not recorded yet (S3), and record quality does not weigh
    // the enforceable date of each employer yet (RN-240, 04 G6).
    private static IReadOnlyList<string> Notices(ReportKind kind) => kind switch
    {
        ReportKind.Attendance => ["AuthorizedAbsencesNotRecorded"],
        ReportKind.RecordQuality => ["AuthorizedAbsencesNotRecorded", "EnforceabilityNotEvaluated"],
        _ => ["AuthorizedAbsencesNotRecorded", "AuthorizedOvertimeNotRecorded"],
    };

    private static Error NotFound(string message) => Error.NotFound(ErrorCodes.NotFound, message);

    /// <summary>The filters, each checked against the tenant: an id it does not have is a 404 (SEC-003), one outside the scope only narrows to nothing.</summary>
    private async Task<(ReportFilter? Filter, Error? NotFound)> FilterAsync(
        GetReportQuery query, ManagerReach managerReach, WorkMode? workMode, CancellationToken cancellationToken)
    {
        if (query.EmployerId is { } employer && !await organization.EmployerExistsAsync(employer, cancellationToken).ConfigureAwait(false))
        {
            return (null, NotFound("No encontramos esa razón social."));
        }

        if (query.WorkSiteId is { } site && (await organization.GetWorkSiteNamesAsync([site], cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return (null, NotFound("No encontramos ese centro de trabajo."));
        }

        HashSet<Guid>? departments = null;
        if (query.DepartmentId is { } department)
        {
            departments = [.. await structure.GetDepartmentSubtreeAsync(department, cancellationToken).ConfigureAwait(false)];
            if (departments.Count == 0)
            {
                return (null, NotFound("No encontramos esa área."));
            }
        }

        if (query.TeamId is { } team && !await organization.TeamExistsAsync(team, cancellationToken).ConfigureAwait(false))
        {
            return (null, NotFound("No encontramos ese equipo."));
        }

        HashSet<EmployeeId>? managers = null;
        if (query.ManagerId is { } managerId)
        {
            // The empty UUID names no one, and EmployeeId.From refuses it: the same 404 as a person that does not exist, never a 500.
            if (managerId == Guid.Empty || !await organization.EmployeeExistsAsync(EmployeeId.From(managerId), cancellationToken).ConfigureAwait(false))
            {
                return (null, NotFound("No encontramos a esa persona."));
            }

            var manager = EmployeeId.From(managerId);

            managers = [manager];
            if (managerReach == ManagerReach.WholeChain)
            {
                managers.UnionWith(await scopeFilter.EmployeesAsync(EmployeeScope.TeamOf(manager, ManagerReach.WholeChain), cancellationToken).ConfigureAwait(false));
            }
        }

        if (query.EmployeeId == Guid.Empty)
        {
            // The empty UUID names no one, and EmployeeId.From refuses it: the same 404 as a person that does not exist, never a 500.
            return (null, NotFound("No encontramos a esa persona."));
        }

        EmployeeId? employee = query.EmployeeId is { } employeeId ? EmployeeId.From(employeeId) : null;
        if (employee is { } worker && !await organization.EmployeeExistsAsync(worker, cancellationToken).ConfigureAwait(false))
        {
            return (null, NotFound("No encontramos a esa persona."));
        }

        return (new ReportFilter(query.EmployerId, query.WorkSiteId, departments, query.TeamId, managers, employee, workMode), null);
    }

    /// <summary>
    /// The rows of the range the caller sees and that pass the filters, the latest update among them, and the memberships of teams the scope, the filter
    /// and the groups need.
    /// </summary>
    private async Task<(IReadOnlyList<FactRow> Rows, Instant? DataAsOf, TeamMemberships Memberships)> ReadAsync(
        EmployeeScope scope,
        IReadOnlyList<EmployeeId>? within,
        ReportFilter filter,
        DateInterval dates,
        ReportGroupBy groupBy,
        CancellationToken cancellationToken)
    {
        if (within is { Count: 0 })
        {
            return ([], null, TeamMemberships.None);
        }

        // What the scope reaches on the date of each row: the managers of its team, its departments with those under them, and the memberships of the teams
        // the scope, the filter and the groups need.
        var reach = await reaches.OfAsync(scope, within, dates, filter.TeamId, groupBy == ReportGroupBy.Team, cancellationToken).ConfigureAwait(false);
        var read = DashboardRows.Between(context, dates.Start, dates.End, within);
        if (filter.EmployerId is { } employer)
        {
            read = read.Where(row => row.EmployerId == employer);
        }

        if (filter.WorkSiteId is { } site)
        {
            read = read.Where(row => row.WorkSiteId == site);
        }

        if (filter.Employee is { } employee)
        {
            read = read.Where(row => row.EmployeeId == employee);
        }

        if (filter.WorkMode is { } mode)
        {
            var text = mode.ToString();
            read = read.Where(row => row.EffectiveWorkMode == text);
        }

        var facts = await read.ToListAsync(cancellationToken).ConfigureAwait(false);
        List<FactRow> rows = [];
        DateTime? latest = null;
        foreach (var fact in facts)
        {
            var row = fact.ToFactRow();
            if (reach.Reaches(row) && filter.Matches(row, reach.Memberships))
            {
                rows.Add(row);
                latest = latest is { } seen && seen >= fact.UpdatedAtUtc ? seen : fact.UpdatedAtUtc;
            }
        }

        Instant? dataAsOf = latest is { } last ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(last, DateTimeKind.Utc)) : null;
        return (rows, dataAsOf, reach.Memberships);
    }

    /// <summary>
    /// The work sites of <c>record-quality</c> under the threshold (<see cref="RecordQualityHighlights"/>), with the names of the work sites and of the
    /// workers listed: every one of them is within the scope, since their rows are.
    /// </summary>
    private async Task<IReadOnlyList<ReportHighlightView>> HighlightsAsync(IReadOnlyList<FactRow> rows, LocalDate? cut, CancellationToken cancellationToken)
    {
        if (cut is not { } date)
        {
            return [];
        }

        var highlights = RecordQualityHighlights.Of(rows, date);
        if (highlights.Count == 0)
        {
            return [];
        }

        var sites = await organization.GetWorkSiteNamesAsync([.. highlights.Select(static site => site.WorkSiteId)], cancellationToken).ConfigureAwait(false);
        List<EmployeeId> listed = [.. highlights.SelectMany(static site => site.Workers).Select(static worker => worker.Employee).Distinct()];
        var people = listed.Count == 0
            ? new Dictionary<EmployeeId, string>()
            : await organization.GetEmployeeDisplayNamesAsync(listed, cancellationToken).ConfigureAwait(false);
        return
        [
            .. highlights.Select(site => new ReportHighlightView(
                site.WorkSiteId,
                sites.GetValueOrDefault(site.WorkSiteId),
                [RecordQualityHighlights.AgreementBelowThreshold],
                ReportMetricView.Of(site.AgreementRate)!,
                site.WithoutAcceptedAgreement,
                [
                    .. site.Workers.Select(worker => new ReportHighlightWorkerView(
                        worker.Employee.Value, people.GetValueOrDefault(worker.Employee), worker.Status.ToString())),
                ])),
        ];
    }

    /// <summary>The names of the groups of the page: of the units, or of the people the scope reaches (a manager outside it stays without a name).</summary>
    // The names of the groups of the page, in reads of at most 200 (S16): the API reads one page of 200 at most, an export up to 10,000 rows.
    private async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(
        ReportGroupBy groupBy, IReadOnlyList<ReportLine> page, IReadOnlyList<EmployeeId>? within, CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. page.Select(static line => line.GroupId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = [];
        foreach (var chunk in ids.Chunk(ReportStructureLimits.MaxNames))
        {
            foreach (var (id, name) in await ChunkNamesAsync(groupBy, chunk, within, cancellationToken).ConfigureAwait(false))
            {
                names[id] = name;
            }
        }

        return names;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ChunkNamesAsync(
        ReportGroupBy groupBy, IReadOnlyList<Guid> ids, IReadOnlyList<EmployeeId>? within, CancellationToken cancellationToken)
    {
        switch (groupBy)
        {
            case ReportGroupBy.Employer:
                Dictionary<Guid, string> employers = [];
                foreach (var employer in ids)
                {
                    if (await organization.GetEmployerLegalNameAsync(employer, cancellationToken).ConfigureAwait(false) is { } legalName)
                    {
                        employers[employer] = legalName;
                    }
                }

                return employers;
            case ReportGroupBy.WorkSite:
                return await organization.GetWorkSiteNamesAsync(ids, cancellationToken).ConfigureAwait(false);
            case ReportGroupBy.Department:
                return await structure.GetDepartmentNamesAsync(ids, cancellationToken).ConfigureAwait(false);
            case ReportGroupBy.Team:
                return await structure.GetTeamNamesAsync(ids, cancellationToken).ConfigureAwait(false);
            case ReportGroupBy.Employee:
            case ReportGroupBy.Manager:
                List<EmployeeId> people = [.. ids.Select(EmployeeId.From)];
                if (groupBy == ReportGroupBy.Manager && within is not null)
                {
                    var reached = within.ToHashSet();
                    people = people.FindAll(reached.Contains);
                }

                var names = people.Count == 0
                    ? new Dictionary<EmployeeId, string>()
                    : await organization.GetEmployeeDisplayNamesAsync(people, cancellationToken).ConfigureAwait(false);
                return names.ToDictionary(static pair => pair.Key.Value, static pair => pair.Value);
            default:
                return new Dictionary<Guid, string>();
        }
    }
}

/// <summary>A report and the workers whose data it holds (<see cref="GetReportHandler.AnswerAsync"/>).</summary>
/// <param name="View">The report.</param>
/// <param name="Employees">The workers of its rows and the managers it names by group, each once.</param>
internal sealed record ReportAnswer(ReportView View, IReadOnlyList<EmployeeId> Employees);

/// <summary>The parameters of a report, parsed and checked (<see cref="GetReportHandler"/>).</summary>
internal sealed record PreparedReport(
    ReportKind Kind,
    string ReportCode,
    string Alias,
    bool Matrix,
    LocalDate From,
    LocalDate To,
    ReportGranularity Granularity,
    ReportGroupBy GroupBy,
    ManagerReach ManagerReach,
    ReportFilter Filter);
