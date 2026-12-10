using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>The base sets of 04 §3.0 and <c>CERR</c> (§1.8, S5), including the orphan punch of TST-099 in its pure part.</summary>
public sealed class MetricSetsTests
{
    private static readonly LocalDate Tuesday = new(2027, 3, 9);

    [Fact]
    public void A_working_day_with_a_schedule_is_scheduled_and_a_rest_day_or_an_undesignated_holiday_is_not()
    {
        var day = Worked(0, Tuesday);

        MetricSets.InProg(day).ShouldBeTrue();
        MetricSets.InProg(day with { DayKind = DayKind.RestDay }).ShouldBeFalse();
        MetricSets.InProg(day with { DayKind = DayKind.NonWorkingDay }).ShouldBeFalse();
        MetricSets.InProg(day with { DayKind = DayKind.Holiday }).ShouldBeFalse();
        MetricSets.InProg(day with { DayKind = DayKind.Holiday, DesignatedToWork = true }).ShouldBeTrue();
    }

    [Fact]
    public void Without_a_schedule_a_day_is_never_scheduled_but_its_work_counts_in_TRAB()
    {
        var day = Worked(0, Tuesday) with { ScheduleKind = ScheduleKind.None, ScheduledMinutes = 0 };

        MetricSets.InProg(day).ShouldBeFalse();
        MetricSets.InExp(day).ShouldBeFalse();
        MetricSets.InAtt(day).ShouldBe(false);
        MetricSets.InTrab(day).ShouldBeTrue();
    }

    [Fact]
    public void A_row_without_the_kind_of_schedule_is_scheduled_when_it_has_scheduled_minutes()
    {
        var day = Worked(0, Tuesday) with { ScheduleKind = null };

        MetricSets.InProg(day).ShouldBeTrue();
        MetricSets.InProg(day with { ScheduledMinutes = 0 }).ShouldBeFalse();
    }

    [Fact]
    public void An_exempt_worker_or_one_not_subject_to_the_register_is_outside_R_and_every_set_built_on_it()
    {
        foreach (var day in new[] { Worked(0, Tuesday) with { IsExempt = true }, Worked(0, Tuesday) with { SubjectToRegistration = false } })
        {
            MetricSets.InE(day).ShouldBeTrue();
            MetricSets.InR(day).ShouldBeFalse();
            MetricSets.InProg(day).ShouldBeFalse();
            MetricSets.InTrab(day).ShouldBeFalse();
        }
    }

    [Fact]
    public void Without_absences_yet_EXP_is_PROG()
    {
        var day = WithoutPunches(0, Tuesday);

        MetricSets.InAut(day).ShouldBeFalse();
        MetricSets.InExp(day).ShouldBe(MetricSets.InProg(day));
    }

    [Fact]
    public void A_punch_in_force_is_valid_or_under_review_and_without_the_counts_it_is_unknown_unless_the_day_has_worked_minutes()
    {
        MetricSets.HasPunchInForce(WithoutPunches(0, Tuesday)).ShouldBe(false);
        MetricSets.HasPunchInForce(WithoutPunches(0, Tuesday) with { PunchCount = 1, PunchUnderReviewCount = 1 }).ShouldBe(true);
        MetricSets.HasPunchInForce(WithoutPunches(0, Tuesday) with { PunchCount = 1, PunchInvalidatedCount = 1 }).ShouldBe(false);
        MetricSets.HasPunchInForce(BeforeTheNewColumns(WithoutPunches(0, Tuesday))).ShouldBeNull();
        MetricSets.HasPunchInForce(BeforeTheNewColumns(Worked(0, Tuesday))).ShouldBe(true);
        // A day outside PROG is known to be outside ATT even without the counts.
        MetricSets.InAtt(BeforeTheNewColumns(WithoutPunches(0, Tuesday)) with { DayKind = DayKind.RestDay }).ShouldBe(false);
    }

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_a_day_with_only_a_ClockOut_is_in_ATT_and_ORPH_but_not_in_TRAB_and_counts_as_provisional_while_its_case_stands()
    {
        var day = OnlyClockOut(0, Tuesday);

        MetricSets.InAtt(day).ShouldBe(true);
        MetricSets.InOrph(day).ShouldBe(true);
        MetricSets.InTrab(day).ShouldBeFalse();
        MetricSets.IsProvisional(day).ShouldBeTrue();
        MetricSets.IsProvisional(day with { MissingPunchOpenCount = 0, IsIncomplete = false }).ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_when_a_correction_adds_the_ClockIn_the_day_moves_to_TRAB_and_leaves_ORPH()
    {
        var corrected = OnlyClockOut(0, Tuesday) with
        {
            EffectiveMinutes = 480,
            PunchCount = 2,
            PunchValidCount = 2,
            PunchByCorrectionCount = 1,
            MissingPunchOpenCount = 0,
            IsIncomplete = false,
            IsCorrected = true,
        };

        MetricSets.InAtt(corrected).ShouldBe(true);
        MetricSets.InOrph(corrected).ShouldBe(false);
        MetricSets.InTrab(corrected).ShouldBeTrue();
    }

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_when_a_correction_annuls_the_ClockOut_the_day_leaves_ATT()
    {
        var annulled = OnlyClockOut(0, Tuesday) with
        {
            PunchValidCount = 0,
            PunchInvalidatedCount = 1,
            MissingPunchOpenCount = 0,
            IsIncomplete = false,
            IsCorrected = true,
        };

        MetricSets.InAtt(annulled).ShouldBe(false);
        MetricSets.InOrph(annulled).ShouldBe(false);
        MetricSets.InTrab(annulled).ShouldBeFalse();
    }

    [Fact]
    public void A_date_closes_at_the_start_of_the_next_day_plus_the_longest_workday_plus_the_delay_of_absence_detection()
    {
        var day = Worked(0, new LocalDate(2027, 3, 16));
        var closesAt = At(2027, 3, 17, 22);

        Closing.ClosesAt(day).ShouldBe(closesAt);
        Closing.IsClosed(day, closesAt - Duration.FromSeconds(1)).ShouldBeFalse();
        Closing.IsClosed(day, closesAt).ShouldBeTrue();
        new EvaluationClosing(Duration.FromHours(12), Duration.FromHours(2)).ClosesAt(day).ShouldBe(At(2027, 3, 17, 14));
    }

    [Fact]
    public void A_negative_policy_of_the_closing_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new EvaluationClosing(Duration.FromHours(-1), Duration.Zero).ClosesAt(Worked(0, Tuesday)));
        Should.Throw<ArgumentOutOfRangeException>(() => new EvaluationClosing(Duration.Zero, Duration.FromHours(-1)).ClosesAt(Worked(0, Tuesday)));
    }
}
