using Jornada.Modules.Reporting.Domain.Metrics;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>
/// The metrics <c>met/v1</c> of BLK-F1-032 against the reference example of 04 §3.0 adapted (<see cref="LeonMarch2027"/>): each value with its numerator,
/// its denominator, <c>n_prov</c> and <c>n_disp</c> (TST-091, unit part; the screens and their CSV against the same totals arrive with 32d and 32h).
/// </summary>
public sealed class LeonMarch2027Tests
{
    private static readonly AttendanceSummary Attendance =
        AttendanceMetrics.Calculate(LeonMarch2027.Rows, Closing, LeonMarch2027.AfterTheMonth);

    private static readonly WorkedTimeSummary Hours = WorkedTimeMetrics.Calculate(LeonMarch2027.Rows);

    private static readonly RecordQualitySummary Quality = RecordQualityMetrics.Calculate(LeonMarch2027.Rows, LeonMarch2027.Cut);

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_002_has_22_scheduled_days_for_each_of_the_85_workers()
    {
        // 23 working days in March 2027 minus the holiday of 15-mar = 22; 85 × 22 = 1,870 (04 MET-002).
        Attendance.ScheduledDays.Numerator.ShouldBe(1_870);
        Attendance.ScheduledDays.Provisional.ShouldBe(41);
        Attendance.ScheduledDays.Disputed.ShouldBe(1);
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_004_counts_the_presence_reported_over_the_expected_days_and_the_rest_are_days_without_record()
    {
        var rate = Attendance.AttendanceRate;

        rate.Numerator.ShouldBe(1_792);
        rate.Denominator.ShouldBe(1_870);
        Percent(rate).ShouldBe(95.83m);
        // 35 days with a punch "en revisión" + 6 orphans whose missing punch stands (04 §1.3, A-07); the disputed day of CP-26.
        rate.Provisional.ShouldBe(41);
        rate.Disputed.ShouldBe(1);
        // Identity of control while UNJ and PND do not exist (S3): |EXP ∩ CERR| = |ATT ∩ EXP ∩ CERR| + "Sin registro".
        Attendance.DaysWithoutRecord.Numerator.ShouldBe(78);
        (rate.Numerator + Attendance.DaysWithoutRecord.Numerator).ShouldBe(rate.Denominator);
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_058_counts_only_the_days_with_a_worked_segment_and_stays_below_MET_004_by_the_orphans()
    {
        var rate = Attendance.WorkedDayRate;

        rate.Numerator.ShouldBe(1_785);
        rate.Denominator.ShouldBe(1_870);
        Percent(rate).ShouldBe(95.45m);
        rate.Provisional.ShouldBe(35);
        // TA − TJT = |ORPH ∩ EXP ∩ CERR| / |EXP ∩ CERR| = 7 / 1,870 = 0.37 pp (04 MET-058): the same denominator, numerators 7 apart.
        Attendance.AttendanceRate.Denominator.ShouldBe(rate.Denominator);
        (Attendance.AttendanceRate.Numerator - rate.Numerator).ShouldBe(Attendance.Orphans.Count.Numerator);
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_059_has_7_current_orphans_6_open_and_1_closed_without_resolution_and_the_resolved_ones_are_not_available_yet()
    {
        var orphans = Attendance.Orphans;

        orphans.Count.Numerator.ShouldBe(7);
        orphans.Rate.Numerator.ShouldBe(7);
        orphans.Rate.Denominator.ShouldBe(1_792);
        Percent(orphans.Rate).ShouldBe(0.39m);
        orphans.Open.Numerator.ShouldBe(6);
        orphans.ClosedUnresolved.Numerator.ShouldBe(1);
        orphans.Count.Provisional.ShouldBe(6);
        orphans.Resolved.IsAvailable.ShouldBeFalse();
        orphans.Operational.Numerator.ShouldBe(7);
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_017_has_14960_scheduled_hours_and_the_expected_ones_wait_for_the_absences()
    {
        Hours.ScheduledHours.Value.ShouldBe(14_960m);
        Hours.ScheduledHours.Numerator.ShouldBe(1_870 * 480);
        Hours.ExpectedHours.IsAvailable.ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_018_has_14212_worked_hours_with_70_provisional_and_1_5_disputed_and_7_93_per_worked_day()
    {
        // 1,689 days × 480 + 96 days × 420 + 7 Saturdays × 240 = 852,720 minutes; the Saturday counts (any day, G1) but is not scheduled.
        Hours.WorkedHours.Numerator.ShouldBe(852_720);
        Hours.WorkedHours.Value.ShouldBe(14_212m);
        Hours.WorkedHours.Provisional.ShouldBe(35);
        Hours.WorkedHours.Disputed.ShouldBe(1);
        Hours.ProvisionalHours.Value.ShouldBe(70m);
        Hours.DisputedHours.Value.ShouldBe(1.5m);
        Hours.HoursPerWorkedDay.Denominator.ShouldBe(1_792);
        Math.Round(Hours.HoursPerWorkedDay.Value!.Value, 2).ShouldBe(7.93m);
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_020_has_14_incomplete_workdays_of_1799_days_with_punches_and_the_overdue_ones_wait_for_their_escalation()
    {
        var incomplete = Quality.Incomplete;

        incomplete.Incomplete.Numerator.ShouldBe(14);
        incomplete.DaysWithPunches.Numerator.ShouldBe(1_799);
        incomplete.Rate.Denominator.ShouldBe(1_799);
        Percent(incomplete.Rate).ShouldBe(0.78m);
        incomplete.Overdue.IsAvailable.ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_041_shares_the_7165_punches_by_their_current_and_initial_status()
    {
        var statuses = Quality.PunchStatuses;

        statuses.Punches.Numerator.ShouldBe(7_165);
        statuses.Valid.Numerator.ShouldBe(7_118);
        statuses.UnderReview.Numerator.ShouldBe(35);
        statuses.EnteredUnderReview.Numerator.ShouldBe(420);
        statuses.Invalidated.Numerator.ShouldBe(12);
        statuses.ByCorrection.Numerator.ShouldBe(58);
        statuses.UnderReview.Denominator.ShouldBe(7_165);
        Percent(statuses.UnderReview).ShouldBe(0.49m);
        Percent(statuses.EnteredUnderReview).ShouldBe(5.86m);
        statuses.RejectedAttempts.IsAvailable.ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_043_and_MET_044_measure_the_corrected_and_disputed_workdays_over_the_days_with_punches()
    {
        Quality.CorrectedWorkdayRate.Numerator.ShouldBe(58);
        Quality.CorrectedWorkdayRate.Denominator.ShouldBe(1_799);
        Percent(Quality.CorrectedWorkdayRate).ShouldBe(3.22m);

        Quality.Disputes.Disputed.Numerator.ShouldBe(1);
        Quality.Disputes.Rate.Denominator.ShouldBe(1_799);
        Percent(Quality.Disputes.Rate).ShouldBe(0.06m);
        Quality.Disputes.Minutes.Numerator.ShouldBe(90);
        Quality.Disputes.WithoutConsent.IsAvailable.ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-091")]
    public void MET_045_counts_people_with_the_agreement_at_the_cut_and_the_worked_days_without_it_over_the_period()
    {
        var agreement = Quality.Agreement;

        agreement.AcceptedRate.Numerator.ShouldBe(80);
        agreement.AcceptedRate.Denominator.ShouldBe(85);
        Percent(agreement.AcceptedRate).ShouldBe(94.12m);
        agreement.PendingReacceptance.Numerator.ShouldBe(2);
        agreement.WithoutAgreement.Numerator.ShouldBe(3);
        // Workers 82–84 worked their 22 days: 66 of the 1,792 worked days (1,785 scheduled + 7 Saturdays).
        agreement.NoAgreementWorkdayRate.Numerator.ShouldBe(66);
        agreement.NoAgreementWorkdayRate.Denominator.ShouldBe(1_792);
    }

    [Fact]
    public void The_version_of_the_definitions_is_met_v1()
    {
        MetricVersion.Current.ShouldBe("met/v1");
    }

    private static decimal Percent(MetricValue rate) => Math.Round(rate.Value!.Value * 100, 2);
}
