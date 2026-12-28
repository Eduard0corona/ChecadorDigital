using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>Breaks (RN-026) and hours worked (RN-027, RN-029), with the examples of 03 and the parts of CP-01, CP-14, CP-25, CP-26 and CP-38 they own.</summary>
public sealed class WorkedTimeCalculatorTests
{
    private const string Monday = "2027-01-11";

    /// <summary>The meal of the common assumptions of 03 §15: 14:00–15:00, does not count, need not be punched.</summary>
    private static readonly PlannedBreak Meal = Planned(BreakKind.Meal, "14:00", "15:00", 60);

    [Fact]
    public void RN_026_and_RN_027_examples_a_meal_punched_from_14_00_to_15_10_does_not_count_and_overruns_by_ten_minutes()
    {
        var breakStart = BreakStart($"{Monday}T14:00");

        var time = Compute([In($"{Monday}T08:57"), breakStart, BreakEnd($"{Monday}T15:10"), Out($"{Monday}T18:05")], [Meal]);

        time.GrossMinutes.ShouldBe(548);
        time.NonComputableBreakMinutes.ShouldBe(70);
        time.ComputableBreakMinutes.ShouldBe(0);
        time.EffectiveMinutes.ShouldBe(478);
        time.DeductedBreaks.ShouldBeEmpty();
        time.Alerts.ShouldBe([new BreakOverrun(breakStart.PunchId, Meal, Duration.FromMinutes(10))]);
    }

    [Fact]
    public void RN_027_example_a_meal_not_punched_that_need_not_be_is_deducted_from_its_window()
    {
        var time = Compute([In($"{Monday}T08:57"), Out($"{Monday}T18:05")], [Meal]);

        time.EffectiveMinutes.ShouldBe(488);
        time.NonComputableBreakMinutes.ShouldBe(60);
        var deducted = time.DeductedBreaks.ShouldHaveSingleItem();
        deducted.Break.ShouldBe(Meal);
        deducted.Taken.ShouldBe([new Interval(At($"{Monday}T14:00"), At($"{Monday}T15:00"))]);
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_a_break_not_punched_that_must_be_is_not_invented_and_raises_break_not_recorded()
    {
        var required = Meal with { PunchRequired = true };

        var time = Compute([In($"{Monday}T08:57"), Out($"{Monday}T18:05")], [required]);

        time.EffectiveMinutes.ShouldBe(548);
        time.DeductedBreaks.ShouldBeEmpty();
        time.Alerts.ShouldBe([new BreakNotRecorded(required)]);
    }

    [Fact]
    public void RN_026_a_break_that_must_be_punched_raises_no_alert_if_nobody_worked_during_its_window()
    {
        var time = Compute([In($"{Monday}T08:00"), Out($"{Monday}T13:00")], [Meal with { PunchRequired = true }]);

        time.Alerts.ShouldBeEmpty();
        time.EffectiveMinutes.ShouldBe(300);
    }

    [Fact]
    public void RN_026_a_break_not_punched_that_counts_deducts_nothing()
    {
        var time = Compute([In($"{Monday}T09:00"), Out($"{Monday}T18:00")], [Meal with { Computable = true }]);

        time.EffectiveMinutes.ShouldBe(540);
        time.DeductedBreaks.ShouldBeEmpty();
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-001")]
    public void CP_01_a_night_shift_with_a_meal_the_worker_cannot_leave_counts_it_and_with_free_exit_does_not()
    {
        // Shift Mon 18-ene 22:00–Tue 05:00, meal 01:00–01:30; punches 21:55, 01:00, 01:30, 05:20 (03 §15 CP-01, the part of W_d).
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(At("2027-01-19T01:00"), At("2027-01-19T01:30")), Duration.FromMinutes(30), false, Computable: true);
        WorkdayPunch[] punches = [In("2027-01-18T21:55"), BreakStart("2027-01-19T01:00"), BreakEnd("2027-01-19T01:30"), Out("2027-01-19T05:20")];

        var cannotLeave = Compute(punches, [meal]);
        cannotLeave.EffectiveMinutes.ShouldBe(445);
        cannotLeave.ComputableBreakMinutes.ShouldBe(30);
        cannotLeave.Alerts.ShouldBeEmpty();

        var freeExit = Compute(punches, [meal with { Computable = false }]);
        freeExit.EffectiveMinutes.ShouldBe(415);
        freeExit.NonComputableBreakMinutes.ShouldBe(30);
    }

    [Fact]
    [Trait("TST", "TST-014")]
    public void CP_14_working_from_7_00_to_20_00_with_a_meal_of_30_gives_750_worked_minutes()
    {
        var meal = Planned(BreakKind.Meal, "12:00", "13:00", 30);

        var time = Compute(
            [In($"{Monday}T07:00"), BreakStart($"{Monday}T12:00"), BreakEnd($"{Monday}T12:30"), Out($"{Monday}T20:00")],
            [meal],
            expectedStart: At($"{Monday}T08:00"));

        time.EffectiveMinutes.ShouldBe(750);
        time.EarlyArrivalExcludedMinutes.ShouldBe(0);
    }

    [Fact]
    [Trait("TST", "TST-025")]
    public void CP_25_an_entry_at_8_55_and_an_exit_at_18_02_with_the_meal_not_punched_give_487()
    {
        Compute([In($"{Monday}T08:55"), Out($"{Monday}T18:02")], [Meal]).EffectiveMinutes.ShouldBe(487);
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public void CP_26_an_exit_resolved_by_the_employer_gives_480_disputed_minutes()
    {
        var time = Compute([In($"{Monday}T09:00"), Punch(PunchTypeCode.ClockOut, $"{Monday}T18:00", corrected: true, disputed: true)], [Meal]);

        time.EffectiveMinutes.ShouldBe(480);
        time.DisputedMinutes.ShouldBe(480);
        time.ProvisionalMinutes.ShouldBe(0);
    }

    [Fact]
    [Trait("TST", "TST-038")]
    public void CP_38_b_two_breaks_to_nurse_count_sixty_minutes_and_do_not_overrun()
    {
        PlannedBreak[] nursing =
        [
            Planned(BreakKind.Lactation, "11:00", "11:30", 30) with { Computable = false },
            Planned(BreakKind.Lactation, "16:00", "16:30", 30) with { Computable = false },
        ];

        var time = Compute(
            [
                In($"{Monday}T09:00"),
                BreakStart($"{Monday}T11:00", type: BreakKind.Lactation), BreakEnd($"{Monday}T11:30"),
                BreakStart($"{Monday}T16:00", type: BreakKind.Lactation), BreakEnd($"{Monday}T16:30"),
                Out($"{Monday}T18:00"),
            ],
            nursing);

        time.ComputableBreakMinutes.ShouldBe(60);
        time.NonComputableBreakMinutes.ShouldBe(0);
        time.EffectiveMinutes.ShouldBe(540);
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_a_break_to_nurse_counts_even_if_the_schedule_does_not_plan_it_and_another_unplanned_type_does_not()
    {
        var nursing = Compute([In($"{Monday}T09:00"), BreakStart($"{Monday}T11:00", type: BreakKind.Lactation), BreakEnd($"{Monday}T11:30"), Out($"{Monday}T13:00")], []);
        nursing.EffectiveMinutes.ShouldBe(240);
        nursing.ComputableBreakMinutes.ShouldBe(30);

        var personal = Compute([In($"{Monday}T09:00"), BreakStart($"{Monday}T11:00", type: BreakKind.Personal), BreakEnd($"{Monday}T11:30"), Out($"{Monday}T13:00")], [Meal]);
        personal.EffectiveMinutes.ShouldBe(210);
        personal.NonComputableBreakMinutes.ShouldBe(30);
        personal.Alerts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(5, 5)]
    [InlineData(10, 0)]
    [InlineData(15, 0)]
    public void RN_026_the_overrun_subtracts_the_grace_and_exists_only_above_zero(int graceMinutes, int overMinutes)
    {
        var breakStart = BreakStart($"{Monday}T14:00");

        var time = Compute(
            [In($"{Monday}T09:00"), breakStart, BreakEnd($"{Monday}T15:10"), Out($"{Monday}T18:00")],
            [Meal],
            rules: WorkedTimeRules.Defaults with { BreakOverrunGrace = Duration.FromMinutes(graceMinutes) });

        time.Alerts.ShouldBe(overMinutes == 0 ? [] : [new BreakOverrun(breakStart.PunchId, Meal, Duration.FromMinutes(overMinutes))]);
        time.EffectiveMinutes.ShouldBe(470);
    }

    [Fact]
    public void RN_026_a_break_not_punched_deducts_only_the_time_worked_in_its_window()
    {
        var time = Compute([In($"{Monday}T08:00"), Out($"{Monday}T14:20")], [Meal]);

        time.DeductedBreaks.ShouldHaveSingleItem().Duration.ShouldBe(Duration.FromMinutes(20));
        time.EffectiveMinutes.ShouldBe(360);
    }

    [Fact]
    public void RN_026_two_breaks_not_punched_with_the_same_window_take_consecutive_parts()
    {
        var rest = Planned(BreakKind.Rest, "14:00", "15:00", 15);
        var meal = Planned(BreakKind.Meal, "14:00", "15:00", 30);

        var time = Compute([In($"{Monday}T09:00"), Out($"{Monday}T18:00")], [rest, meal]);

        time.DeductedBreaks.Select(static deducted => deducted.Taken.ShouldHaveSingleItem()).ShouldBe(
            [new Interval(At($"{Monday}T14:00"), At($"{Monday}T14:15")), new Interval(At($"{Monday}T14:15"), At($"{Monday}T14:45"))]);
        time.NonComputableBreakMinutes.ShouldBe(45);
        time.EffectiveMinutes.ShouldBe(495);
    }

    [Fact]
    public void RN_026_a_break_not_punched_never_deducts_the_time_of_a_break_taken_twice()
    {
        // A rest that does not count is punched from 14:00 to 14:10 inside the window of the meal; the meal takes only the 50 minutes left.
        var time = Compute(
            [In($"{Monday}T09:00"), BreakStart($"{Monday}T14:00", type: BreakKind.Rest), BreakEnd($"{Monday}T14:10"), Out($"{Monday}T18:00")],
            [Meal]);

        time.DeductedBreaks.ShouldHaveSingleItem().Duration.ShouldBe(Duration.FromMinutes(50));
        time.NonComputableBreakMinutes.ShouldBe(60);
        time.EffectiveMinutes.ShouldBe(480);
    }

    [Fact]
    public void RN_026_a_meal_punched_outside_its_window_is_still_the_meal_of_the_schedule()
    {
        var time = Compute([In($"{Monday}T09:00"), BreakStart($"{Monday}T12:00"), BreakEnd($"{Monday}T12:30"), Out($"{Monday}T18:00")], [Meal]);

        time.DeductedBreaks.ShouldBeEmpty();
        time.NonComputableBreakMinutes.ShouldBe(30);
        time.EffectiveMinutes.ShouldBe(510);
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_a_break_taken_is_matched_with_the_break_of_its_type_whose_window_it_overlaps()
    {
        var morning = Planned(BreakKind.Rest, "11:00", "11:15", 15);
        var afternoon = Planned(BreakKind.Rest, "17:00", "17:15", 15);
        var breakStart = BreakStart($"{Monday}T17:02", type: BreakKind.Rest);

        var time = Compute([In($"{Monday}T09:00"), breakStart, BreakEnd($"{Monday}T17:20"), Out($"{Monday}T18:00")], [morning, afternoon]);

        // The morning rest was not punched: deducted. The afternoon one lasted 18 minutes of 15: overrun of 3.
        time.DeductedBreaks.ShouldHaveSingleItem().Break.ShouldBe(morning);
        time.Alerts.ShouldBe([new BreakOverrun(breakStart.PunchId, afternoon, Duration.FromMinutes(3))]);
        time.NonComputableBreakMinutes.ShouldBe(33);
    }

    [Fact]
    public void RN_026_the_overlap_decides_before_the_nearest_start()
    {
        // The rest taken from 12:00 to 12:15 lies inside the wide window (10:00–14:00), whose start is farther than that of the narrow one (13:50).
        var wide = Planned(BreakKind.Rest, "10:00", "14:00", 15);
        var narrow = Planned(BreakKind.Rest, "13:50", "14:10", 15);

        var time = Compute(
            [In($"{Monday}T09:00"), BreakStart($"{Monday}T12:00", type: BreakKind.Rest), BreakEnd($"{Monday}T12:15"), Out($"{Monday}T18:00")],
            [wide, narrow]);

        time.DeductedBreaks.ShouldHaveSingleItem().Break.ShouldBe(narrow);
    }

    [Fact]
    public void RN_026_without_overlap_a_break_taken_is_matched_with_the_window_that_starts_nearest()
    {
        var morning = Planned(BreakKind.Rest, "11:00", "11:15", 15);
        var afternoon = Planned(BreakKind.Rest, "17:00", "17:15", 15);

        var time = Compute(
            [In($"{Monday}T09:00"), BreakStart($"{Monday}T16:00", type: BreakKind.Rest), BreakEnd($"{Monday}T16:10"), Out($"{Monday}T18:00")],
            [morning, afternoon]);

        time.DeductedBreaks.ShouldHaveSingleItem().Break.ShouldBe(morning);
    }

    [Theory]
    [InlineData(true, 0, 570)]
    [InlineData(false, 30, 540)]
    public void RN_027_the_time_before_the_expected_start_counts_unless_the_policy_excludes_it(bool earlyArrivalCounts, int excluded, int effective)
    {
        var time = Compute(
            [In($"{Monday}T08:30"), Out($"{Monday}T18:00")],
            [],
            expectedStart: At($"{Monday}T09:00"),
            rules: WorkedTimeRules.Defaults with { EarlyArrivalCounts = earlyArrivalCounts });

        time.EarlyArrivalExcludedMinutes.ShouldBe(excluded);
        time.EffectiveMinutes.ShouldBe(effective);
    }

    [Fact]
    public void RN_027_overtime_authorized_beforehand_keeps_its_part_of_the_early_time()
    {
        var plan = new WorkedTimePlan([Meal], At($"{Monday}T09:00"), [new Interval(At($"{Monday}T08:30"), At($"{Monday}T08:45"))]);
        var pairing = Pair([In($"{Monday}T08:30"), Out($"{Monday}T18:00")]);

        var time = WorkedTimeCalculator.Compute(pairing, plan, WorkedTimeRules.Defaults with { EarlyArrivalCounts = false });

        time.EarlyArrivalExcludedMinutes.ShouldBe(15);
        time.NonComputableBreakMinutes.ShouldBe(60);
        time.EffectiveMinutes.ShouldBe(570 - 60 - 15);
    }

    [Fact]
    public void RN_044_without_a_schedule_no_break_is_deducted_and_no_early_time_is_excluded()
    {
        var pairing = Pair([In($"{Monday}T08:30"), Out($"{Monday}T18:00")]);

        var time = WorkedTimeCalculator.Compute(pairing, WorkedTimePlan.Unscheduled, WorkedTimeRules.Defaults with { EarlyArrivalCounts = false });

        time.EffectiveMinutes.ShouldBe(570);
        time.EarlyArrivalExcludedMinutes.ShouldBe(0);
    }

    [Fact]
    public void RN_027_the_provisional_minutes_are_those_a_segment_under_review_adds_after_its_breaks()
    {
        // Split day: the morning segment has an entry under review; the meal of 14:00–15:00 falls between the segments and deducts nothing.
        var time = Compute(
            [In($"{Monday}T09:00", PunchStatusCode.UnderReview), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), Out($"{Monday}T18:00")],
            [Meal]);

        time.EffectiveMinutes.ShouldBe(480);
        time.ProvisionalMinutes.ShouldBe(300);
        time.DisputedMinutes.ShouldBe(0);

        var withRest = Compute(
            [In($"{Monday}T09:00", PunchStatusCode.UnderReview), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), Out($"{Monday}T18:00")],
            [Planned(BreakKind.Rest, "11:00", "11:15", 15)]);
        withRest.ProvisionalMinutes.ShouldBe(285);
    }

    [Fact]
    public void P_2_an_open_segment_adds_nothing_and_neither_do_its_breaks()
    {
        var time = Compute([In($"{Monday}T09:00"), BreakStart($"{Monday}T14:00"), BreakEnd($"{Monday}T15:00")], [Meal]);

        time.Gross.ShouldBe(Duration.Zero);
        time.Effective.ShouldBe(Duration.Zero);
        time.ComputableBreaks.ShouldBe(Duration.Zero);
        time.NonComputableBreaks.ShouldBe(Duration.Zero);
        time.DeductedBreaks.ShouldBeEmpty();
        time.EffectiveIntervals.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RN_026_a_break_without_its_type_over_a_break_of_the_schedule_is_neither_deducted_nor_credited_as_it_and_leaves_it_pending(bool computable)
    {
        // The meal of the schedule, 14:00–15:00, need not be punched. Whether it counts or not, the break without its type is not that meal (SUPUESTO of
        // RN-026 "Pausa sin clasificar"): its 45 minutes stay in W_d as provisional, and the meal is neither deducted over the rest of its window nor credited.
        var meal = Meal with { Computable = computable };
        var untyped = BreakStart($"{Monday}T14:00") with { BreakType = null };

        var time = Compute([In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T14:45"), Out($"{Monday}T18:00")], [meal]);

        time.DeductedBreaks.ShouldBeEmpty();
        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe([meal]);
        (time.NonComputableBreakMinutes, time.ComputableBreakMinutes, time.UnclassifiedBreakMinutes).ShouldBe((0, 0, 45));
        time.EffectiveMinutes.ShouldBe(540);
        time.ProvisionalMinutes.ShouldBe(45);
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_a_break_without_its_type_leaves_pending_only_the_break_of_the_schedule_it_overlaps_and_never_overruns_it()
    {
        var rest = Planned(BreakKind.Rest, "11:00", "11:15", 15);
        var untyped = BreakStart($"{Monday}T14:00") with { BreakType = null };

        var time = Compute([In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T15:10"), Out($"{Monday}T18:00")], [rest, Meal]);

        // It overlaps the meal, not the rest: the rest was not punched and is deducted as before; the meal is pending, and 70 minutes against its 60 are
        // not an overrun of a break whose type nobody gave.
        time.DeductedBreaks.ShouldHaveSingleItem().Break.ShouldBe(rest);
        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe([Meal]);
        time.Alerts.ShouldBeEmpty();
        (time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes, time.EffectiveMinutes).ShouldBe((15, 70, 525));
    }

    [Theory]
    [InlineData(false, 60, 480)]
    [InlineData(true, 0, 540)]
    public void RN_026_a_break_without_its_type_that_does_not_overlap_the_window_leaves_the_meal_unpunched_so_it_is_deducted_or_alerted(
        bool punchRequired, int nonComputable, int effective)
    {
        // A break without its type of 5 minutes at 10:00, four hours before the meal of 14:00–15:00, which nobody punched: the meal follows the rule as
        // before, and the 5 minutes are neither deducted nor credited.
        var meal = Meal with { PunchRequired = punchRequired };
        var untyped = BreakStart($"{Monday}T10:00") with { BreakType = null };

        var time = Compute([In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T10:05"), Out($"{Monday}T18:00")], [meal]);

        time.NonComputableBreakMinutes.ShouldBe(nonComputable);
        time.EffectiveMinutes.ShouldBe(effective);
        (time.UnclassifiedBreakMinutes, time.ProvisionalMinutes).ShouldBe((5, 5));
        time.PendingBreaks.ShouldBeEmpty();
        if (punchRequired)
        {
            time.DeductedBreaks.ShouldBeEmpty();
            time.Alerts.ShouldBe([new BreakNotRecorded(meal)]);
        }
        else
        {
            time.DeductedBreaks.ShouldHaveSingleItem().Break.ShouldBe(meal);
            time.Alerts.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(true, 85, 455)]
    [InlineData(false, 80, 460)]
    public void RN_026_the_break_that_overlaps_the_window_takes_the_meal_even_if_another_break_came_first_so_its_overrun_is_not_lost(
        bool earlierTyped, int nonComputable, int effective)
    {
        // A break of 5 minutes at 11:00, with or without the type Meal, and the real meal from 14:00 to 15:20. Without its type, the earlier one is not
        // deducted (RN-026 "Pausa sin clasificar").
        var earlier = BreakStart($"{Monday}T11:00") with { BreakType = earlierTyped ? BreakKind.Meal : null };
        var meal = BreakStart($"{Monday}T14:00");

        var time = Compute(
            [In($"{Monday}T09:00"), earlier, BreakEnd($"{Monday}T11:05"), meal, BreakEnd($"{Monday}T15:20"), Out($"{Monday}T18:00")], [Meal]);

        time.Alerts.ShouldBe([new BreakOverrun(meal.PunchId, Meal, Duration.FromMinutes(20))]);
        time.DeductedBreaks.ShouldBeEmpty();
        time.PendingBreaks.ShouldBeEmpty();
        time.NonComputableBreakMinutes.ShouldBe(nonComputable);
        time.EffectiveMinutes.ShouldBe(effective);
    }

    [Fact]
    public void RN_026_a_break_with_its_type_takes_the_break_of_the_schedule_before_one_without_its_type_that_overlaps_it_more()
    {
        // Without its type from 14:00 to 14:50, over the window; with the type Meal from 15:00 to 16:10, after it: the meal is the one with its type, so it
        // is not pending, and the break without its type is neither deducted nor part of its overrun.
        var untyped = BreakStart($"{Monday}T14:00") with { BreakType = null };
        var typed = BreakStart($"{Monday}T15:00");

        var time = Compute(
            [In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T14:50"), typed, BreakEnd($"{Monday}T16:10"), Out($"{Monday}T18:00")], [Meal]);

        time.Alerts.ShouldBe([new BreakOverrun(typed.PunchId, Meal, Duration.FromMinutes(10))]);
        time.PendingBreaks.ShouldBeEmpty();
        (time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes).ShouldBe((70, 50));
    }

    [Fact]
    public void RN_026_a_break_with_its_type_counts_if_the_break_of_its_type_counts_even_with_others_in_the_schedule_that_do_not()
    {
        // A rest of 11:00–11:15 that counts and the meal of 14:00–15:00 that does not: the rest taken counts, the meal not punched is deducted.
        var rest = Planned(BreakKind.Rest, "11:00", "11:15", 15) with { Computable = true };
        var restTaken = BreakStart($"{Monday}T11:00") with { BreakType = BreakKind.Rest };

        var time = Compute([In($"{Monday}T09:00"), restTaken, BreakEnd($"{Monday}T11:15"), Out($"{Monday}T18:00")], [rest, Meal]);

        time.ComputableBreakMinutes.ShouldBe(15);
        time.NonComputableBreakMinutes.ShouldBe(60);
        time.EffectiveMinutes.ShouldBe(480);
    }

    [Fact]
    public void RN_026_a_break_of_the_schedule_matches_one_break_taken_the_one_that_overlaps_it_most()
    {
        // Two meals over the window of 14:00–15:00: 14:00–14:30 overlaps it 30 minutes and takes it; 14:35–15:50 overlaps it 25 and is not its overrun.
        var first = BreakStart($"{Monday}T14:00");
        var second = BreakStart($"{Monday}T14:35");

        var time = Compute(
            [In($"{Monday}T09:00"), first, BreakEnd($"{Monday}T14:30"), second, BreakEnd($"{Monday}T15:50"), Out($"{Monday}T18:00")], [Meal]);

        time.Alerts.ShouldBeEmpty();
        time.NonComputableBreakMinutes.ShouldBe(105);
    }

    [Theory]
    [InlineData("14:45", true, 330)]
    [InlineData("15:30", false, 300)]
    public void RN_026_a_break_without_its_type_and_without_its_end_reserves_the_window_that_contains_its_start_and_invents_no_time(
        string breakStart, bool pending, int effective)
    {
        // 09:00–14:30 worked and closed, then an open segment with a break without its type and without its end: the meal is deducted over 14:00–14:30
        // unless that break, inside its window, left it pending. The open break has no duration and no end is invented for it (P-2).
        var untyped = BreakStart($"{Monday}T{breakStart}") with { BreakType = null };

        var time = Compute([In($"{Monday}T09:00"), Out($"{Monday}T14:30"), In($"{Monday}T14:40"), untyped], [Meal]);

        time.EffectiveMinutes.ShouldBe(effective);
        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe(pending ? [Meal] : []);
        time.Unclassified.ShouldBeEmpty();
        (time.UnclassifiedBreaks, time.Provisional).ShouldBe((Duration.Zero, Duration.Zero));
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_a_break_to_nurse_of_the_schedule_always_counts_unpunched_and_one_taken_without_its_type_is_not_credited_as_it_nor_deducted()
    {
        // Art. 170 fr. IV: even if the schedule says it does not count.
        var nursing = Planned(BreakKind.Lactation, "11:00", "11:30", 30);

        var unpunched = Compute([In($"{Monday}T09:00"), Out($"{Monday}T18:00")], [nursing]);
        unpunched.DeductedBreaks.ShouldBeEmpty();
        unpunched.EffectiveMinutes.ShouldBe(540);

        // Without its type it is no break to nurse (no type is invented), but W_d keeps its time until HR classifies it.
        var untyped = BreakStart($"{Monday}T11:00") with { BreakType = null };
        var taken = Compute([In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T11:30"), Out($"{Monday}T18:00")], [nursing]);
        (taken.ComputableBreakMinutes, taken.UnclassifiedBreakMinutes).ShouldBe((0, 30));
        taken.PendingBreaks.Select(static pending => pending.Break).ShouldBe([nursing]);
        taken.EffectiveMinutes.ShouldBe(540);
    }

    [Fact]
    public void RN_026_without_a_schedule_a_break_without_its_type_is_neither_deducted_nor_credited_and_is_provisional()
    {
        // RN-026 "Pausa sin clasificar" (SUPUESTO until docs PR #563 merges): the segment of 08:00–16:00 keeps its 480 minutes, and the 30 of the break
        // are shown apart, as provisional, not as work credited for good.
        var untyped = Untyped("12:00");

        var time = Compute([In($"{Monday}T08:00"), untyped, BreakEnd($"{Monday}T12:30"), Out($"{Monday}T16:00")], []);

        (time.EffectiveMinutes, time.NonComputableBreakMinutes, time.ComputableBreakMinutes).ShouldBe((480, 0, 0));
        (time.UnclassifiedBreakMinutes, time.ProvisionalMinutes).ShouldBe((30, 30));
        time.Unclassified.ShouldBe([new UnclassifiedBreak(untyped.PunchId, new Interval(At($"{Monday}T12:00"), At($"{Monday}T12:30")))]);
        time.PendingBreaks.ShouldBeEmpty();
        time.DeductedBreaks.ShouldBeEmpty();
        time.Alerts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RN_026_ten_minutes_without_a_type_inside_a_meal_of_thirty_leave_it_pending_and_deduct_nothing_of_its_window(bool punchRequired)
    {
        // The meal of 12:00–12:30 does not count. Ten minutes without a type inside it do not allow deducting the other twenty, nor imputing thirty, nor
        // saying the meal was not recorded.
        var meal = Planned(BreakKind.Meal, "12:00", "12:30", 30) with { PunchRequired = punchRequired };

        var time = Compute([In($"{Monday}T08:00"), Untyped("12:10"), BreakEnd($"{Monday}T12:20"), Out($"{Monday}T16:00")], [meal]);

        (time.EffectiveMinutes, time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes, time.ProvisionalMinutes).ShouldBe((480, 0, 10, 10));
        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe([meal]);
        time.DeductedBreaks.ShouldBeEmpty();
        time.Alerts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RN_026_a_break_without_its_type_that_covers_a_window_exactly_is_not_that_break_and_its_type_is_not_invented(bool computable)
    {
        var meal = Planned(BreakKind.Meal, "12:00", "12:30", 30) with { Computable = computable };

        var time = Compute([In($"{Monday}T08:00"), Untyped("12:00"), BreakEnd($"{Monday}T12:30"), Out($"{Monday}T16:00")], [meal]);

        (time.ComputableBreakMinutes, time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes, time.EffectiveMinutes).ShouldBe((0, 0, 30, 480));
        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe([meal]);
    }

    [Fact]
    public void RN_026_every_break_of_the_schedule_a_break_without_its_type_overlaps_is_pending_in_the_order_of_its_window_and_none_is_deducted()
    {
        // Two windows that overlap each other, both overlapped by the break: no type is chosen by a tie-break and nothing is deducted twice, or once.
        var rest = Planned(BreakKind.Rest, "12:15", "12:45", 15);
        var meal = Planned(BreakKind.Meal, "12:00", "13:00", 30);

        var time = Compute([In($"{Monday}T08:00"), Untyped("12:10"), BreakEnd($"{Monday}T12:20"), Out($"{Monday}T16:00")], [rest, meal]);

        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe([meal, rest]);
        time.DeductedBreaks.ShouldBeEmpty();
        (time.EffectiveMinutes, time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes).ShouldBe((480, 0, 10));
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_one_break_without_its_type_that_reserves_two_windows_is_listed_by_both_with_their_ordinals_in_the_plan()
    {
        // The plan has the rest first (ordinal 0) and the meal second (ordinal 1); the meal opens earlier, so it is listed first.
        var rest = Planned(BreakKind.Rest, "12:15", "12:45", 15);
        var meal = Planned(BreakKind.Meal, "12:00", "13:00", 30);
        var untyped = Untyped("12:10");

        var time = Compute([In($"{Monday}T08:00"), untyped, BreakEnd($"{Monday}T12:20"), Out($"{Monday}T16:00")], [rest, meal]);

        time.PendingBreaks.Select(static pending => (pending.Break, pending.Ordinal)).ShouldBe([(meal, 1), (rest, 0)]);
        time.PendingBreaks.ShouldAllBe(pending => pending.ReservedBy.SequenceEqual(new[] { untyped.PunchId }));
    }

    [Fact]
    public void RN_026_two_breaks_without_their_type_that_reserve_the_same_window_are_both_kept_by_their_instant_and_not_by_their_id()
    {
        // The later break is created first, so its id is the smaller one: the order of the instants decides, then the id.
        var meal = Planned(BreakKind.Meal, "12:00", "13:00", 30);
        var later = Untyped("12:40");
        var earlier = Untyped("12:05");

        var time = Compute(
            [In($"{Monday}T08:00"), earlier, BreakEnd($"{Monday}T12:10"), later, BreakEnd($"{Monday}T12:50"), Out($"{Monday}T16:00")], [meal]);

        var pending = time.PendingBreaks.ShouldHaveSingleItem();
        (pending.Break, pending.Ordinal).ShouldBe((meal, 0));
        pending.ReservedBy.ShouldBe([earlier.PunchId, later.PunchId]);
        later.PunchId.CompareTo(earlier.PunchId).ShouldBeLessThan(0);
        time.DeductedBreaks.ShouldBeEmpty();
        (time.UnclassifiedBreakMinutes, time.EffectiveMinutes).ShouldBe((15, 480));
    }

    [Fact]
    public void RN_026_a_break_with_its_type_that_matches_without_doubt_is_deducted_as_before()
    {
        var meal = Planned(BreakKind.Meal, "12:00", "12:30", 30);

        var time = Compute(
            [In($"{Monday}T08:00"), BreakStart($"{Monday}T12:00", type: BreakKind.Meal), BreakEnd($"{Monday}T12:30"), Out($"{Monday}T16:00")], [meal]);

        (time.EffectiveMinutes, time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes, time.ProvisionalMinutes).ShouldBe((450, 30, 0, 0));
        time.PendingBreaks.ShouldBeEmpty();
        time.Unclassified.ShouldBeEmpty();
        time.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void RN_026_a_break_without_its_type_never_reserves_a_break_of_the_schedule_a_break_with_its_type_took_nor_joins_its_overrun()
    {
        // The meal of 12:00–13:00 (30 minutes) is taken with its type from 12:00 to 12:30; right after it, 20 minutes without a type inside its window.
        var meal = Planned(BreakKind.Meal, "12:00", "13:00", 30);
        var untyped = Untyped("12:30");

        var time = Compute(
            [In($"{Monday}T08:00"), BreakStart($"{Monday}T12:00", type: BreakKind.Meal), BreakEnd($"{Monday}T12:30"), untyped, BreakEnd($"{Monday}T12:50"),
             Out($"{Monday}T16:00")],
            [meal]);

        time.PendingBreaks.ShouldBeEmpty();
        time.Alerts.ShouldBeEmpty("the 20 minutes without a type are not an overrun of the meal");
        time.DeductedBreaks.ShouldBeEmpty();
        (time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes, time.EffectiveMinutes).ShouldBe((30, 20, 450));
        time.Unclassified.ShouldHaveSingleItem().BreakStartPunchId.ShouldBe(untyped.PunchId);
    }

    [Fact]
    public void RN_026_a_break_of_the_schedule_no_break_without_its_type_touches_is_deducted_as_before()
    {
        var meal = Planned(BreakKind.Meal, "14:00", "14:30", 30);

        var time = Compute([In($"{Monday}T08:00"), Untyped("10:00"), BreakEnd($"{Monday}T10:10"), Out($"{Monday}T16:00")], [meal]);

        var deducted = time.DeductedBreaks.ShouldHaveSingleItem();
        deducted.Break.ShouldBe(meal);
        deducted.Taken.ShouldBe([new Interval(At($"{Monday}T14:00"), At($"{Monday}T14:30"))]);
        time.PendingBreaks.ShouldBeEmpty();
        (time.EffectiveMinutes, time.NonComputableBreakMinutes, time.UnclassifiedBreakMinutes, time.ProvisionalMinutes).ShouldBe((450, 30, 10, 10));
    }

    [Fact]
    public void RN_026_and_RN_027_a_break_without_its_type_inside_a_segment_under_review_is_provisional_once()
    {
        // The union of the instants, not the sum of the counters: 480 provisional, not 510.
        var whole = Compute(
            [In($"{Monday}T08:00", PunchStatusCode.UnderReview), Untyped("12:00"), BreakEnd($"{Monday}T12:30"), Out($"{Monday}T16:00")], []);
        (whole.EffectiveMinutes, whole.ProvisionalMinutes, whole.UnclassifiedBreakMinutes).ShouldBe((480, 480, 30));

        // Split day: 240 of the morning under review plus the 30 without a type of the afternoon, which is not under review.
        var split = Compute(
            [
                In($"{Monday}T08:00", PunchStatusCode.UnderReview), Out($"{Monday}T12:00"),
                In($"{Monday}T13:00"), Untyped("14:00"), BreakEnd($"{Monday}T14:30"), Out($"{Monday}T16:00"),
            ],
            []);
        (split.EffectiveMinutes, split.ProvisionalMinutes).ShouldBe((420, 270));
    }

    [Fact]
    public void RN_027_the_early_time_excluded_from_a_break_without_its_type_is_excluded_once_and_the_identity_holds()
    {
        // Expected start 09:00 and early_arrival_counts = false: 08:30–09:00 of the break without its type falls in the early time, which excludes it once;
        // 09:00–09:30 stays in W_d as provisional.
        var time = Compute(
            [In($"{Monday}T08:00"), Untyped("08:30"), BreakEnd($"{Monday}T09:30"), Out($"{Monday}T16:00")],
            [],
            expectedStart: At($"{Monday}T09:00"),
            rules: WorkedTimeRules.Defaults with { EarlyArrivalCounts = false });

        (time.GrossMinutes, time.EarlyArrivalExcludedMinutes, time.NonComputableBreakMinutes, time.EffectiveMinutes).ShouldBe((480, 60, 0, 420));
        (time.Effective + time.NonComputableBreaks + time.EarlyArrivalExcluded).ShouldBe(time.Gross);
        (time.UnclassifiedBreakMinutes, time.ProvisionalMinutes).ShouldBe((60, 30));
    }

    [Fact]
    public void RN_026_a_break_without_its_type_longer_than_the_window_is_no_overrun()
    {
        var meal = Planned(BreakKind.Meal, "12:00", "12:30", 30);

        var time = Compute([In($"{Monday}T08:00"), Untyped("11:50"), BreakEnd($"{Monday}T12:50"), Out($"{Monday}T16:00")], [meal]);

        time.Alerts.ShouldBeEmpty();
        time.PendingBreaks.Select(static pending => pending.Break).ShouldBe([meal]);
        (time.EffectiveMinutes, time.UnclassifiedBreakMinutes).ShouldBe((480, 60));
    }

    [Fact]
    [Trait("INV", "INV-06")]
    public void INV_06_the_floor_to_minutes_is_taken_once_on_the_total()
    {
        // 59:20 and 30:50: the floors of the parts add 89, the floor of the total is 90, and W_d uses the second.
        var first = Punch(PunchTypeCode.ClockIn, $"{Monday}T09:00") with { At = At($"{Monday}T09:00") + Duration.FromSeconds(40) };
        var second = Punch(PunchTypeCode.ClockOut, $"{Monday}T10:00");
        var third = Punch(PunchTypeCode.ClockIn, $"{Monday}T10:30");
        var fourth = Punch(PunchTypeCode.ClockOut, $"{Monday}T11:00") with { At = At($"{Monday}T11:00") + Duration.FromSeconds(50) };

        var time = Compute([first, second, third, fourth], []);

        var parts = time.EffectiveIntervals.Sum(static interval => WorkdayMinutes.Of(interval.Duration));
        parts.ShouldBe(89);
        time.EffectiveMinutes.ShouldBe(90);
        time.Effective.ShouldBe(Duration.FromMinutes(90) + Duration.FromSeconds(10));
    }

    [Fact]
    public void A_negative_grace_or_a_break_of_the_schedule_that_does_not_last_or_has_no_end_is_refused()
    {
        var pairing = Pair([In($"{Monday}T09:00"), Out($"{Monday}T18:00")]);

        Should.Throw<ArgumentException>(() => WorkedTimeCalculator.Compute(
            pairing, WorkedTimePlan.Unscheduled, WorkedTimeRules.Defaults with { BreakOverrunGrace = Duration.FromMinutes(-1) }));
        Should.Throw<ArgumentException>(() => WorkedTimeCalculator.Compute(
            pairing, new WorkedTimePlan([Meal with { Expected = Duration.Zero }], null, []), WorkedTimeRules.Defaults));
        Should.Throw<ArgumentException>(() => WorkedTimeCalculator.Compute(
            pairing, new WorkedTimePlan([Meal with { Window = new Interval(At($"{Monday}T14:00"), null) }], null, []), WorkedTimeRules.Defaults));
        Should.Throw<ArgumentException>(() => WorkedTimeCalculator.Compute(
            pairing, new WorkedTimePlan([Meal with { Type = (BreakKind)9 }], null, []), WorkedTimeRules.Defaults));
        Should.Throw<ArgumentOutOfRangeException>(() => WorkdayMinutes.Of(Duration.FromSeconds(-1)));
    }

    private static PlannedBreak Planned(BreakKind type, string from, string to, int expectedMinutes) =>
        new(type, new Interval(At($"{Monday}T{from}"), At($"{Monday}T{to}")), Duration.FromMinutes(expectedMinutes), PunchRequired: false, Computable: false);

    /// <summary>A <c>BreakStart</c> without its type (<c>BreakType</c> null): a "pausa sin clasificar" (RN-026).</summary>
    private static WorkdayPunch Untyped(string time) => BreakStart($"{Monday}T{time}") with { BreakType = null };

    private static WorkedTime Compute(WorkdayPunch[] punches, PlannedBreak[] breaks, Instant? expectedStart = null, WorkedTimeRules? rules = null) =>
        WorkedTimeCalculator.Compute(Pair(punches), new WorkedTimePlan(breaks, expectedStart, []), rules ?? WorkedTimeRules.Defaults);
}
