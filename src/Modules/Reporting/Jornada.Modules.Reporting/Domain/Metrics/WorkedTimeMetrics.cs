namespace Jornada.Modules.Reporting.Domain.Metrics;

/// <summary>Scheduled against worked time of a period and scope (04 §3.4), with the version <see cref="MetricVersion.Current"/>.</summary>
/// <param name="ScheduledHours">MET-017 <c>HP = Σ_PROG S_d / 60</c>.</param>
/// <param name="ExpectedHours">MET-017 <c>HE = Σ_PROG X_d / 60</c>: unavailable until <c>X_d</c> exists (absences and permissions, BLK-F2-010).</param>
/// <param name="WorkedHours">MET-018 <c>HT = Σ_R W_d / 60</c>, on every date, with or without a schedule (G1).</param>
/// <param name="ProvisionalHours">MET-018 <c>HT_prov = Σ ProvisionalMinutes / 60</c>.</param>
/// <param name="DisputedHours">MET-018 <c>HT_disp = Σ DisputedMinutes / 60</c>.</param>
/// <param name="HoursPerWorkedDay">MET-018 <c>HT_porDía = HT / |TRAB|</c>.</param>
internal sealed record WorkedTimeSummary(
    MetricValue ScheduledHours,
    MetricValue ExpectedHours,
    MetricValue WorkedHours,
    MetricValue ProvisionalHours,
    MetricValue DisputedHours,
    MetricValue HoursPerWorkedDay);

/// <summary>
/// The family of the workday (04 §3.4) in its part that has a source (REP-010 "trabajado vs. programado"): MET-017 (only <c>HP</c>) and MET-018. MET-019
/// needs <c>X_d</c> and the limits of MET-021…027 arrive with the weekly fact; neither is here.
/// </summary>
/// <remarks>"Por día natural" of MET-018 needs the columns of RN-049 that the fact does not have yet; the hours are by <c>WorkdayDate</c> (G8).</remarks>
internal static class WorkedTimeMetrics
{
    /// <summary>The hours of <paramref name="rows"/>.</summary>
    /// <param name="rows">The rows of the period and scope.</param>
    public static WorkedTimeSummary Calculate(IEnumerable<FactRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var all = rows.ToList();
        var scheduled = all.FindAll(MetricSets.InProg);
        var worked = all.FindAll(MetricSets.InTrab);
        var (scheduledProvisional, scheduledDisputed) = MetricSets.FlagsOf(scheduled);
        var (provisional, disputed) = MetricSets.FlagsOf(worked);
        var workedMinutes = worked.Sum(static row => (long)row.EffectiveMinutes);

        return new WorkedTimeSummary(
            MetricValue.Hours(scheduled.Sum(static row => (long)row.ScheduledMinutes), scheduledProvisional, scheduledDisputed),
            MetricValue.Unavailable,
            MetricValue.Hours(workedMinutes, provisional, disputed),
            MetricValue.Hours(worked.Sum(static row => (long)row.ProvisionalMinutes), provisional, disputed),
            MetricValue.Hours(worked.Sum(static row => (long)row.DisputedMinutes), provisional, disputed),
            MetricValue.Ratio(workedMinutes, worked.Count, 60, provisional, disputed));
    }
}
