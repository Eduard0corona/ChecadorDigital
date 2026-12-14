using System.ComponentModel;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The summary of the worker (07 <c>GET /me/summary</c> of API-Me and its alias <c>GET /me/reports/summary</c> of API-Reports; RF-MAR-013, UX-020 "resumen
/// del periodo"; BLK-F1-027 part 27b-2): their own days of the daily fact, by week or by month, with the totals of the range. Each figure is a metric
/// <c>met/v1</c> with its parts (<see cref="ReportMetricView"/>); one without its source is null ("no disponible"), never 0 (S2).
/// </summary>
/// <remarks>
/// SUPUESTO: 07 names the route and not its body; this is the shape of part 27b-2. It carries no id, name or place of the worker: the caller is the worker.
/// </remarks>
/// <param name="MetricVersion">The version of the definitions of 04 (<c>met/v1</c>).</param>
/// <param name="AsOf">When it was computed (RFC 3339, UTC): the evaluation of a date closes against it (<c>CERR</c>).</param>
/// <param name="DataAsOf">The latest update of the days it counts (RFC 3339, UTC); null without days.</param>
/// <param name="From">The first date (<c>yyyy-MM-dd</c>).</param>
/// <param name="To">The last date (<c>yyyy-MM-dd</c>).</param>
/// <param name="Granularity"><c>week</c> or <c>month</c>.</param>
/// <param name="WeekStart">The first day of the week of the catalogue (<c>Monday</c>…), for <c>week</c>; null for <c>month</c>.</param>
/// <param name="Notices">
/// What the worker must know to read it (codes, the legend of D54): <c>AuthorizedAbsencesNotRecorded</c> (a scheduled day without a punch is "Sin
/// registro", never "Falta", D63) and <c>AuthorizedOvertimeNotRecorded</c> (the difference is worked minus scheduled, not overtime).
/// </param>
/// <param name="Totals">The figures of the whole range.</param>
/// <param name="Periods">Every week or month of the range in order, each clipped to it (the first and the last may be shorter), with or without days.</param>
[ImmutableObject(true)]
internal sealed record MySummaryView(
    string MetricVersion,
    string AsOf,
    string? DataAsOf,
    string From,
    string To,
    string Granularity,
    string? WeekStart,
    IReadOnlyList<string> Notices,
    MySummaryFiguresView Totals,
    IReadOnlyList<MySummaryPeriodView> Periods);

/// <summary>A week or a month of the summary of the worker.</summary>
/// <param name="Start">Its first date in the range (<c>yyyy-MM-dd</c>).</param>
/// <param name="End">Its last date in the range (<c>yyyy-MM-dd</c>).</param>
/// <param name="Figures">Its figures.</param>
[ImmutableObject(true)]
internal sealed record MySummaryPeriodView(string Start, string End, MySummaryFiguresView Figures);

/// <summary>
/// The figures of a set of days of the worker (UX-020 and 04 §5 for the worker: worked against scheduled, MET-017/018; lates and notified, MET-012/013;
/// overtime recorded, MET-028; days without a record and under review, MET-006/041). Each count of days carries <c>n_prov</c> and <c>n_disp</c>
/// (04 §1.3–1.4).
/// </summary>
/// <param name="Days">The days of the daily fact counted (a date of a labour relation in force).</param>
/// <param name="ScheduledDays">MET-002 <c>DP</c>.</param>
/// <param name="WorkedDays">The days with time worked (<c>TRAB</c>, the base of MET-018 <c>HT_porDía</c>).</param>
/// <param name="ScheduledHours">MET-017 <c>HP</c>: hours in <c>value</c>, minutes in <c>numerator</c>.</param>
/// <param name="WorkedHours">MET-018 <c>HT</c>, on every date, with or without a schedule.</param>
/// <param name="ProvisionalHours">MET-018 <c>HT_prov</c>: the part of <c>HT</c> that rests on punches under review (RN-030).</param>
/// <param name="DisputedHours">MET-018 <c>HT_disp</c>: the part of <c>HT</c> resolved by the employer (RN-162).</param>
/// <param name="DifferenceMinutes">
/// <c>HT − HP</c> in minutes, negative when less was worked than scheduled: not overtime, which needs its authorization (D54).
/// </param>
/// <param name="DaysWithoutRecord">
/// Expected days whose evaluation closed without a punch in force (<c>CERR</c>; a punch under review counts, RN-030): "Sin registro", never "Falta"
/// (D63), since the absences are not recorded yet (MET-006 waits for BLK-F2-010); null when some day cannot say whether it has punches.
/// </param>
/// <param name="UnderReviewDays">
/// Days with a punch under review or a workday that rests on one (RN-030, the badge "En revisión"); null when some day predates the count of punches.
/// </param>
/// <param name="CorrectedDays">Days with a value corrected (RN-031 <c>Corrected</c>, the numerator of MET-043).</param>
/// <param name="DisputedDays">Days with a value resolved by the employer without the agreement of the worker (MET-044 <c>JD</c>, D14).</param>
/// <param name="IncompleteDays">Days with a missing punch open (MET-020 <c>JI</c>).</param>
/// <param name="Lates">Lates (MET-012 <c>NR</c>): null until BLK-F2-005 brings them, never 0.</param>
/// <param name="NotifiedLates">Lates notified (MET-013): null until BLK-F2-005, never 0.</param>
/// <param name="OvertimeHours">Overtime recorded (MET-028 <c>HEX</c>): null until BLK-F2-011 brings it, never the difference.</param>
/// <param name="AuthorizedAbsenceDays">Authorized absences: null until BLK-F2-010 records them.</param>
[ImmutableObject(true)]
internal sealed record MySummaryFiguresView(
    int Days,
    ReportMetricView? ScheduledDays,
    ReportMetricView? WorkedDays,
    ReportMetricView? ScheduledHours,
    ReportMetricView? WorkedHours,
    ReportMetricView? ProvisionalHours,
    ReportMetricView? DisputedHours,
    long DifferenceMinutes,
    ReportMetricView? DaysWithoutRecord,
    ReportMetricView? UnderReviewDays,
    ReportMetricView? CorrectedDays,
    ReportMetricView? DisputedDays,
    ReportMetricView? IncompleteDays,
    ReportMetricView? Lates,
    ReportMetricView? NotifiedLates,
    ReportMetricView? OvertimeHours,
    ReportMetricView? AuthorizedAbsenceDays);
