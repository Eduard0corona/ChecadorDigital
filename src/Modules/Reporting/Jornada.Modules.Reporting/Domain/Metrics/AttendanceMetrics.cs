using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Metrics;

/// <summary>The orphan punches of MET-059 (A-07): the current population and its breakdown, which adds up exactly.</summary>
/// <param name="Count"><c>Huérfanos = |ORPH ∩ EXP ∩ CERR|</c>.</param>
/// <param name="Rate"><c>%Huérfanos = |ORPH ∩ EXP ∩ CERR| / |ATT ∩ EXP ∩ CERR|</c>, with the same <c>CERR</c> as MET-004 and MET-058.</param>
/// <param name="Open">The ones whose missing punch stands (<c>MissingPunchOpenCount &gt; 0</c>).</param>
/// <param name="ClosedUnresolved">The others: <c>Open + ClosedUnresolved = Count</c>.</param>
/// <param name="Resolved">
/// <c>HuérfanosResueltos</c>, reported next to the count and never added to it: unavailable until the cases of the period reach Reporting (32d-2).
/// </param>
/// <param name="Operational">The daily follow-up view: the same count without <c>CERR</c>, not comparable with MET-004.</param>
internal sealed record OrphanMetrics(MetricValue Count, MetricValue Rate, MetricValue Open, MetricValue ClosedUnresolved, MetricValue Resolved, MetricValue Operational);

/// <summary>The attendance of a period and scope (04 §3.1–3.2 and A-07), with the version <see cref="MetricVersion.Current"/>.</summary>
/// <param name="ScheduledDays">MET-002 <c>DP = |PROG|</c>.</param>
/// <param name="AttendanceRate">MET-004 <c>TA = |ATT ∩ EXP ∩ CERR| / |EXP ∩ CERR|</c>: presence reported, not time worked.</param>
/// <param name="DaysWithoutRecord">
/// <c>|EXP ∩ CERR \ ATT|</c>: closed expected days without any punch in force, "Sin registro" (S3). Until BLK-F2-010 it stands where 04 has
/// <c>UNJ ∪ PND</c>, so the identity of control of MET-004 reads <c>|EXP ∩ CERR| = |ATT ∩ EXP ∩ CERR| + DaysWithoutRecord</c>. Never "Falta".
/// </param>
/// <param name="WorkedDayRate">MET-058 <c>TJT = |TRAB ∩ EXP ∩ CERR| / |EXP ∩ CERR|</c>; always <c>TJT ≤ TA</c>.</param>
/// <param name="Orphans">MET-059.</param>
internal sealed record AttendanceSummary(
    MetricValue ScheduledDays, MetricValue AttendanceRate, MetricValue DaysWithoutRecord, MetricValue WorkedDayRate, OrphanMetrics Orphans);

/// <summary>
/// The family of attendance (04 §3.2; MET-002 of §3.1 is its base, MET-058 and MET-059 of A-07 go with MET-004): pure, over the rows of a period and a
/// scope that the caller already chose with the structure of the date of each row (RF-REP-011).
/// </summary>
/// <remarks>
/// MET-002 counts every row it receives (the period up to the cut); MET-004, MET-058 and MET-059 keep only the dates with their evaluation closed, as
/// their formulas say, so the three are comparable. MET-004 and MET-059 need the counts of punches: a closed expected row without them and without
/// worked minutes makes them unavailable (S2, S18). MET-058 needs only <c>W_d</c>.
/// </remarks>
internal static class AttendanceMetrics
{
    /// <summary>The attendance of <paramref name="rows"/> at <paramref name="now"/>.</summary>
    /// <param name="rows">The rows of the period and scope.</param>
    /// <param name="closing">When the evaluation of a date closes (<c>CERR</c>).</param>
    /// <param name="now">The instant of the report: the metrics have no clock; the caller gives it.</param>
    public static AttendanceSummary Calculate(IEnumerable<FactRow> rows, EvaluationClosing closing, Instant now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(closing);

        var all = rows.ToList();
        var scheduled = all.Where(MetricSets.InProg).ToList();
        var expected = all.Where(MetricSets.InExp).ToList();
        var closed = expected.Where(row => closing.IsClosed(row, now)).ToList();
        var worked = closed.Where(MetricSets.InTrab).ToList();
        var attendanceRate = Attendance(closed, out var withoutRecord, out var attended);

        return new AttendanceSummary(
            MetricSets.CountOf(scheduled), attendanceRate, withoutRecord, MetricSets.RateOf(worked, closed.Count), Orphans(attended, expected));
    }

    private static MetricValue Attendance(List<FactRow> closed, out MetricValue withoutRecord, out List<FactRow>? attended)
    {
        if (closed.Exists(static row => MetricSets.InAtt(row) is null))
        {
            withoutRecord = MetricValue.Unavailable;
            attended = null;
            return MetricValue.Unavailable;
        }

        attended = closed.FindAll(static row => MetricSets.InAtt(row) == true);
        withoutRecord = MetricSets.CountOf(closed.FindAll(static row => MetricSets.InAtt(row) == false));
        return MetricSets.RateOf(attended, closed.Count);
    }

    private static OrphanMetrics Orphans(List<FactRow>? attended, List<FactRow> expected)
    {
        var operational = expected.Exists(static row => MetricSets.InOrph(row) is null)
            ? MetricValue.Unavailable
            : MetricSets.CountOf(expected.FindAll(static row => MetricSets.InOrph(row) == true));
        if (attended is null)
        {
            var none = MetricValue.Unavailable;
            return new OrphanMetrics(none, none, none, none, none, operational);
        }

        var orphans = attended.FindAll(static row => row.EffectiveMinutes == 0);
        var open = orphans.FindAll(static row => row.MissingPunchOpenCount > 0);
        var closedUnresolved = orphans.FindAll(static row => row.MissingPunchOpenCount == 0);
        return new OrphanMetrics(
            MetricSets.CountOf(orphans),
            MetricSets.RateOf(orphans, attended.Count),
            MetricSets.CountOf(open),
            MetricSets.CountOf(closedUnresolved),
            MetricValue.Unavailable,
            operational);
    }
}
