using System.ComponentModel;
using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// A report on screen (07 <c>GET /reports/{reportCode}</c>; 04 §1.9): the header that says what it counts and as of when, the totals of the whole scope and
/// one page of its rows, a group (<c>groupBy</c>) in a period (<c>granularity</c>) each. A metric without its source is null ("no disponible"), never 0 (S2).
/// The matrix of REP-004 (<c>view=matrix</c>) is a row by worker over the whole range, with a cell by date in <see cref="ReportRowView.Matrix"/>.
/// </summary>
/// <param name="ReportCode">The code of 04 §4 (<c>REP-004</c>, <c>REP-005</c>, <c>REP-010</c>, <c>REP-019</c>).</param>
/// <param name="Alias">Its alias of 07 (<c>attendance</c>, <c>worked-vs-scheduled</c>, <c>record-quality</c>).</param>
/// <param name="MetricVersion">The version of the definitions of 04 (<c>met/v1</c>).</param>
/// <param name="AsOf">When it was computed (RFC 3339, UTC): the evaluation of a date closes against it (<c>CERR</c>).</param>
/// <param name="DataAsOf">The latest update of the rows it counts (RFC 3339, UTC); null without rows.</param>
/// <param name="From">The first date (<c>yyyy-MM-dd</c>).</param>
/// <param name="To">The last date (<c>yyyy-MM-dd</c>).</param>
/// <param name="Granularity"><c>period</c> (the whole range), <c>day</c>, <c>week</c> or <c>month</c>; <c>day</c> in the matrix (its columns).</param>
/// <param name="GroupBy">The unit of the rows; null for the whole scope; <c>employee</c> in the matrix.</param>
/// <param name="Mode"><c>current</c>: the values as of now, corrections included (04 §2.8).</param>
/// <param name="View"><c>summary</c>, or <c>matrix</c> for REP-004.</param>
/// <param name="WeekStart">The first day of the week of the catalogue (<c>Monday</c>…), for <c>week</c>; null otherwise.</param>
/// <param name="Filters">The filters applied.</param>
/// <param name="Notices">
/// What the reader must know to read it (codes): <c>AuthorizedAbsencesNotRecorded</c>, <c>AuthorizedOvertimeNotRecorded</c>,
/// <c>EnforceabilityNotEvaluated</c> (<c>record-quality</c>: the enforceable date of each employer is not weighed yet, RN-240, 04 G6).
/// </param>
/// <param name="Provisional"><c>n_prov</c> of the totals (04 §1.3): worker-days counted that are provisional.</param>
/// <param name="Disputed"><c>n_disp</c> of the totals (04 §1.4): worker-days counted that are disputed.</param>
/// <param name="Totals">The figures of the whole scope, each worker-day once (also in a report by team).</param>
/// <param name="Highlights">
/// <c>record-quality</c>: the work sites under the threshold of MET-045 at the cut of the totals, each with its list (RF-REP-010 CA1); empty when none
/// is; null in another report.
/// </param>
/// <param name="Legend">
/// The matrix: the statuses a cell can have, in the order of the legend (<c>Attended</c>, <c>Incomplete</c>, <c>UnderReview</c>, <c>WithoutRecord</c>,
/// <c>Pending</c>, <c>Rest</c>, <c>Holiday</c>, <c>Remote</c>, <c>NoSchedule</c>, <c>Exempt</c>, <c>NotInForce</c>); null in a summary.
/// </param>
/// <param name="Columns">The matrix: the totals of each date of the range over every worker of the report (all pages); null in a summary.</param>
/// <param name="RowCount">How many rows the report has in all pages (at most 10,000).</param>
/// <param name="Rows">The rows of the page, by group and then by period.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last.</param>
[ImmutableObject(true)]
internal sealed record ReportView(
    string ReportCode,
    string Alias,
    string MetricVersion,
    string AsOf,
    string? DataAsOf,
    string From,
    string To,
    string Granularity,
    string? GroupBy,
    string Mode,
    string View,
    string? WeekStart,
    ReportFiltersView Filters,
    IReadOnlyList<string> Notices,
    int Provisional,
    int Disputed,
    ReportFiguresView Totals,
    IReadOnlyList<ReportHighlightView>? Highlights,
    IReadOnlyList<string>? Legend,
    IReadOnlyList<ReportMatrixColumnView>? Columns,
    int RowCount,
    IReadOnlyList<ReportRowView> Rows,
    string? NextCursor);

/// <summary>The filters of a report, as asked for.</summary>
/// <param name="EmployerId">The employer of the date of each row.</param>
/// <param name="WorkSiteId">The work site of the date of each row.</param>
/// <param name="DepartmentId">The department of the date of each row, with those under it.</param>
/// <param name="TeamId">A team of the worker on the date of each row.</param>
/// <param name="ManagerId">The manager of the date of each row.</param>
/// <param name="ManagerReach"><c>direct</c> or <c>chain</c> with <paramref name="ManagerId"/>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkMode"><c>onSite</c>, <c>remote</c> or <c>field</c>.</param>
[ImmutableObject(true)]
internal sealed record ReportFiltersView(
    Guid? EmployerId,
    Guid? WorkSiteId,
    Guid? DepartmentId,
    Guid? TeamId,
    Guid? ManagerId,
    string? ManagerReach,
    Guid? EmployeeId,
    string? WorkMode);

/// <summary>A row of a report: a group in a period.</summary>
/// <param name="GroupId">The unit of the group (employer, work site, department, team, manager or worker); null for the whole scope or the rows without it.</param>
/// <param name="GroupName">Its name: the legal name, the name of the unit or of the person; null when the caller does not reach the person, or without a group.</param>
/// <param name="PeriodStart">The first date of the period (<c>yyyy-MM-dd</c>), clipped to the range.</param>
/// <param name="PeriodEnd">The last date of the period (<c>yyyy-MM-dd</c>), clipped to the range.</param>
/// <param name="Figures">Its figures.</param>
/// <param name="Matrix">The matrix: the cells of the worker of the row, one for each date of the range; null in a summary.</param>
[ImmutableObject(true)]
internal sealed record ReportRowView(
    Guid? GroupId, string? GroupName, string PeriodStart, string PeriodEnd, ReportFiguresView Figures, ReportMatrixView? Matrix);

/// <summary>A row of the matrix of REP-004 (RF-REP-003 CA1): the cells of a worker and how many days of each status (04 "días por categoría").</summary>
/// <param name="Cells">One for each date of the range, in order.</param>
/// <param name="StatusCounts">How many cells of each status, in the order of the legend, only the ones that appear.</param>
[ImmutableObject(true)]
internal sealed record ReportMatrixView(IReadOnlyList<ReportMatrixCellView> Cells, IReadOnlyList<ReportStatusCountView> StatusCounts);

/// <summary>A cell of the matrix: a worker on a date.</summary>
/// <param name="Date">The date (<c>yyyy-MM-dd</c>).</param>
/// <param name="Status">Its status (a code of the legend); null when the row lacks what tells it (S2).</param>
/// <param name="Worked">With a worked segment (<c>W_d &gt; 0</c>), also on a rest day or a holiday.</param>
/// <param name="Provisional">Provisional (04 §1.3).</param>
/// <param name="Corrected">With a value corrected.</param>
/// <param name="Disputed">With a value resolved by the employer (D14).</param>
/// <param name="NoAgreement">Without an agreement of register (RN-168); null without the column, or for <c>NotInForce</c>.</param>
[ImmutableObject(true)]
internal sealed record ReportMatrixCellView(string Date, string? Status, bool Worked, bool Provisional, bool Corrected, bool Disputed, bool? NoAgreement)
{
    /// <summary>The view of <paramref name="cell"/>.</summary>
    public static ReportMatrixCellView Of(MatrixCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return new(
            LocalDatePattern.Iso.Format(cell.Date),
            cell.Status?.ToString(),
            cell.Worked,
            cell.Provisional,
            cell.Corrected,
            cell.Disputed,
            cell.NoAgreement);
    }
}

/// <summary>How many days of a status a worker has in the matrix.</summary>
/// <param name="Status">The status (a code of the legend).</param>
/// <param name="Days">How many cells.</param>
[ImmutableObject(true)]
internal sealed record ReportStatusCountView(string Status, int Days);

/// <summary>The totals of a date of the matrix over every worker of the report (04 REP-004 "totales por columna").</summary>
/// <param name="Date">The date (<c>yyyy-MM-dd</c>).</param>
/// <param name="Scheduled">Scheduled (<c>PROG</c>).</param>
/// <param name="Present">Presence reported (<c>ATT</c>): attended, incomplete, "en revisión" or remote.</param>
/// <param name="WithoutRecord">"Sin registro": where 04 counts the absent until the absences of BLK-F2-010 (S3).</param>
[ImmutableObject(true)]
internal sealed record ReportMatrixColumnView(string Date, int Scheduled, int Present, int WithoutRecord)
{
    /// <summary>The view of <paramref name="column"/>.</summary>
    public static ReportMatrixColumnView Of(MatrixColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return new(LocalDatePattern.Iso.Format(column.Date), column.Scheduled, column.Present, column.WithoutRecord);
    }
}

/// <summary>The figures of a set of worker-days: the metrics of the report and the flags of quality of 07 (<c>provisional</c>, <c>corrected</c>, …).</summary>
/// <param name="Workers">Distinct workers.</param>
/// <param name="WorkerDays">Rows of the daily fact (a worker on a date).</param>
/// <param name="Attendance">The attendance (REP-005); null in another report.</param>
/// <param name="WorkedTime">Worked against scheduled (REP-010); null in another report.</param>
/// <param name="RecordQuality">The quality of the register (REP-019); null in another report.</param>
/// <param name="Flags">The flags of quality.</param>
[ImmutableObject(true)]
internal sealed record ReportFiguresView(
    int Workers, int WorkerDays, ReportAttendanceView? Attendance, ReportWorkedTimeView? WorkedTime, ReportRecordQualityView? RecordQuality, ReportFlagsView Flags);

/// <summary>The attendance of REP-005 (04 §3.1–3.2, A-07): presence reported, not time worked.</summary>
/// <param name="ScheduledDays">MET-002 <c>DP</c>.</param>
/// <param name="ExpectedDays">MET-003 <c>DE = |EXP|</c>: the scheduled days without an authorized absence; equal to <c>DP</c> until BLK-F2-010 (S3).</param>
/// <param name="AttendanceRate">MET-004 <c>TA</c>, over the dates whose evaluation closed.</param>
/// <param name="DaysWithoutRecord">Closed expected days without a punch in force: "Sin registro", never "Falta" (S3).</param>
/// <param name="WorkedDayRate">MET-058 <c>TJT</c>.</param>
/// <param name="OrphanDays">MET-059 <c>Huérfanos</c>.</param>
/// <param name="OrphanRate">MET-059 <c>%Huérfanos</c>.</param>
[ImmutableObject(true)]
internal sealed record ReportAttendanceView(
    ReportMetricView? ScheduledDays,
    ReportMetricView? ExpectedDays,
    ReportMetricView? AttendanceRate,
    ReportMetricView? DaysWithoutRecord,
    ReportMetricView? WorkedDayRate,
    ReportMetricView? OrphanDays,
    ReportMetricView? OrphanRate);

/// <summary>Worked against scheduled of REP-010 (04 §3.4, §3.7).</summary>
/// <param name="ScheduledHours">MET-017 <c>HP</c>.</param>
/// <param name="ExpectedHours">MET-017 <c>HE</c>: null until the absences of BLK-F2-010.</param>
/// <param name="WorkedHours">MET-018 <c>HT</c>, on every date, with or without a schedule.</param>
/// <param name="ProvisionalHours">MET-018 <c>HT_prov</c>.</param>
/// <param name="DisputedHours">MET-018 <c>HT_disp</c>.</param>
/// <param name="HoursPerWorkedDay">MET-018 <c>HT_porDía</c>.</param>
/// <param name="DifferenceHours"><c>HT − HP</c>, negative when less was worked than scheduled (RF-REP-006).</param>
/// <param name="IncompleteWorkdays">MET-020 <c>JI</c>.</param>
[ImmutableObject(true)]
internal sealed record ReportWorkedTimeView(
    ReportMetricView? ScheduledHours,
    ReportMetricView? ExpectedHours,
    ReportMetricView? WorkedHours,
    ReportMetricView? ProvisionalHours,
    ReportMetricView? DisputedHours,
    ReportMetricView? HoursPerWorkedDay,
    decimal DifferenceHours,
    ReportMetricView? IncompleteWorkdays);

/// <summary>
/// The quality and defensibility of the register of REP-019 (04 §3.7, A-07) in the part the daily fact carries: each rate is over its base of 04, and a
/// metric whose source does not exist yet is null (S2).
/// </summary>
/// <param name="IncompleteWorkdays">MET-020 <c>JI</c>, current status (a corrected workday stops counting).</param>
/// <param name="DaysWithPunches">MET-020 <c>DM</c>: the base of MET-020, MET-043 and MET-044.</param>
/// <param name="IncompleteRate">MET-020 <c>%JI</c>.</param>
/// <param name="OverdueIncomplete">MET-020 <c>JI_vencidas</c>: null until the escalation of missing punches (BLK-F1-017 part 17d-3).</param>
/// <param name="Punches">MET-041 <c>NM</c>, the ones added by correction included.</param>
/// <param name="ValidRate">MET-041 <c>%Válidos</c>.</param>
/// <param name="UnderReviewRate">MET-041 <c>%EnRevisión</c>, the backlog (current status).</param>
/// <param name="EnteredUnderReviewRate">MET-041 <c>%IngresoRevisión</c>, the configuration of verification (initial status, RN-144).</param>
/// <param name="InvalidatedRate">MET-041 <c>%Invalidados</c>.</param>
/// <param name="ByCorrectionRate">MET-041 <c>%PorCorrección</c>.</param>
/// <param name="RejectedAttempts">MET-041 <c>IntentosRechazados</c>: null until the rejected attempts reach the daily fact.</param>
/// <param name="CorrectedWorkdayRate">MET-043 <c>%JornadasCorregidas</c>; the counts by status wait for the corrections fact.</param>
/// <param name="DisputedWorkdays">MET-044 <c>JD</c>, current status.</param>
/// <param name="DisputedRate">MET-044 <c>%JD</c>.</param>
/// <param name="DisputedMinutes">MET-044 <c>MinEnDisputa</c>, in minutes.</param>
/// <param name="WithoutConsent">MET-044 <c>SinConsentimiento</c>: null until the corrections fact.</param>
/// <param name="AgreementCut">
/// The cut <c>t</c> of MET-045 (<c>yyyy-MM-dd</c>): the last date of the period, or today in a period in progress; null in a period that has not started,
/// whose MET-045 is unavailable.
/// </param>
/// <param name="AgreementRate">MET-045 <c>%Convenio</c> at the cut, over people.</param>
/// <param name="PendingReacceptance">MET-045 <c>PendReaceptación</c> at the cut: tied to the previous version, not "sin convenio" (RN-168).</param>
/// <param name="WithoutAgreement">MET-045 <c>SinConvenio</c> at the cut (without one, or declined).</param>
/// <param name="NoAgreementWorkdayRate">MET-045 <c>%JornadasSinConvenio</c> over the worked days of the period.</param>
/// <param name="WorkedDayRate">MET-058 <c>TJT</c>, over the dates whose evaluation closed.</param>
/// <param name="OrphanDays">MET-059 <c>Huérfanos</c>.</param>
/// <param name="OrphanRate">MET-059 <c>%Huérfanos</c>.</param>
/// <param name="OrphansOpen">MET-059: the orphans whose missing punch stands.</param>
/// <param name="OrphansClosedUnresolved">MET-059: the others (<c>OrphansOpen + OrphansClosedUnresolved = OrphanDays</c>).</param>
/// <param name="OrphansResolved">MET-059 <c>HuérfanosResueltos</c>: null until the cases of the period reach Reporting.</param>
[ImmutableObject(true)]
internal sealed record ReportRecordQualityView(
    ReportMetricView? IncompleteWorkdays,
    ReportMetricView? DaysWithPunches,
    ReportMetricView? IncompleteRate,
    ReportMetricView? OverdueIncomplete,
    ReportMetricView? Punches,
    ReportMetricView? ValidRate,
    ReportMetricView? UnderReviewRate,
    ReportMetricView? EnteredUnderReviewRate,
    ReportMetricView? InvalidatedRate,
    ReportMetricView? ByCorrectionRate,
    ReportMetricView? RejectedAttempts,
    ReportMetricView? CorrectedWorkdayRate,
    ReportMetricView? DisputedWorkdays,
    ReportMetricView? DisputedRate,
    ReportMetricView? DisputedMinutes,
    ReportMetricView? WithoutConsent,
    string? AgreementCut,
    ReportMetricView? AgreementRate,
    ReportMetricView? PendingReacceptance,
    ReportMetricView? WithoutAgreement,
    ReportMetricView? NoAgreementWorkdayRate,
    ReportMetricView? WorkedDayRate,
    ReportMetricView? OrphanDays,
    ReportMetricView? OrphanRate,
    ReportMetricView? OrphansOpen,
    ReportMetricView? OrphansClosedUnresolved,
    ReportMetricView? OrphansResolved);

/// <summary>
/// A work site under the threshold of REP-019 (RF-REP-010 CA1): why, and the workers of the scope without the agreement accepted at the cut, so HR can
/// close the gap. Informative: it never sanctions nor discounts (04 §1 principle 10).
/// </summary>
/// <param name="WorkSiteId">The work site of the date of the cut.</param>
/// <param name="WorkSiteName">Its name; null when Organization no longer has it.</param>
/// <param name="Reasons">The thresholds it is under (codes): <c>AgreementBelowThreshold</c> (MET-045 <c>%Convenio</c> under 95 %).</param>
/// <param name="AgreementRate">MET-045 <c>%Convenio</c> of the work site at the cut.</param>
/// <param name="WithoutAcceptedAgreement">How many of its workers have not accepted the agreement in force at the cut, listed or not.</param>
/// <param name="Workers">
/// Those workers, without an agreement first, then declined, then pending their acceptance of a new version; all the highlights together list at most
/// 200 (the rest are counted in <paramref name="WithoutAcceptedAgreement"/>).
/// </param>
[ImmutableObject(true)]
internal sealed record ReportHighlightView(
    Guid WorkSiteId,
    string? WorkSiteName,
    IReadOnlyList<string> Reasons,
    ReportMetricView AgreementRate,
    int WithoutAcceptedAgreement,
    IReadOnlyList<ReportHighlightWorkerView> Workers);

/// <summary>A worker of a highlighted work site.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">Their name as a list shows it; null when Organization no longer has it.</param>
/// <param name="AgreementStatus"><c>WithoutAgreement</c>, <c>Declined</c> or <c>PendingReacceptance</c> at the cut (RN-168).</param>
[ImmutableObject(true)]
internal sealed record ReportHighlightWorkerView(Guid EmployeeId, string? DisplayName, string AgreementStatus);

/// <summary>The value of a metric with its parts (04 §1.2–1.4); a rate is the quotient of the sums, never an average of rates.</summary>
/// <param name="Value">A count, hours, or a rate from 0 to 1; null for a rate over an empty base ("—").</param>
/// <param name="Numerator">For a rate, its numerator; otherwise the amount in its base unit (days or minutes).</param>
/// <param name="Denominator">For a rate, its denominator; null otherwise.</param>
/// <param name="Provisional"><c>n_prov</c>: "incluye N provisionales".</param>
/// <param name="Disputed"><c>n_disp</c>.</param>
[ImmutableObject(true)]
internal sealed record ReportMetricView(decimal? Value, long? Numerator, long? Denominator, int Provisional, int Disputed)
{
    /// <summary>The view of <paramref name="value"/>; null when it has no source (S2).</summary>
    public static ReportMetricView? Of(MetricValue value) =>
        value.IsAvailable ? new(value.Value, value.Numerator, value.Denominator, value.Provisional, value.Disputed) : null;
}

/// <summary>The flags of quality of a set of worker-days (07 §reportes, RN-031), as counts of worker-days.</summary>
/// <param name="Provisional">Provisional (04 §1.3).</param>
/// <param name="Corrected">With a value corrected.</param>
/// <param name="Disputed">With a value resolved by the employer (D14).</param>
/// <param name="NoAgreement">Without an agreement of register (RN-168); null when some row predates the column.</param>
[ImmutableObject(true)]
internal sealed record ReportFlagsView(int Provisional, int Corrected, int Disputed, int? NoAgreement);
