using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>MET-017 and MET-018 beyond the reference example.</summary>
public sealed class WorkedTimeMetricsTests
{
    private static readonly LocalDate Tuesday = new(2027, 3, 9);

    [Fact]
    public void The_scheduled_hours_count_only_PROG_and_the_worked_hours_count_every_day_of_R()
    {
        var rows = new[]
        {
            Worked(0, Tuesday),
            Worked(1, Tuesday) with { DayKind = DayKind.RestDay, ScheduledMinutes = 0, EffectiveMinutes = 300 },
            Worked(2, Tuesday) with { ScheduleKind = ScheduleKind.None, ScheduledMinutes = 0, EffectiveMinutes = 120 },
            Worked(3, Tuesday) with { IsExempt = true },
            WithoutPunches(4, Tuesday),
        };

        var summary = WorkedTimeMetrics.Calculate(rows);

        summary.ScheduledHours.Numerator.ShouldBe(2 * 480);
        summary.WorkedHours.Numerator.ShouldBe(480 + 300 + 120);
        summary.WorkedHours.Value.ShouldBe(15m);
        summary.HoursPerWorkedDay.Denominator.ShouldBe(3);
        summary.HoursPerWorkedDay.Value.ShouldBe(5m);
    }

    [Fact]
    public void The_provisional_and_disputed_minutes_are_their_own_sums_and_mark_the_days_they_come_from()
    {
        var rows = new[]
        {
            Worked(0, Tuesday) with { IsProvisional = true, ProvisionalMinutes = 45 },
            Worked(1, Tuesday) with { IsDisputed = true, IsCorrected = true, DisputedMinutes = 30 },
            Worked(2, Tuesday),
        };

        var summary = WorkedTimeMetrics.Calculate(rows);

        summary.ProvisionalHours.Numerator.ShouldBe(45);
        summary.ProvisionalHours.Value.ShouldBe(0.75m);
        summary.DisputedHours.Numerator.ShouldBe(30);
        summary.WorkedHours.Provisional.ShouldBe(1);
        summary.WorkedHours.Disputed.ShouldBe(1);
    }

    [Fact]
    public void Without_worked_days_the_hours_per_day_have_no_value_and_the_expected_hours_have_no_source()
    {
        var summary = WorkedTimeMetrics.Calculate([WithoutPunches(0, Tuesday)]);

        summary.WorkedHours.Value.ShouldBe(0m);
        summary.HoursPerWorkedDay.IsAvailable.ShouldBeTrue();
        summary.HoursPerWorkedDay.Value.ShouldBeNull();
        summary.ExpectedHours.IsAvailable.ShouldBeFalse();
    }
}
