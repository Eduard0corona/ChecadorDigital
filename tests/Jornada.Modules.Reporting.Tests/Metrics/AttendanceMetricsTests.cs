using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>MET-002, MET-004, MET-058 and MET-059 beyond the reference example: <c>CERR</c>, the orphan punch of TST-099 and the rows without a source.</summary>
public sealed class AttendanceMetricsTests
{
    private static readonly LocalDate Monday = new(2027, 3, 8);

    private static readonly LocalDate Tuesday = new(2027, 3, 9);

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_the_identity_of_control_holds_for_the_orphan_day_after_a_ClockIn_is_added_and_after_its_ClockOut_is_annulled()
    {
        var orphan = OnlyClockOut(0, Tuesday);
        var withClockIn = orphan with
        {
            EffectiveMinutes = 480, PunchCount = 2, PunchValidCount = 2, PunchByCorrectionCount = 1, MissingPunchOpenCount = 0, IsIncomplete = false,
        };
        var annulled = orphan with { PunchValidCount = 0, PunchInvalidatedCount = 1, MissingPunchOpenCount = 0, IsIncomplete = false };
        var others = new[] { Worked(1, Tuesday), WithoutPunches(2, Tuesday) };

        foreach (var (day, attended, worked, orphans) in new[] { (orphan, 2, 1, 1), (withClockIn, 2, 2, 0), (annulled, 1, 1, 0) })
        {
            var summary = AttendanceMetrics.Calculate([day, .. others], Closing, At(2027, 3, 11, 12));

            summary.AttendanceRate.Numerator.ShouldBe(attended);
            summary.WorkedDayRate.Numerator.ShouldBe(worked);
            summary.Orphans.Count.Numerator.ShouldBe(orphans);
            // |EXP ∩ CERR| = |ATT ∩ EXP ∩ CERR| + "Sin registro"; the orphans are the gap between TA and TJT; the breakdown adds up.
            (summary.AttendanceRate.Numerator + summary.DaysWithoutRecord.Numerator).ShouldBe(summary.AttendanceRate.Denominator);
            (summary.AttendanceRate.Numerator - summary.WorkedDayRate.Numerator).ShouldBe(summary.Orphans.Count.Numerator);
            (summary.Orphans.Open.Numerator + summary.Orphans.ClosedUnresolved.Numerator).ShouldBe(summary.Orphans.Count.Numerator);
            summary.Orphans.Resolved.IsAvailable.ShouldBeFalse();
        }
    }

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_MET_004_MET_058_and_MET_059_leave_out_the_same_open_dates_and_only_the_operational_view_counts_them()
    {
        // At 10:00 of Tuesday, Monday closes at 22:00 of Tuesday: nothing is closed yet; at 23:00 Monday is.
        var rows = new[] { OnlyClockOut(0, Monday), Worked(1, Monday), OnlyClockOut(0, Tuesday) };

        var morning = AttendanceMetrics.Calculate(rows, Closing, At(2027, 3, 9, 10));
        var night = AttendanceMetrics.Calculate(rows, Closing, At(2027, 3, 9, 23));

        morning.ScheduledDays.Numerator.ShouldBe(3);
        morning.AttendanceRate.Denominator.ShouldBe(0);
        morning.AttendanceRate.Value.ShouldBeNull();
        morning.WorkedDayRate.Denominator.ShouldBe(0);
        morning.Orphans.Count.Numerator.ShouldBe(0);
        morning.Orphans.Operational.Numerator.ShouldBe(2);

        night.AttendanceRate.Denominator.ShouldBe(2);
        night.WorkedDayRate.Denominator.ShouldBe(2);
        night.Orphans.Rate.Denominator.ShouldBe(night.AttendanceRate.Numerator);
        night.Orphans.Count.Numerator.ShouldBe(1);
        night.Orphans.Operational.Numerator.ShouldBe(2);
    }

    [Fact]
    public void A_rate_of_several_units_is_the_quotient_of_their_sums_never_the_average_of_their_rates()
    {
        var big = Enumerable.Range(0, 10).Select(worker => worker < 9 ? Worked(worker, Tuesday, Site(0)) : WithoutPunches(worker, Tuesday, Site(0)));
        var small = new[] { Worked(10, Tuesday, Site(1)), WithoutPunches(11, Tuesday, Site(1)) };

        var summary = AttendanceMetrics.Calculate([.. big, .. small], Closing, At(2027, 3, 20, 12));

        // 9/10 and 1/2: (9 + 1) / (10 + 2) = 83.3 %, not (90 % + 50 %) / 2 = 70 % (04 §1.2).
        summary.AttendanceRate.Numerator.ShouldBe(10);
        summary.AttendanceRate.Denominator.ShouldBe(12);
        summary.AttendanceRate.Value.ShouldBe(10m / 12m);
    }

    [Fact]
    public void Rows_without_the_counts_of_punches_leave_MET_004_and_MET_059_unavailable_and_keep_MET_002_and_MET_058()
    {
        var rows = new[] { BeforeTheNewColumns(Worked(0, Monday)), BeforeTheNewColumns(WithoutPunches(1, Monday)) };

        var summary = AttendanceMetrics.Calculate(rows, Closing, At(2027, 3, 20, 12));

        summary.ScheduledDays.Numerator.ShouldBe(2);
        summary.AttendanceRate.IsAvailable.ShouldBeFalse();
        summary.AttendanceRate.Value.ShouldBeNull();
        summary.DaysWithoutRecord.IsAvailable.ShouldBeFalse();
        summary.Orphans.Count.IsAvailable.ShouldBeFalse();
        summary.Orphans.Operational.IsAvailable.ShouldBeFalse();
        summary.WorkedDayRate.Numerator.ShouldBe(1);
        summary.WorkedDayRate.Denominator.ShouldBe(2);
    }

    [Fact]
    public void Days_outside_PROG_never_enter_the_base_of_attendance_even_when_worked()
    {
        var rows = new[]
        {
            Worked(0, Tuesday) with { DayKind = DayKind.RestDay, ScheduledMinutes = 0 },
            Worked(1, Tuesday) with { ScheduleKind = ScheduleKind.None, ScheduledMinutes = 0 },
            Worked(2, Tuesday) with { IsExempt = true },
        };

        var summary = AttendanceMetrics.Calculate(rows, Closing, At(2027, 3, 20, 12));

        summary.ScheduledDays.Numerator.ShouldBe(0);
        summary.AttendanceRate.Denominator.ShouldBe(0);
        summary.WorkedDayRate.Denominator.ShouldBe(0);
    }
}
