using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The calculation of the workdays (BLK-F1-016): the classification (RN-045), the daily limit (RN-046), the open workday (RN-005), the flags (RN-030,
/// RN-031, RN-241) and the columns of ENT-WorkdayRecord that come from the day and its schedule.
/// </summary>
public sealed class WorkdayCalculatorTests
{
    private const string Monday = "2027-01-18";
    private const string Tuesday = "2027-01-19";

    private static readonly Instant Later = Punches.At("2027-02-01T00:00");
    private static readonly DateTimeZone Mazatlan = DateTimeZoneProviders.Tzdb["America/Mazatlan"];

    [Theory]
    [InlineData("2027-01-18T06:00", "2027-01-18T14:00", false, WorkdayType.Day, 0, 480, 480)]
    [InlineData("2027-01-18T15:00", "2027-01-18T22:30", false, WorkdayType.Mixed, 150, 450, 450)]
    [InlineData("2027-01-18T17:00", "2027-01-19T00:30", false, WorkdayType.Night, 270, 450, 420)]
    [InlineData("2027-01-18T18:00", "2027-01-19T01:00", false, WorkdayType.Night, 300, 420, 420)]
    [InlineData("2027-01-18T05:00", "2027-01-18T13:00", false, WorkdayType.Mixed, 60, 480, 450)]
    [InlineData("2027-01-18T06:00", "2027-01-18T14:00", true, WorkdayType.Day, 0, 480, 480)]
    [InlineData("2027-01-18T15:00", "2027-01-18T22:30", true, WorkdayType.Mixed, 150, 450, 450)]
    [InlineData("2027-01-18T17:00", "2027-01-19T00:30", true, WorkdayType.Night, 270, 450, 420)]
    [InlineData("2027-01-18T18:00", "2027-01-19T01:00", true, WorkdayType.Night, 300, 420, 420)]
    [InlineData("2027-01-18T05:00", "2027-01-18T13:00", true, WorkdayType.Mixed, 60, 480, 450)]
    public void RN_045_and_RN_046_examples_the_classification_and_the_daily_limit_with_or_without_the_same_schedule(
        string entry, string exit, bool scheduled, WorkdayType type, int night, int worked, int limit)
    {
        var shift = Shift((entry, exit));
        var days = scheduled ? Week(Monday, Tuesday, (Monday, shift)) : Week(Monday, Tuesday);

        var result = Calculate(days, Later, In(entry), Out(exit)).ShouldHaveSingleItem();

        result.Actual.ShouldBe(new WorkdayClassification(type, Duration.FromMinutes(worked), Duration.FromMinutes(night)));
        result.ActualWorkdayType.ShouldBe(type);
        result.WorkdayType.ShouldBe(type);
        result.DailyLimitMinutes.ShouldBe(limit);
        result.Time.EffectiveMinutes.ShouldBe(worked);
        result.Scheduled.ShouldBe(scheduled ? shift : null);
    }

    [Fact]
    public void RN_045_the_schedule_governs_so_the_overtime_of_the_evening_does_not_turn_a_day_workday_into_a_mixed_one()
    {
        var shift = Shift(($"{Monday}T06:00", $"{Monday}T14:00"));

        var result = Calculate(Week(Monday, Monday, (Monday, shift)), Later, In($"{Monday}T06:00"), Out($"{Monday}T21:00")).ShouldHaveSingleItem();

        result.WorkdayType.ShouldBe(WorkdayType.Day);
        result.ActualWorkdayType.ShouldBe(WorkdayType.Mixed);
        result.Actual.Night.ShouldBe(Duration.FromHours(1));
        result.DailyLimitMinutes.ShouldBe(480);
    }

    [Fact]
    public void RN_045_a_night_schedule_governs_even_if_the_worker_only_worked_its_first_hours_of_day()
    {
        var shift = Shift(($"{Monday}T18:00", $"{Tuesday}T02:00"));

        var result = Calculate(Week(Monday, Tuesday, (Monday, shift)), Later, In($"{Monday}T18:00"), Out($"{Monday}T20:00")).ShouldHaveSingleItem();

        result.WorkdayType.ShouldBe(WorkdayType.Night);
        result.ActualWorkdayType.ShouldBe(WorkdayType.Day);
        result.DailyLimitMinutes.ShouldBe(420);
    }

    [Fact]
    public void RN_045_the_schedule_is_classified_by_its_segments_minus_its_breaks_that_do_not_count()
    {
        // 13:00 to 21:00 with a break that does not count from 20:00: what is classified, 13:00 to 20:00, has no minute of night.
        var segment = new Interval(Punches.At($"{Monday}T13:00"), Punches.At($"{Monday}T21:00"));
        var effective = new Interval(segment.Start, Punches.At($"{Monday}T20:00"));
        var shift = new ScheduledHours([segment], [new Interval(effective.End, segment.End)], [effective], Duration.FromHours(7), Continuous: false);

        var result = Calculate(Week(Monday, Monday, (Monday, shift)), Later, In($"{Monday}T13:00"), Out($"{Monday}T21:00")).ShouldHaveSingleItem();

        result.WorkdayType.ShouldBe(WorkdayType.Day);
        result.ScheduledMinutes.ShouldBe(420);
        result.ActualWorkdayType.ShouldBe(WorkdayType.Mixed);
    }

    [Fact]
    public void RN_045_and_RN_005_a_second_workday_of_the_date_has_no_schedule_so_its_real_classification_governs()
    {
        var shift = Shift(($"{Monday}T06:00", $"{Monday}T14:00"));

        var results = Calculate(
            Week(Monday, Monday, (Monday, shift)),
            Later,
            In($"{Monday}T06:00"),
            Out($"{Monday}T14:00"),
            In($"{Monday}T21:00"),
            Out($"{Monday}T23:30"));

        results.Count.ShouldBe(2);
        var (first, second) = (results[0], results[1]);
        first.Ordinal.ShouldBe(1);
        first.DoubleShift.ShouldBeFalse();
        first.Scheduled.ShouldBe(shift);
        first.ScheduleVersionId.ShouldBe(VersionId);
        first.ScheduledMinutes.ShouldBe(480);
        first.WorkdayType.ShouldBe(WorkdayType.Day);
        first.DailyLimitMinutes.ShouldBe(480);

        second.WorkdayDate.ShouldBe(Day(Monday));
        second.Ordinal.ShouldBe(2);
        second.DoubleShift.ShouldBeTrue();
        second.Scheduled.ShouldBeNull();
        second.ScheduleVersionId.ShouldBeNull();
        second.ExpectedStart.ShouldBeNull();
        second.ExpectedEndOrdinary.ShouldBeNull();
        second.ScheduledMinutes.ShouldBe(0);
        second.WorkdayType.ShouldBe(WorkdayType.Night);
        second.DailyLimitMinutes.ShouldBe(420);
    }

    [Fact]
    public void RN_149_the_schedule_and_the_real_time_are_classified_in_the_zone_of_the_workday_even_if_its_date_is_in_another()
    {
        // The worker moves to Mazatlán on the Tuesday. The entry, at 00:30 of Mexico City, falls before the Tuesday of Mazatlán starts: the workday has the
        // zone of the Monday, Mexico City, and takes the shift of the Tuesday, 02:30 to 10:30 of Mazatlán (03:30 to 11:30 of Mexico City).
        var shift = Shift(Mazatlan, ($"{Tuesday}T02:30", $"{Tuesday}T10:30"));
        List<WorkdayDay> days =
        [
            Plain(Day("2027-01-17"), MexicoCity),
            Plain(Day(Monday), MexicoCity),
            Plain(Day(Tuesday), Mazatlan, shift),
            Plain(Day("2027-01-20"), Mazatlan),
        ];

        var result = Calculate(days, Later, In($"{Tuesday}T00:30"), Out($"{Tuesday}T11:30")).ShouldHaveSingleItem();

        result.WorkdayDate.ShouldBe(Day(Tuesday));
        result.ReferenceZone.ShouldBe(MexicoCity);

        // In Mexico City the schedule has 150 minutes of night: mixed (in Mazatlán it would have 210: night).
        result.WorkdayType.ShouldBe(WorkdayType.Mixed);
        result.DailyLimitMinutes.ShouldBe(450);

        // 00:30 to 11:30 of Mexico City: 330 minutes of night (in Mazatlán, 23:30 to 10:30, 390).
        result.Actual.Night.ShouldBe(Duration.FromMinutes(330));
        result.ActualWorkdayType.ShouldBe(WorkdayType.Night);
    }

    [Theory]
    [InlineData(WorkdayType.Day, false, null, 480)]
    [InlineData(WorkdayType.Night, false, null, 420)]
    [InlineData(WorkdayType.Mixed, false, null, 450)]
    [InlineData(WorkdayType.Day, true, null, 360)]
    [InlineData(WorkdayType.Night, true, null, 360)]
    [InlineData(WorkdayType.Mixed, true, null, 360)]
    [InlineData(WorkdayType.Day, false, 400, 400)]
    [InlineData(WorkdayType.Night, false, 450, 420)]
    [InlineData(WorkdayType.Day, true, 300, 300)]
    [InlineData(WorkdayType.Day, true, 400, 360)]
    public void RN_046_the_daily_limit_of_the_type_at_most_six_hours_under_16_and_at_most_the_value_of_the_company(
        WorkdayType type, bool underSixteen, int? companyMinutes, int expected)
    {
        var (entry, exit) = type switch
        {
            WorkdayType.Day => ($"{Monday}T06:00", $"{Monday}T14:00"),
            WorkdayType.Night => ($"{Monday}T22:00", $"{Tuesday}T05:00"),
            _ => ($"{Monday}T15:00", $"{Monday}T22:30"),
        };
        var days = Week(Monday, Tuesday).Select(day => day with { UnderSixteen = underSixteen }).ToList();
        var ruleSet = RuleSet with { CompanyDailyMax = companyMinutes is { } minutes ? Duration.FromMinutes(minutes) : null };

        var result = Calculate(days, Later, ruleSet, In(entry), Out(exit)).ShouldHaveSingleItem();

        result.WorkdayType.ShouldBe(type);
        result.DailyLimit.ShouldBe(Duration.FromMinutes(expected));
        result.DailyLimitMinutes.ShouldBe(expected);
    }

    [Fact]
    public void RN_005_before_its_deadline_a_workday_without_its_exit_is_open_and_its_exit_is_not_missing_yet()
    {
        var entry = In($"{Monday}T09:00");

        var result = Calculate(Week(Monday, Monday), Punches.At($"{Monday}T12:00"), entry).ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Open);
        result.OpenUntil.ShouldBe(entry.At + Rules.OpenWorkdayMax, "its deadline, kept with the workday so that a job finds it once it passes");
        result.Anomalies.ShouldBeEmpty();
        result.Time.Gross.ShouldBe(Duration.Zero);
        result.FirstClockIn.ShouldBe(entry.At);
        result.LastClockOut.ShouldBeNull();
    }

    [Theory]
    [InlineData(false, -1, true)]
    [InlineData(false, 0, false)]
    [InlineData(false, 60, false)]
    [InlineData(true, -1, true)]
    [InlineData(true, 0, false)]
    public void RN_005_at_its_deadline_the_workday_closes_as_incomplete_with_its_exit_missing(bool scheduled, int minutesFromDeadline, bool open)
    {
        // Without a schedule, the deadline is the entry plus open_workday_max_hours (09:00 + 16 h); with one from 09:00 to 15:00, its end plus
        // missing_clockout_grace_hours (19:00).
        var entry = In($"{Monday}T09:00");
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T15:00"));
        var days = scheduled ? Week(Monday, Monday, (Monday, shift)) : Week(Monday, Monday);
        var deadline = scheduled ? shift.ExpectedEnd + Rules.MissingClockOutGrace : entry.At + Rules.OpenWorkdayMax;

        var result = Calculate(days, deadline + Duration.FromMinutes(minutesFromDeadline), entry).ShouldHaveSingleItem();

        result.Flags.ShouldBe(open ? WorkdayFlags.Open : WorkdayFlags.Incomplete);
        result.OpenUntil.ShouldBe(open ? deadline : null);
        PairingAnomaly[] expected = open ? [] : [new MissingPunch(PunchTypeCode.ClockOut, entry.PunchId)];
        result.Anomalies.ShouldBe(expected);
    }

    [Fact]
    public void RN_005_while_open_neither_the_exit_nor_the_end_of_its_break_is_missing_but_after_its_deadline_both_are()
    {
        var entry = In($"{Monday}T09:00");
        var pause = BreakStart($"{Monday}T13:00");

        var open = Calculate(Week(Monday, Monday), Punches.At($"{Monday}T14:00"), entry, pause).ShouldHaveSingleItem();
        var closed = Calculate(Week(Monday, Monday), Later, entry, pause).ShouldHaveSingleItem();

        open.Flags.ShouldBe(WorkdayFlags.Open);
        open.Anomalies.ShouldBeEmpty();
        closed.Flags.ShouldBe(WorkdayFlags.Incomplete);
        closed.OpenUntil.ShouldBeNull();
        closed.Anomalies.ShouldBe(
            [new MissingPunch(PunchTypeCode.BreakEnd, pause.PunchId), new MissingPunch(PunchTypeCode.ClockOut, entry.PunchId)], ignoreOrder: true);
    }

    [Fact]
    public void RN_025_an_exit_without_its_entry_is_missing_its_entry_even_while_the_workday_is_open()
    {
        var orphan = Out($"{Monday}T15:00");

        var result = Calculate(
            Week(Monday, Monday), Punches.At($"{Monday}T17:00"), In($"{Monday}T09:00"), Out($"{Monday}T13:00"), orphan, In($"{Monday}T16:00"))
            .ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Open | WorkdayFlags.Incomplete);
        result.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, orphan.PunchId)]);
    }

    [Fact]
    public void RN_025_a_workday_of_only_an_exit_has_neither_its_first_entry_nor_its_last_exit()
    {
        var orphan = Out($"{Monday}T15:00");

        var result = Calculate(Week(Monday, Monday), Later, orphan).ShouldHaveSingleItem();

        result.Segments.ShouldBeEmpty();
        result.FirstClockIn.ShouldBeNull();
        result.LastClockOut.ShouldBeNull();
        result.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, orphan.PunchId)]);
        result.Flags.ShouldBe(WorkdayFlags.Incomplete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RN_241_a_total_exemption_has_no_missing_punch_and_is_flagged(bool exempt)
    {
        var orphan = Out($"{Monday}T15:00");
        var entry = In($"{Monday}T16:00");
        var days = Week(Monday, Monday).Select(day => day with { Exempt = exempt }).ToList();

        var result = Calculate(days, Later, In($"{Monday}T09:00"), Out($"{Monday}T13:00"), orphan, entry).ShouldHaveSingleItem();

        result.Flags.ShouldBe(exempt ? WorkdayFlags.Exempt : WorkdayFlags.Incomplete);
        PairingAnomaly[] expected = exempt
            ? []
            : [new MissingPunch(PunchTypeCode.ClockIn, orphan.PunchId), new MissingPunch(PunchTypeCode.ClockOut, entry.PunchId)];
        result.Anomalies.ShouldBe(expected, ignoreOrder: true);

        // The hours are calculated the same with the exemption: only the segment of 09:00 to 13:00 is closed.
        result.Time.GrossMinutes.ShouldBe(240);
        result.Time.EffectiveMinutes.ShouldBe(240);
    }

    [Fact]
    public void RN_030_a_punch_under_review_makes_the_workday_provisional()
    {
        var result = Calculate(Week(Monday, Monday), Later, In($"{Monday}T09:00", PunchStatusCode.UnderReview), Out($"{Monday}T17:00"))
            .ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Provisional);
        result.Time.ProvisionalMinutes.ShouldBe(480);
    }

    [Fact]
    public void RN_031_a_break_without_its_type_makes_the_workday_provisional_without_changing_the_status_of_its_punch()
    {
        // RN-026 "Pausa sin clasificar" (SUPUESTO of part 16a of the alignment): W_d keeps its 480 minutes and the 30 of the break are provisional.
        var untyped = BreakStart($"{Monday}T12:00") with { BreakType = null };

        var result = Calculate(Week(Monday, Monday), Later, In($"{Monday}T08:00"), untyped, BreakEnd($"{Monday}T12:30"), Out($"{Monday}T16:00"))
            .ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending);
        (result.Time.EffectiveMinutes, result.Time.ProvisionalMinutes).ShouldBe((480, 30));
        result.Punches.ShouldAllBe(static punch => punch.Status == PunchStatusCode.Valid);
        result.Anomalies.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2027-01-18T13:00", true)]
    [InlineData("2027-02-01T00:00", false)]
    public void RN_031_an_open_break_without_its_type_makes_the_workday_provisional_and_keeps_open_or_incomplete(string asOf, bool open)
    {
        var flags = (open ? WorkdayFlags.Open : WorkdayFlags.Incomplete) | WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending;
        var untyped = BreakStart($"{Monday}T12:00") with { BreakType = null };

        var result = Calculate(Week(Monday, Monday), Punches.At(asOf), In($"{Monday}T08:00"), untyped).ShouldHaveSingleItem();

        result.Flags.ShouldBe(flags);
        (result.Time.UnclassifiedBreaks, result.Time.Provisional, result.Time.Effective).ShouldBe((Duration.Zero, Duration.Zero, Duration.Zero));
    }

    [Fact]
    public void RN_031_a_break_without_its_type_excluded_whole_as_early_arrival_still_makes_the_workday_provisional()
    {
        // Shift 09:00–17:00 and early_arrival_counts = false: the break of 07:30–08:00 falls whole in the early time, so it adds nothing to W_d.
        var untyped = BreakStart($"{Monday}T07:30") with { BreakType = null };
        var ruleSet = RuleSet with { WorkedTime = new WorkedTimeRules(Duration.Zero, EarlyArrivalCounts: false) };

        var result = Calculate(
            Week(Monday, Monday, (Monday, Shift(($"{Monday}T09:00", $"{Monday}T17:00")))), Later, ruleSet,
            In($"{Monday}T07:00"), untyped, BreakEnd($"{Monday}T08:00"), Out($"{Monday}T17:00")).ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending);
        (result.Time.EarlyArrivalExcludedMinutes, result.Time.EffectiveMinutes, result.Time.UnclassifiedBreakMinutes).ShouldBe((120, 480, 30));
        result.Time.Provisional.ShouldBe(Duration.Zero, "no effective contribution");
    }

    [Fact]
    public void RN_031_a_break_without_its_type_shorter_than_a_minute_makes_the_workday_provisional()
    {
        var untyped = BreakStart($"{Monday}T12:00") with { BreakType = null };

        var result = Calculate(Week(Monday, Monday), Later, In($"{Monday}T08:00"), untyped, BreakEnd($"{Monday}T12:00:30"), Out($"{Monday}T16:00"))
            .ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending);
        result.Time.UnclassifiedBreaks.ShouldBe(Duration.FromSeconds(30));
        (result.Time.UnclassifiedBreakMinutes, result.Time.ProvisionalMinutes, result.Time.EffectiveMinutes).ShouldBe((0, 0, 480));
    }

    [Theory]
    [InlineData(PunchStatusCode.Valid, false)]
    [InlineData(PunchStatusCode.UnderReview, true)]
    public void RN_031_a_workday_whose_breaks_have_their_type_keeps_its_flag_as_before(PunchStatusCode entry, bool provisional)
    {
        var flags = provisional ? WorkdayFlags.Provisional : WorkdayFlags.None;
        var result = Calculate(
            Week(Monday, Monday), Later, In($"{Monday}T08:00", entry), BreakStart($"{Monday}T12:00"), BreakEnd($"{Monday}T12:30"), Out($"{Monday}T16:00"))
            .ShouldHaveSingleItem();

        result.Flags.ShouldBe(flags);
        result.Time.Unclassified.ShouldBeEmpty();
    }

    [Fact]
    public void RN_022_and_D18_a_punch_out_of_sequence_goes_under_review_so_the_workday_is_provisional()
    {
        var stray = BreakEnd($"{Monday}T12:00");

        var result = Calculate(Week(Monday, Monday), Later, In($"{Monday}T09:00"), stray, Out($"{Monday}T17:00")).ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.Provisional);
        result.Anomalies.ShouldBe([new OutOfSequence(stray.PunchId)]);
    }

    [Theory]
    [InlineData(PunchTypeCode.BreakEnd, "2027-01-18T12:00", PunchStatusCode.Valid)]
    [InlineData(PunchTypeCode.BreakEnd, "2027-01-18T12:00", PunchStatusCode.UnderReview)]
    [InlineData(PunchTypeCode.ClockIn, "2027-01-18T12:00", PunchStatusCode.Valid)]
    [InlineData(PunchTypeCode.ClockIn, "2027-01-18T12:00", PunchStatusCode.UnderReview)]
    [InlineData(PunchTypeCode.ClockOut, "2027-01-18T17:00:30", PunchStatusCode.Valid)]
    [InlineData(PunchTypeCode.ClockOut, "2027-01-18T17:00:30", PunchStatusCode.UnderReview)]
    public void RN_031_a_punch_out_of_sequence_alone_makes_the_workday_provisional_with_no_provisional_minute_and_the_same_W_d(
        PunchTypeCode type, string at, PunchStatusCode status)
    {
        // RN-022: the end of a break that never started, a second entry and a second exit within duplicate_window_seconds (RN-023) are kept and not
        // paired, so they are in no segment. RN-031 (#572 §6 a): the anomaly alone makes the workday Provisional, valid or "en revisión", and adds no
        // provisional minute; W_d and the segments are those of the same workday without the punch.
        var (entry, exit) = (In($"{Monday}T09:00"), Out($"{Monday}T17:00"));
        var stray = Punch(type, at, status);
        var without = Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem();

        var result = Calculate(Week(Monday, Monday), Later, entry, stray, exit).ShouldHaveSingleItem();

        without.Flags.ShouldBe(WorkdayFlags.None);
        result.Flags.ShouldBe(WorkdayFlags.Provisional, "the cause of sequence, never UnclassifiedBreakPending");
        result.Anomalies.ShouldBe([new OutOfSequence(stray.PunchId)]);
        result.Punches.ShouldContain(stray, "kept with its status (P-4, D18)");
        result.Segments.Select(static segment => (segment.Start, segment.End)).ShouldBe(without.Segments.Select(static segment => (segment.Start, segment.End)));
        (result.Time.GrossMinutes, result.Time.EffectiveMinutes).ShouldBe((without.Time.GrossMinutes, 480));
        (result.Time.Provisional, result.Time.ProvisionalMinutes, result.Time.UnclassifiedBreakMinutes).ShouldBe((Duration.Zero, 0, 0));
    }

    [Theory]
    [InlineData(false, false, false, (int)WorkdayFlags.None, 0)]
    [InlineData(true, false, false, (int)WorkdayFlags.Provisional, 180)]
    [InlineData(false, true, false, (int)(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending), 30)]
    [InlineData(false, false, true, (int)WorkdayFlags.Provisional, 0)]
    [InlineData(true, true, false, (int)(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending), 180)]
    [InlineData(true, false, true, (int)WorkdayFlags.Provisional, 180)]
    [InlineData(false, true, true, (int)(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending), 30)]
    [InlineData(true, true, true, (int)(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending), 180)]
    public void RN_031_each_cause_of_a_provisional_workday_alone_or_with_the_others_counts_only_what_its_segments_keep_in_W_d_and_never_twice(
        bool underReview, bool untyped, bool outOfSequence, int flags, int provisional)
    {
        // #572 §6 b and c. Shift 09:00–17:00 with early_arrival_counts = false; the entry at 08:00, a break of 08:30–09:30, the exit at 12:00, the entry
        // at 13:00 and the exit at 17:00. The break has the type Lactation, which always counts (RN-026), or none (pending classification, neither
        // deducted nor credited), so W_d is the same either way: 480 worked less the 60 of 08:00–09:00 before the expected start. The causes are each
        // measured by what their segments keep in W_d (RN-027): the entry under review, the 09:00–12:00 of its segment of 08:00–12:00 (180, not its 240
        // gross); the break without its type, its 09:00–09:30 (30, not its 60 real minutes); the end of a break at 12:30 out of sequence, nothing.
        // Together, the union of their instants: the break lies inside the segment under review, so 180 and not 210 (RN-030, RN-031).
        var entry = In($"{Monday}T08:00", underReview ? PunchStatusCode.UnderReview : PunchStatusCode.Valid);
        var pause = untyped ? BreakStart($"{Monday}T08:30") with { BreakType = null } : BreakStart($"{Monday}T08:30", type: BreakKind.Lactation);
        var stray = BreakEnd($"{Monday}T12:30");
        List<WorkdayPunch> punches = [entry, pause, BreakEnd($"{Monday}T09:30"), Out($"{Monday}T12:00"), In($"{Monday}T13:00"), Out($"{Monday}T17:00")];
        if (outOfSequence)
        {
            punches.Add(stray);
        }

        var ruleSet = RuleSet with { WorkedTime = new WorkedTimeRules(Duration.Zero, EarlyArrivalCounts: false) };
        PairingAnomaly[] anomalies = outOfSequence ? [new OutOfSequence(stray.PunchId)] : [];

        var result = Calculate(Week(Monday, Monday, (Monday, Shift(($"{Monday}T09:00", $"{Monday}T17:00")))), Later, ruleSet, [.. punches]).ShouldHaveSingleItem();

        result.Flags.ShouldBe((WorkdayFlags)flags);
        (result.Time.GrossMinutes, result.Time.EarlyArrivalExcludedMinutes, result.Time.EffectiveMinutes).ShouldBe((480, 60, 420), "no cause changes W_d");
        result.Time.ProvisionalMinutes.ShouldBe(provisional);
        result.Time.UnclassifiedBreakMinutes.ShouldBe(untyped ? 60 : 0, "the real minutes of the break, which are not its provisional part");
        result.Anomalies.ShouldBe(anomalies);
        result.Punches.ShouldBe(punches, ignoreOrder: true, "every punch is kept as it came: no cause changes its status");
    }

    [Fact]
    public void RN_031_correcting_the_sequence_takes_away_only_its_cause_and_the_review_stays_until_its_punch_is_validated()
    {
        // #572 §6 c and d, RN-022 bordes: two entries in a row; the second, out of sequence, went "en revisión" with the signal of D35 (RN-022, D18).
        var first = In($"{Monday}T08:00");
        var second = In($"{Monday}T09:00", PunchStatusCode.UnderReview);
        var exit = Out($"{Monday}T17:00");
        var days = Week(Monday, Monday);

        var broken = Calculate(days, Later, first, second, exit).ShouldHaveSingleItem();
        broken.Flags.ShouldBe(WorkdayFlags.Provisional);
        broken.Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);
        (broken.Time.EffectiveMinutes, broken.Time.ProvisionalMinutes).ShouldBe((540, 0), "the punch under review is in no segment");

        // Validated without a correction: the punch is real, but the order is still broken, so the cause stays (RN-031: validating does not restore it).
        var validated = Calculate(days, Later, first, second with { Status = PunchStatusCode.Valid }, exit).ShouldHaveSingleItem();
        validated.Flags.ShouldBe(WorkdayFlags.Provisional);
        validated.Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);
        (validated.Time.EffectiveMinutes, validated.Time.ProvisionalMinutes).ShouldBe((540, 0));

        // A correction invalidates the first entry: the order is restored and the cause of sequence goes; the one of review stays while the second entry is
        // "en revisión", and its segment enters ProvisionalMinutes.
        var invalidated = first with { Status = PunchStatusCode.Invalidated, Corrected = true };
        var restored = Calculate(days, Later, invalidated, second, exit).ShouldHaveSingleItem();
        restored.Flags.ShouldBe(WorkdayFlags.Provisional | WorkdayFlags.Corrected);
        restored.Anomalies.ShouldBeEmpty();
        (restored.Time.EffectiveMinutes, restored.Time.ProvisionalMinutes).ShouldBe((480, 480));

        // Validated after the correction: no cause is left.
        var settled = Calculate(days, Later, invalidated, second with { Status = PunchStatusCode.Valid }, exit).ShouldHaveSingleItem();
        settled.Flags.ShouldBe(WorkdayFlags.Corrected);
        (settled.Time.EffectiveMinutes, settled.Time.ProvisionalMinutes).ShouldBe((480, 0));
    }

    [Theory]
    [InlineData(PunchStatusCode.Valid, 30)]
    [InlineData(PunchStatusCode.UnderReview, 480)]
    public void RN_031_a_late_punch_that_restores_the_order_takes_away_the_cause_of_sequence_and_the_other_causes_stay(PunchStatusCode status, int provisional)
    {
        // #572 §6 d: the end of a break at 12:30 arrives before its start, a BreakStart without its type recorded offline at 12:00 and received at 18:00.
        // Until then the end is out of sequence (valid, or "en revisión" with the signal of D35) and adds nothing; once the start arrives, the order is
        // restored: the cause of sequence goes, the break without its type keeps its own, and the end under review makes its segment provisional.
        var entry = In($"{Monday}T08:00");
        var end = BreakEnd($"{Monday}T12:30", status);
        var exit = Out($"{Monday}T16:00");
        var late = Punch(PunchTypeCode.BreakStart, $"{Monday}T12:00", receivedAt: Punches.At($"{Monday}T18:00")) with { BreakType = null };

        var before = Calculate(Week(Monday, Monday), Later, entry, end, exit).ShouldHaveSingleItem();
        var after = Calculate(Week(Monday, Monday), Later, entry, end, exit, late).ShouldHaveSingleItem();

        before.Flags.ShouldBe(WorkdayFlags.Provisional);
        before.Anomalies.ShouldBe([new OutOfSequence(end.PunchId)]);
        (before.Time.EffectiveMinutes, before.Time.ProvisionalMinutes).ShouldBe((480, 0));
        after.Flags.ShouldBe(WorkdayFlags.Provisional | WorkdayFlags.UnclassifiedBreakPending);
        after.Anomalies.ShouldBeEmpty();
        (after.Time.EffectiveMinutes, after.Time.UnclassifiedBreakMinutes, after.Time.ProvisionalMinutes).ShouldBe((480, 30, provisional));
    }

    [Theory]
    [InlineData(false, false, (int)WorkdayFlags.None)]
    [InlineData(true, false, (int)WorkdayFlags.Corrected)]
    [InlineData(false, true, (int)WorkdayFlags.Disputed)]
    [InlineData(true, true, (int)(WorkdayFlags.Corrected | WorkdayFlags.Disputed))]
    public void RN_162_a_corrected_value_and_a_value_resolved_by_the_employer_flag_the_workday(bool corrected, bool disputed, int expected)
    {
        var result = Calculate(
            Week(Monday, Monday),
            Later,
            In($"{Monday}T09:00"),
            Punch(PunchTypeCode.ClockOut, $"{Monday}T13:00", corrected: corrected),
            Punch(PunchTypeCode.ClockIn, $"{Monday}T14:00", disputed: disputed),
            Out($"{Monday}T18:00")).ShouldHaveSingleItem();

        result.Flags.ShouldBe((WorkdayFlags)expected);
    }

    [Theory]
    [InlineData(true, false, (int)WorkdayFlags.Corrected)]
    [InlineData(true, true, (int)(WorkdayFlags.Corrected | WorkdayFlags.Disputed))]
    [InlineData(false, false, (int)WorkdayFlags.None)]
    public void RN_162_an_invalidated_punch_does_not_count_but_its_correction_still_flags_its_workday(bool corrected, bool disputed, int expected)
    {
        // The table of states of 03: InvalidatePunch → Accepted (corrected) or EmployerResolved (corrected and disputed) → "recálculo; Disputed si
        // EmployerResolved".
        var wrong = Punch(PunchTypeCode.ClockOut, $"{Monday}T12:00", PunchStatusCode.Invalidated, corrected: corrected, disputed: disputed);
        var earlier = Punch(PunchTypeCode.ClockIn, $"{Monday}T11:00", PunchStatusCode.Invalidated);
        var entry = In($"{Monday}T08:00");
        var exit = Out($"{Monday}T18:00");

        var result = Calculate(Week(Monday, Monday), Later, entry, wrong, exit, earlier).ShouldHaveSingleItem();

        result.Flags.ShouldBe((WorkdayFlags)expected);
        result.Punches.ShouldBe([entry, exit]);
        result.Invalidated.ShouldBe([earlier, wrong]);
        result.Time.GrossMinutes.ShouldBe(600);
    }

    [Theory]
    [InlineData("2027-01-18T07:00", true)]
    [InlineData("2027-01-19T02:00", true)]
    [InlineData("2027-01-19T02:01", false)]
    public void RN_162_an_invalidated_punch_outside_every_workday_flags_the_nearest_one_up_to_the_maximum_of_the_workday(string at, bool flags)
    {
        // open_workday_max_hours = 16: up to 16 h from the workday of 08:00 to 10:00, before it or after it.
        var wrong = Punch(PunchTypeCode.ClockIn, at, PunchStatusCode.Invalidated, corrected: true);

        var result = Calculate(Week(Monday, Tuesday), Later, In($"{Monday}T08:00"), Out($"{Monday}T10:00"), wrong).ShouldHaveSingleItem();

        result.Flags.HasFlag(WorkdayFlags.Corrected).ShouldBe(flags);
        result.Invalidated.Count.ShouldBe(flags ? 1 : 0);
    }

    [Fact]
    public void RN_162_without_any_workday_an_invalidated_punch_belongs_to_none()
    {
        Calculate(Week(Monday, Monday), Later, Punch(PunchTypeCode.ClockIn, $"{Monday}T08:00", PunchStatusCode.Invalidated, corrected: true)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2027-01-18T14:00", 0)]
    [InlineData("2027-01-18T15:00", 0)]
    [InlineData("2027-01-18T16:00", 1)]
    public void RN_162_an_invalidated_punch_between_two_workdays_flags_the_nearest_one_and_the_earlier_one_on_a_tie(string at, int flagged)
    {
        // The workdays of 08:00 to 10:00 and of 20:00 to 22:00: at 15:00 both are 5 h away.
        var wrong = Punch(PunchTypeCode.ClockIn, at, PunchStatusCode.Invalidated, disputed: true);

        var results = Calculate(
            Week(Monday, Monday), Later, In($"{Monday}T08:00"), Out($"{Monday}T10:00"), wrong, In($"{Monday}T20:00"), Out($"{Monday}T22:00"));

        results.Count.ShouldBe(2);
        results.Select(static result => result.Flags.HasFlag(WorkdayFlags.Disputed)).ShouldBe([flagged == 0, flagged == 1]);
        results[flagged].Invalidated.ShouldBe([wrong]);
    }

    [Fact]
    public void RN_168_without_an_agreement_of_register_the_workday_is_flagged()
    {
        var days = Week(Monday, Monday).Select(day => day with { Agreement = AgreementAcceptanceHistory.None }).ToList();

        var result = Calculate(days, Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00")).ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.NoAgreement);
        result.AgreementVersionId.ShouldBeNull();
    }

    [Fact]
    public void RN_168_a_workday_is_tied_to_the_version_accepted_before_its_first_punch_and_carries_no_flag()
    {
        var result = Calculate(Week(Monday, Monday), Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00")).ShouldHaveSingleItem();

        result.Flags.ShouldBe(WorkdayFlags.None);
        result.AgreementVersionId.ShouldBe(AgreementVersionId);
    }

    [Theory]
    [InlineData("T08:59", false)]
    [InlineData("T09:00", false)]
    [InlineData("T09:01", true)]
    [InlineData("T16:59", true)]
    public void RN_168_the_workday_takes_the_version_in_force_at_its_first_punch_so_an_acceptance_after_it_ties_only_the_next_workday(
        string acceptedAt, bool firstWithoutAgreement)
    {
        // Monday from 09:00 to 17:00 and Tuesday from 09:00 to 17:00; the worker accepts v1 on the Monday at the time given.
        var v1 = new Guid("3b4c5d6e-7f80-4912-8a3b-4c5d6e7f8091");
        var accepted = new AgreementAcceptanceHistory([new AcceptedAgreementVersion(v1, 1, Punches.At(Monday + acceptedAt))]);
        var days = Week(Monday, Tuesday).Select(day => day with { Agreement = accepted }).ToList();

        var results = Calculate(
            days, Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00"), In($"{Tuesday}T09:00"), Out($"{Tuesday}T17:00"));

        results.Count.ShouldBe(2);
        results[0].Flags.HasFlag(WorkdayFlags.NoAgreement).ShouldBe(firstWithoutAgreement);
        results[0].AgreementVersionId.ShouldBe(firstWithoutAgreement ? null : v1);
        (results[1].Flags, results[1].AgreementVersionId).ShouldBe((WorkdayFlags.None, (Guid?)v1), "the next workday starts after the acceptance");
    }

    [Fact]
    public void CP_40_with_v2_accepted_on_the_Tuesday_the_Monday_stays_tied_to_v1_and_the_Tuesday_takes_v2()
    {
        // RN-168: the records stay tied to the last version accepted at their moment, whatever came after; v2 was accepted on the Tuesday at 08:00.
        var v1 = new Guid("4c5d6e7f-8091-4a23-9b4c-5d6e7f8091a2");
        var v2 = new Guid("5d6e7f80-91a2-4b34-8c5d-6e7f8091a2b3");
        var accepted = new AgreementAcceptanceHistory(
        [
            new AcceptedAgreementVersion(v2, 2, Punches.At($"{Tuesday}T08:00")),
            new AcceptedAgreementVersion(v1, 1, Punches.At("2027-01-04T10:00")),
        ]);
        var days = Week(Monday, Tuesday).Select(day => day with { Agreement = accepted }).ToList();

        var results = Calculate(
            days, Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00"), In($"{Tuesday}T09:00"), Out($"{Tuesday}T17:00"));

        results.Select(static result => result.AgreementVersionId).ShouldBe([v1, v2]);
        results.ShouldAllBe(static result => !result.Flags.HasFlag(WorkdayFlags.NoAgreement));
    }

    [Fact]
    public void RN_004_the_facts_of_the_day_come_from_the_date_of_the_workday_even_when_its_first_punch_is_on_the_day_before()
    {
        // An entry at 22:00 of the Monday takes the shift of 00:00 of the Tuesday: everything of the day is that of the Tuesday.
        var shift = Shift(($"{Tuesday}T00:00", $"{Tuesday}T08:00"));
        var version = new Guid("0b7c1d2e-3f40-4a51-8b62-7c83d94ea5f6");
        var days = Week(Monday, Tuesday, (Tuesday, shift))
            .Select(day => day.Date == Day(Tuesday)
                ? day with
                {
                    Kind = DayKind.Holiday,
                    IsHoliday = true,
                    DesignatedToWork = true,
                    WorkMode = DayMode.Field,
                    UnderSixteen = true,
                    Agreement = AgreementAcceptanceHistory.None,
                    ScheduleVersionId = version,
                }
                : day with { Exempt = true })
            .ToList();

        var result = Calculate(days, Later, In($"{Monday}T22:00"), Out($"{Tuesday}T08:00")).ShouldHaveSingleItem();

        result.WorkdayDate.ShouldBe(Day(Tuesday));
        result.DayKind.ShouldBe(DayKind.Holiday);
        result.IsHoliday.ShouldBeTrue();
        result.IsDesignatedToWork.ShouldBeTrue();
        result.WorkMode.ShouldBe(DayMode.Field);
        result.ScheduleVersionId.ShouldBe(version);
        result.DailyLimitMinutes.ShouldBe(360);
        result.Flags.ShouldBe(WorkdayFlags.NoAgreement);
    }

    [Fact]
    public void the_expected_times_come_from_the_shift_and_the_real_ones_from_the_segments()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T13:00"), ($"{Monday}T15:00", $"{Monday}T19:00"));
        var entry = In($"{Monday}T08:55");
        var exit = Out($"{Monday}T13:02");

        var result = Calculate(Week(Monday, Monday, (Monday, shift)), Later, entry, exit, In($"{Monday}T14:58")).ShouldHaveSingleItem();

        result.ExpectedStart.ShouldBe(Punches.At($"{Monday}T09:00"));
        result.ExpectedEndOrdinary.ShouldBe(Punches.At($"{Monday}T19:00"));
        result.FirstClockIn.ShouldBe(entry.At);
        result.LastClockOut.ShouldBe(exit.At);
        result.ScheduledMinutes.ShouldBe(480);
        result.Segments.Count.ShouldBe(2);
        result.Flags.ShouldBe(WorkdayFlags.Incomplete);
    }

    [Fact]
    public void RN_026_and_RN_027_only_the_workday_that_took_the_shift_deducts_its_breaks_and_excludes_its_early_arrival()
    {
        // The first workday of the Monday, from 00:30 to 05:00, has no shift; the second takes that of 09:00 to 18:00, with a meal from 14:00 to 15:00 that
        // need not be punched and does not count, and overtime authorized from 08:00 to 08:30.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var meal = new PlannedBreak(
            BreakKind.Meal, new Interval(Punches.At($"{Monday}T14:00"), Punches.At($"{Monday}T15:00")), Duration.FromHours(1), PunchRequired: false, Computable: false);
        var authorized = new Interval(Punches.At($"{Monday}T08:00"), Punches.At($"{Monday}T08:30"));
        var days = Week(Monday, Monday, (Monday, shift))
            .Select(day => day.Scheduled is null ? day : day with { PlannedBreaks = [meal], PreauthorizedOvertime = [authorized] })
            .ToList();
        var ruleSet = RuleSet with { WorkedTime = new WorkedTimeRules(Duration.Zero, EarlyArrivalCounts: false) };

        var results = Calculate(
            days, Later, ruleSet, In($"{Monday}T00:30"), Out($"{Monday}T05:00"), In($"{Monday}T08:00"), Out($"{Monday}T18:00"));

        results.Count.ShouldBe(2);
        results[0].Scheduled.ShouldBeNull();
        results[0].Time.EffectiveMinutes.ShouldBe(270);
        results[0].Time.EarlyArrivalExcluded.ShouldBe(Duration.Zero);
        results[0].Time.DeductedBreaks.ShouldBeEmpty();

        results[1].Scheduled.ShouldBe(shift);
        results[1].Time.GrossMinutes.ShouldBe(600);
        results[1].Time.NonComputableBreakMinutes.ShouldBe(60);
        results[1].Time.EarlyArrivalExcludedMinutes.ShouldBe(30);
        results[1].Time.EffectiveMinutes.ShouldBe(510);
    }

    [Fact]
    public void without_punches_there_is_no_workday()
    {
        Calculate(Week(Monday, Monday), Later).ShouldBeEmpty();
    }

    [Fact]
    public void each_day_appears_once()
    {
        var days = Week(Monday, Monday);
        days.Add(days[1]);

        Should.Throw<ArgumentException>(() => Calculate(days, Later, In($"{Monday}T09:00")));
    }

    public static TheoryData<string> InvalidRuleSets() => ["day", "night", "mixed", "minors", "company", "threshold", "negative"];

    [Theory]
    [MemberData(nameof(InvalidRuleSets))]
    public void the_daily_limits_and_the_threshold_of_a_mixed_workday_are_positive(string which)
    {
        var ruleSet = which switch
        {
            "day" => RuleSet with { DailyMaxDay = Duration.Zero },
            "night" => RuleSet with { DailyMaxNight = Duration.Zero },
            "mixed" => RuleSet with { DailyMaxMixed = Duration.Zero },
            "minors" => RuleSet with { MinorsUnder16DailyMax = Duration.Zero },
            "company" => RuleSet with { CompanyDailyMax = Duration.Zero },
            "threshold" => RuleSet with { MixedNightThreshold = Duration.Zero },
            _ => RuleSet with { DailyMaxDay = Duration.FromMinutes(-1) },
        };

        // Even without punches, so a wrong value never waits for the first workday to show.
        Should.Throw<ArgumentException>(() => Calculate(Week(Monday, Monday), Later, ruleSet));
        Should.Throw<ArgumentException>(() => Calculate(Week(Monday, Monday), Later, ruleSet, In($"{Monday}T09:00")));
    }
}
