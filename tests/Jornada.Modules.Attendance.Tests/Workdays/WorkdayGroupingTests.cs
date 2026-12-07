using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>The date of a workday (RN-004), the grouping of its segments and the open workday (RN-005), and its zone (RN-002, RN-003).</summary>
public sealed class WorkdayGroupingTests
{
    private const string Sunday = "2027-01-17";
    private const string Monday = "2027-01-18";
    private const string Tuesday = "2027-01-19";
    private const string Wednesday = "2027-01-20";

    private static readonly DateTimeZone Mazatlan = DateTimeZoneProviders.Tzdb["America/Mazatlan"];

    [Fact]
    public void RN_004_example_a_night_shift_entered_before_its_start_is_one_workday_of_the_monday_with_eight_hours_and_eight_minutes()
    {
        var shift = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var calendar = Around(Monday, Tuesday, (Monday, shift));

        var group = Group(calendar, In($"{Monday}T21:55"), Out($"{Tuesday}T06:03")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Monday));
        group.Ordinal.ShouldBe(1);
        group.DoubleShift.ShouldBeFalse();
        group.Scheduled.ShouldBe(shift);
        group.Pairing.Gross.ShouldBe(Duration.FromMinutes(488));
        group.OpenUntil.ShouldBeNull();
        group.Anomalies.ShouldBeEmpty();
    }

    [Fact]
    public void RN_004_example_without_a_shift_an_entry_at_half_past_eleven_on_new_years_eve_is_a_workday_of_that_day()
    {
        var calendar = Around("2026-12-31", "2027-01-01");

        var group = Group(calendar, In("2026-12-31T23:30"), Out("2027-01-01T07:30")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day("2026-12-31"));
        group.Scheduled.ShouldBeNull();
        group.Pairing.Gross.ShouldBe(Duration.FromHours(8));
    }

    [Fact]
    public void RN_004_the_nearest_start_within_the_window_wins_even_if_it_is_the_shift_of_the_next_day()
    {
        var monday = Shift(($"{Monday}T18:00", $"{Monday}T23:00"));
        var tuesday = Shift(($"{Tuesday}T00:00", $"{Tuesday}T08:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        // 3:30 after the start of the Monday and 2:30 before that of the Tuesday: both within 240 minutes.
        var group = Group(calendar, In($"{Monday}T21:30")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Tuesday));
        group.Scheduled.ShouldBe(tuesday);
    }

    [Fact]
    public void RN_004_on_a_tie_the_earliest_shift_wins()
    {
        var monday = Shift(($"{Monday}T20:00", $"{Monday}T23:00"));
        var tuesday = Shift(($"{Tuesday}T00:00", $"{Tuesday}T08:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        var group = Group(calendar, In($"{Monday}T22:00")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Monday));
        group.Scheduled.ShouldBe(monday);
    }

    [Theory]
    [InlineData("2027-01-18T22:00", "2027-01-19", true)]
    [InlineData("2027-01-18T21:59", "2027-01-18", false)]
    public void RN_004_the_window_includes_its_edge(string entry, string expectedDate, bool takesTheShift)
    {
        var shift = Shift(($"{Tuesday}T02:00", $"{Tuesday}T10:00"));
        var calendar = Around(Monday, Tuesday, (Tuesday, shift));

        var group = Group(calendar, In(entry)).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(expectedDate));
        (group.Scheduled is not null).ShouldBe(takesTheShift);
    }

    [Fact]
    public void RN_004_a_big_lateness_belongs_to_the_shift_that_contains_the_entry()
    {
        var shift = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var calendar = Around(Monday, Tuesday, (Monday, shift));

        // 4:30 after the start: outside the window, inside the shift. Its local date would be the Tuesday.
        var group = Group(calendar, In($"{Tuesday}T02:30"), Out($"{Tuesday}T06:00")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Monday));
        group.Scheduled.ShouldBe(shift);
    }

    [Fact]
    public void RN_004_an_entry_outside_any_shift_takes_its_local_date_and_no_shift()
    {
        var shift = Shift(($"{Tuesday}T09:00", $"{Tuesday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Tuesday, shift));

        var group = Group(calendar, In($"{Tuesday}T03:00"), Out($"{Tuesday}T04:00")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Tuesday));
        group.Scheduled.ShouldBeNull();
    }

    [Fact]
    public void RN_004_an_entry_after_the_end_of_a_shift_is_outside_it_even_within_the_grace_that_an_exit_would_have()
    {
        var night = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var calendar = Around(Monday, Tuesday, (Monday, night));

        var group = Group(calendar, In($"{Tuesday}T07:00"), Out($"{Tuesday}T08:00")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Tuesday));
        group.Scheduled.ShouldBeNull();
    }

    [Fact]
    public void RN_005_example_a_split_schedule_punched_four_times_is_one_workday_of_two_segments()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T14:00"), ($"{Monday}T16:00", $"{Monday}T20:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        var group = Group(calendar, In($"{Monday}T08:58"), Out($"{Monday}T14:02"), In($"{Monday}T15:57"), Out($"{Monday}T20:01")).ShouldHaveSingleItem();

        group.Pairing.Segments.Count.ShouldBe(2);
        group.Pairing.Gross.ShouldBe(Duration.FromMinutes(548));
        group.Scheduled.ShouldBe(shift);
    }

    [Fact]
    public void RN_005_a_the_same_split_shift_joins_its_segments_even_with_a_gap_longer_than_the_merge_gap()
    {
        var shift = Shift(($"{Monday}T06:00", $"{Monday}T10:00"), ($"{Monday}T17:00", $"{Monday}T21:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        var group = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T10:00"), In($"{Monday}T17:00"), Out($"{Monday}T21:00")).ShouldHaveSingleItem();

        group.Pairing.Segments.Count.ShouldBe(2);
        group.Pairing.Gross.ShouldBe(Duration.FromHours(8));
    }

    [Theory]
    [InlineData("2027-01-18T13:59", 1)]
    [InlineData("2027-01-18T14:00", 2)]
    public void RN_005_b_without_a_shift_a_gap_shorter_than_the_merge_gap_continues_the_workday_and_a_longer_one_opens_a_double_shift(
        string secondEntry, int workdays)
    {
        var calendar = Around(Monday, Monday);

        var groups = Group(calendar, In($"{Monday}T04:00"), Out($"{Monday}T08:00"), In(secondEntry), Out($"{Monday}T16:00"));

        groups.Count.ShouldBe(workdays);
        groups.ShouldAllBe(group => group.WorkdayDate == Day(Monday));
        groups.Select(group => group.Ordinal).ShouldBe(Enumerable.Range(1, workdays));
        groups.Select(group => group.DoubleShift).ShouldBe(Enumerable.Range(1, workdays).Select(ordinal => ordinal > 1));
    }

    [Fact]
    public void RN_005_b_an_entry_that_RN_004_gives_to_another_shift_opens_a_new_workday_even_after_a_short_gap()
    {
        var shift = Shift(($"{Monday}T14:00", $"{Monday}T22:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        // The first piece is out of any shift; the second entry is within the window of the shift of the Monday.
        var groups = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T09:00"), In($"{Monday}T13:55"), Out($"{Monday}T22:00"));

        groups.Count.ShouldBe(2);
        groups[0].Scheduled.ShouldBeNull();
        groups[1].WorkdayDate.ShouldBe(Day(Monday));
        groups[1].Ordinal.ShouldBe(2);
        groups[1].DoubleShift.ShouldBeTrue();
        groups[1].Scheduled.ShouldBe(shift);
    }

    [Fact]
    public void RN_005_b_an_entry_that_RN_004_gives_to_the_shift_of_the_next_day_opens_its_workday()
    {
        var monday = Shift(($"{Monday}T14:00", $"{Monday}T22:00"));
        var tuesday = Shift(($"{Tuesday}T02:00", $"{Tuesday}T10:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        var groups = Group(calendar, In($"{Monday}T13:58"), Out($"{Monday}T22:00"), In($"{Tuesday}T01:50"), Out($"{Tuesday}T10:00"));

        groups.Select(group => (group.WorkdayDate, group.Ordinal)).ShouldBe([(Day(Monday), 1), (Day(Tuesday), 1)]);
        groups.Select(group => group.Scheduled).ShouldBe([monday, tuesday]);
    }

    [Fact]
    public void RN_005_b_an_exit_for_lunch_and_an_entry_of_the_same_shift_continue_the_workday()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        var group = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T13:00"), In($"{Monday}T14:00"), Out($"{Monday}T18:00")).ShouldHaveSingleItem();

        group.Pairing.Segments.Count.ShouldBe(2);
        group.Pairing.Gross.ShouldBe(Duration.FromHours(8));
    }

    [Fact]
    public void RN_005_b_more_time_after_the_schedule_continues_the_workday_and_its_open_segment_is_bounded_only_by_the_maximum()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Monday, shift));

        var closed = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T18:00"), In($"{Monday}T23:00"), Out($"{Tuesday}T01:00")).ShouldHaveSingleItem();
        var open = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T18:00"), In($"{Monday}T23:00")).ShouldHaveSingleItem();

        closed.Pairing.Gross.ShouldBe(Duration.FromHours(11));
        closed.OpenUntil.ShouldBeNull();

        // The segment opened at 23:00, after scheduled end + 4 h (22:00): only ClockIn + 16 h of the workday bounds it.
        open.OpenUntil.ShouldBe(At($"{Tuesday}T01:00"));
    }

    [Theory]
    [InlineData("T19:00", "2027-01-18T22:00")]
    [InlineData("T21:59", "2027-01-18T22:00")]
    [InlineData("T22:00", "2027-01-19T01:00")]
    public void RN_005_b_a_segment_that_opens_before_the_scheduled_end_plus_the_grace_is_still_bounded_by_it(string entry, string openUntil)
    {
        // Shift 09:00–18:00, grace 4 h, maximum 16 h: RN-005 as written gives min(22:00, 09:00 + 16 h) = 22:00 to a segment that opens before 22:00;
        // one that opens at 22:00 or later would be past it before it starts, so only 09:00 + 16 h bounds it.
        var calendar = Around(Monday, Tuesday, (Monday, Shift(($"{Monday}T09:00", $"{Monday}T18:00"))));

        var group = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T18:00"), In($"{Monday}{entry}")).ShouldHaveSingleItem();

        group.OpenUntil.ShouldBe(At(openUntil));
    }

    [Fact]
    public void RN_005_a_segment_that_would_pass_the_maximum_of_the_workday_opens_a_new_one_instead_of_losing_its_exit()
    {
        var calendar = Around(Monday, Tuesday);

        var split = Group(calendar, In($"{Monday}T20:00"), Out($"{Tuesday}T04:00"), In($"{Tuesday}T09:00"), Out($"{Tuesday}T18:00"));
        var joined = Group(calendar, In($"{Monday}T20:00"), Out($"{Tuesday}T04:00"), In($"{Tuesday}T09:00"), Out($"{Tuesday}T11:00"));

        split.Select(group => (group.WorkdayDate, group.Pairing.Gross)).ShouldBe([(Day(Monday), Duration.FromHours(8)), (Day(Tuesday), Duration.FromHours(9))]);
        split.ShouldAllBe(group => group.Anomalies.Count == 0);
        joined.ShouldHaveSingleItem().Pairing.Gross.ShouldBe(Duration.FromHours(10));
    }

    [Fact]
    public void RN_005_b_a_punch_of_the_shift_of_another_date_after_the_reach_does_not_keep_an_entry_from_continuing_the_workday()
    {
        // Monday: 08:00–14:00 and more time from 15:00 without its exit; Tuesday: the exit at 14:00 without its entry. That exit is of the shift of the
        // Tuesday (RN-025 c): it opens its own workday and is not part of the segment of 15:00, which continues the Monday (b).
        var monday = Shift(($"{Monday}T08:00", $"{Monday}T14:00"));
        var tuesday = Shift(($"{Tuesday}T08:00", $"{Tuesday}T14:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));
        var tuesdayOut = Out($"{Tuesday}T14:00");

        var groups = Group(calendar, In($"{Monday}T08:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), tuesdayOut);

        groups.Select(group => (group.WorkdayDate, group.Scheduled, group.Ordinal)).ShouldBe([(Day(Monday), monday, 1), (Day(Tuesday), tuesday, 1)]);
        groups[0].OpenUntil.ShouldBe(At($"{Monday}T18:00"));
        groups[1].Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, tuesdayOut.PunchId)]);

        // The segment ends at that punch: a later punch of the Tuesday without a shift belongs to the workday it opened, not to the segment of 15:00.
        var later = Group(calendar, In($"{Monday}T08:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), tuesdayOut, Out($"{Tuesday}T20:00"));

        later.Select(group => group.WorkdayDate).ShouldBe([Day(Monday), Day(Tuesday)]);
    }

    [Fact]
    public void RN_023_a_near_duplicate_after_the_reach_does_not_keep_an_entry_from_continuing_the_workday()
    {
        // Without a schedule ClockIn + 16 h is 00:00. The exit at 00:00 closes the segment of 13:00, and its double tap 30 s later is a late punch of
        // the workday: it does not take the exit from the segment, so the entry of 13:00 continues the workday (b).
        var twice = Punch(PunchTypeCode.ClockOut, $"{Tuesday}T00:00:30");

        var group = Group(
            Around(Monday, Tuesday), In($"{Monday}T08:00"), Out($"{Monday}T12:00"), In($"{Monday}T13:00"), Out($"{Tuesday}T00:00"), twice).ShouldHaveSingleItem();

        group.Late.ShouldBe([twice]);
        group.Pairing.Gross.ShouldBe(Duration.FromHours(15));
    }

    [Fact]
    public void RN_023_a_double_tap_on_the_entry_does_not_change_the_workday_its_segment_goes_to()
    {
        // Without a schedule ClockIn + 16 h is 22:00, so the segment of 15:00 to 22:30 opens its own workday, with or without the double tap.
        var calendar = Around(Monday, Monday);
        var tap = Punch(PunchTypeCode.ClockIn, $"{Monday}T15:00:20");

        var single = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), Out($"{Monday}T22:30"));
        var doubled = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), tap, Out($"{Monday}T22:30"));

        single.Select(group => group.Pairing.Gross).ShouldBe([Duration.FromHours(8), Duration.FromMinutes((7 * 60) + 30)]);
        doubled.Select(group => group.Pairing.Gross).ShouldBe([Duration.FromHours(8), Duration.FromMinutes((7 * 60) + 30)]);
        doubled[1].Anomalies.ShouldBe([new OutOfSequence(tap.PunchId)]);
    }

    [Fact]
    public void RN_005_a_second_entry_before_the_deadline_stays_in_the_segment_of_the_entry_that_would_continue_the_workday()
    {
        // The entry at 16:00 would join the segment of 15:00 out of sequence (RN-022), so the exit at 23:00 is of that segment: it passes the reach of
        // 22:00, and the entry of 15:00 opens its own workday instead of losing it.
        var calendar = Around(Monday, Monday);
        var second = In($"{Monday}T16:00");

        var groups = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), second, Out($"{Monday}T23:00"));

        groups.Select(group => group.Pairing.Gross).ShouldBe([Duration.FromHours(8), Duration.FromHours(8)]);
        groups[1].Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);
    }

    [Fact]
    public void RN_023_a_double_tap_on_the_entry_across_the_reach_does_not_end_its_segment()
    {
        // ClockIn + 16 h is 22:00. The double tap of the entry of 21:59:40 comes after it, but stays in the segment: the exit at 23:00 is still read,
        // passes the reach, and the entry opens its own workday instead of losing it.
        var groups = Group(
            Around(Monday, Monday),
            In($"{Monday}T06:00"),
            Out($"{Monday}T16:00"),
            Punch(PunchTypeCode.ClockIn, $"{Monday}T21:59:40"),
            Punch(PunchTypeCode.ClockIn, $"{Monday}T22:00:10"),
            Out($"{Monday}T23:00"));

        groups.Select(group => group.Pairing.Gross).ShouldBe([Duration.FromHours(10), Duration.FromSeconds(3620)]);
    }

    [Theory]
    [InlineData("18:00")]
    [InlineData("19:00")]
    public void RN_005_an_entry_from_the_deadline_on_ends_the_segment_of_the_entry_that_continues_the_workday(string time)
    {
        // The segment of 15:00 would be due at 14:00 + 4 h: an entry from 18:00 on opens another workday (RN-005), so the exit at 01:00 is of that one
        // and does not keep the entry of 15:00 from continuing the Monday.
        var calendar = Around(Monday, Tuesday, (Monday, Shift(($"{Monday}T08:00", $"{Monday}T14:00"))));

        var groups = Group(calendar, In($"{Monday}T08:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), In($"{Monday}T{time}"), Out($"{Tuesday}T01:00"));

        groups.Select(group => group.Punches.Count).ShouldBe([3, 2]);
    }

    [Fact]
    public void RN_005_b_an_entry_that_RN_004_gives_to_another_shift_ends_the_segment_of_the_entry_that_continues_the_workday()
    {
        // The entry at 20:30 is of the shift of the Tuesday (00:00, within the window): it opens that workday, and the exit at 22:30 is of it.
        var tuesday = Shift(($"{Tuesday}T00:00", $"{Tuesday}T08:00"));
        var calendar = Around(Monday, Tuesday, (Tuesday, tuesday));

        var groups = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), In($"{Monday}T20:30"), Out($"{Monday}T22:30"));

        groups.Select(group => (group.WorkdayDate, group.Punches.Count)).ShouldBe([(Day(Monday), 3), (Day(Tuesday), 2)]);
    }

    [Fact]
    public void RN_005_the_deadline_of_the_segment_counts_from_the_entry_that_would_open_it()
    {
        // The entry at 18:30 opens after 14:00 + 4 h, so its segment is due only at ClockIn + 16 h (00:00): the entry at 20:00 stays in it and the
        // exit at 00:30 passes the reach. The entry of 18:30 opens its own workday instead of losing that exit.
        var calendar = Around(Monday, Tuesday, (Monday, Shift(($"{Monday}T08:00", $"{Monday}T14:00"))));

        var groups = Group(calendar, In($"{Monday}T08:00"), Out($"{Monday}T14:00"), In($"{Monday}T18:30"), In($"{Monday}T20:00"), Out($"{Tuesday}T00:30"));

        groups.Select(group => group.Punches.Count).ShouldBe([2, 3]);
        groups[1].Pairing.Gross.ShouldBe(Duration.FromHours(6));
    }

    [Fact]
    public void RN_005_b_the_exit_of_the_segment_within_the_reach_closes_it_and_a_later_punch_does_not_keep_the_entry_from_continuing_the_workday()
    {
        // The exit at 21:00 closes the segment of 15:00 within the reach of 22:00: the break that starts at 23:00 is not of it.
        var calendar = Around(Monday, Monday);
        var lateBreak = BreakStart($"{Monday}T23:00");

        var groups = Group(calendar, In($"{Monday}T06:00"), Out($"{Monday}T14:00"), In($"{Monday}T15:00"), Out($"{Monday}T21:00"), lateBreak);

        groups[0].Pairing.Gross.ShouldBe(Duration.FromHours(14));
        groups[1].Punches.ShouldBe([lateBreak]);
    }

    [Fact]
    public void RN_005_an_open_workday_stays_open_until_the_scheduled_end_plus_the_grace_or_the_entry_plus_the_maximum_whichever_comes_first()
    {
        var day = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var night = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));

        Group(Around(Monday, Monday, (Monday, day)), In($"{Monday}T09:00")).ShouldHaveSingleItem().OpenUntil.ShouldBe(At($"{Monday}T22:00"));
        Group(Around(Monday, Tuesday), In($"{Monday}T09:00")).ShouldHaveSingleItem().OpenUntil.ShouldBe(At($"{Tuesday}T01:00"));
        Group(Around(Monday, Tuesday, (Monday, night)), In($"{Monday}T21:55")).ShouldHaveSingleItem().OpenUntil.ShouldBe(At($"{Tuesday}T10:00"));

        var shortShift = Shift(($"{Monday}T09:00", $"{Tuesday}T03:00"));
        Group(Around(Monday, Tuesday, (Monday, shortShift)), In($"{Monday}T09:00")).ShouldHaveSingleItem().OpenUntil.ShouldBe(At($"{Tuesday}T01:00"));
    }

    [Theory]
    [InlineData("2027-01-18T21:59", 1)]
    [InlineData("2027-01-18T22:00", 2)]
    public void RN_005_an_entry_while_the_workday_is_open_is_out_of_sequence_in_it_and_from_its_deadline_on_opens_another(string entry, int workdays)
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));
        var first = In($"{Monday}T09:00");
        var second = In(entry);

        var groups = Group(calendar, first, second);

        groups.Count.ShouldBe(workdays);
        groups[0].Anomalies.ShouldContain(workdays == 1 ? new OutOfSequence(second.PunchId) : (PairingAnomaly)new MissingPunch(PunchTypeCode.ClockOut, first.PunchId));
    }

    [Theory]
    [InlineData("2027-01-19T00:30", false)]
    [InlineData("2027-01-19T01:00", false)]
    [InlineData("2027-01-19T01:01", true)]
    public void RN_005_a_late_exit_joins_the_open_workday_up_to_its_entry_plus_the_maximum_and_after_it_enters_out_of_sequence(string exit, bool late)
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Monday, shift));
        var clockIn = In($"{Monday}T09:00");
        var clockOut = Out(exit);

        var group = Group(calendar, clockIn, clockOut).ShouldHaveSingleItem();

        group.Punches.ShouldBe([clockIn, clockOut]);
        if (late)
        {
            group.Late.ShouldBe([clockOut]);
            group.Pairing.Gross.ShouldBe(Duration.Zero);
            group.OpenUntil.ShouldBe(At($"{Monday}T22:00"));
            group.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockOut, clockIn.PunchId), new OutOfSequence(clockOut.PunchId)]);
        }
        else
        {
            group.Late.ShouldBeEmpty();
            group.OpenUntil.ShouldBeNull();
            group.Pairing.Gross.ShouldBe(clockOut.At - clockIn.At);
            group.Anomalies.ShouldBeEmpty();
        }
    }

    [Fact]
    public void RN_005_after_a_late_exit_the_next_entry_opens_a_new_workday()
    {
        var calendar = Around(Monday, Tuesday);
        var late = Out($"{Tuesday}T02:00");

        var groups = Group(calendar, In($"{Monday}T09:00"), late, In($"{Tuesday}T09:00"), Out($"{Tuesday}T17:00"));

        groups.Count.ShouldBe(2);
        groups[0].Late.ShouldBe([late]);
        groups[1].WorkdayDate.ShouldBe(Day(Tuesday));
        groups[1].Pairing.Gross.ShouldBe(Duration.FromHours(8));
    }

    [Fact]
    public void RN_005_without_a_schedule_the_first_exit_after_the_maximum_is_the_late_exit_whatever_its_date_and_zone()
    {
        // Nothing gives the exit of the Wednesday to another shift, so it is the late exit of RN-005. A bound by date would depend on the zone, and
        // without schedules the grouping does not (INV-04).
        var clockOut = Out($"{Wednesday}T10:00");

        foreach (var zone in new[] { MexicoCity, Mazatlan })
        {
            var group = Group(Around(zone, Monday, Wednesday), In($"{Monday}T09:00"), clockOut).ShouldHaveSingleItem();

            group.Late.ShouldBe([clockOut]);
            group.OpenUntil.ShouldBe(At($"{Tuesday}T01:00"));
        }
    }

    [Fact]
    public void RN_005_only_the_first_exit_after_the_maximum_is_the_late_exit_and_any_other_punch_after_it_opens_its_own_workday()
    {
        var calendar = Around(Monday, Tuesday);
        var late = Out($"{Tuesday}T02:00");
        var second = Out($"{Tuesday}T03:00");
        var lateBreak = BreakStart($"{Tuesday}T02:00");

        var twoExits = Group(calendar, In($"{Monday}T09:00"), late, second);
        var aBreak = Group(calendar, In($"{Monday}T09:00"), lateBreak);

        twoExits.Select(group => group.Punches.Count).ShouldBe([2, 1]);
        twoExits[0].Late.ShouldBe([late]);
        twoExits[1].Punches.ShouldBe([second]);
        aBreak.Count.ShouldBe(2);
        aBreak[0].Late.ShouldBeEmpty();
        aBreak[1].Punches.ShouldBe([lateBreak]);
    }

    [Fact]
    public void RN_025_the_punches_of_the_next_shift_without_its_entry_open_its_workday_instead_of_entering_the_open_one_late()
    {
        // The Monday has no exit and the Tuesday no entry: the punches of the Tuesday are its own workday, with MissingPunch(ClockIn) (RN-025 c).
        var monday = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var tuesday = Shift(($"{Tuesday}T09:00", $"{Tuesday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));
        var clockIn = In($"{Monday}T09:00");
        var clockOut = Out($"{Tuesday}T18:00");

        var withBreak = Group(calendar, clockIn, BreakStart($"{Tuesday}T13:00"), BreakEnd($"{Tuesday}T14:00"), clockOut);
        var onlyTheExit = Group(calendar, clockIn, clockOut);

        foreach (var groups in new[] { withBreak, onlyTheExit })
        {
            groups.Count.ShouldBe(2);
            groups[0].Punches.ShouldBe([clockIn]);
            groups[0].OpenUntil.ShouldBe(At($"{Monday}T22:00"));
            groups[1].WorkdayDate.ShouldBe(Day(Tuesday));
            groups[1].Scheduled.ShouldBe(tuesday);
            groups[1].Punches[^1].ShouldBe(clockOut);
            groups[1].Anomalies.OfType<MissingPunch>().ShouldContain(missing => missing.Missing == PunchTypeCode.ClockIn);
        }

        withBreak[1].Punches.Count.ShouldBe(3);
    }

    [Fact]
    public void RN_005_with_the_workday_open_an_exit_up_to_its_entry_plus_the_maximum_joins_it_even_within_the_next_shift()
    {
        // RN-005 as written: the exit at 05:00 is within 14:00 + 16 h, so it closes the open workday, although it is also in the shift of the Tuesday.
        var monday = Shift(($"{Monday}T14:00", $"{Monday}T22:00"));
        var tuesday = Shift(($"{Tuesday}T02:00", $"{Tuesday}T10:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        var group = Group(calendar, In($"{Monday}T14:00"), Out($"{Tuesday}T05:00")).ShouldHaveSingleItem();

        group.Pairing.Gross.ShouldBe(Duration.FromHours(15));
        group.OpenUntil.ShouldBeNull();
    }

    [Fact]
    public void RN_025_an_exit_without_its_entry_belongs_to_the_shift_that_contains_it_up_to_the_grace_after_its_end()
    {
        var night = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var calendar = Around(Monday, Tuesday, (Monday, night));
        var clockOut = Out($"{Tuesday}T06:10");

        var group = Group(calendar, clockOut).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Monday));
        group.Scheduled.ShouldBe(night);
        group.OpenUntil.ShouldBeNull();
        group.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, clockOut.PunchId)]);
    }

    [Theory]
    [InlineData("2027-01-19T09:59", "2027-01-18")]
    [InlineData("2027-01-19T10:00", "2027-01-19")]
    public void RN_025_the_containment_of_an_exit_without_its_entry_ends_at_the_grace(string exit, string expectedDate)
    {
        var night = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var calendar = Around(Monday, Tuesday, (Monday, night));

        Group(calendar, Out(exit)).ShouldHaveSingleItem().WorkdayDate.ShouldBe(Day(expectedDate));
    }

    [Fact]
    public void RN_005_after_an_exit_without_its_entry_a_new_entry_continues_the_workday_as_after_any_exit()
    {
        // RN-005: "tras un ClockOut" does not ask that the exit have its entry.
        var orphan = Out($"{Monday}T08:00");
        var withoutSchedule = Group(Around(Monday, Monday), orphan, In($"{Monday}T09:00"), Out($"{Monday}T10:00")).ShouldHaveSingleItem();

        withoutSchedule.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, orphan.PunchId)]);
        withoutSchedule.Pairing.Gross.ShouldBe(Duration.FromHours(1));

        // (a) The same split shift: the exit at 12:00 without its entry and the segment of 18:00 to 21:00 are one workday, not a DoubleShift.
        // The gap of 6 h is not below the merge gap, so only (a) joins them.
        var split = Shift(($"{Monday}T09:00", $"{Monday}T12:00"), ($"{Monday}T18:00", $"{Monday}T21:00"));
        var lunch = Out($"{Monday}T12:00");
        var splitGroup = Group(Around(Monday, Monday, (Monday, split)), lunch, In($"{Monday}T18:00"), Out($"{Monday}T21:00")).ShouldHaveSingleItem();

        splitGroup.Scheduled.ShouldBe(split);
        splitGroup.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, lunch.PunchId)]);
        splitGroup.Pairing.Gross.ShouldBe(Duration.FromHours(3));

        // (b) with a gap not below the merge gap, another workday.
        Group(Around(Monday, Monday), orphan, In($"{Monday}T14:00"), Out($"{Monday}T15:00")).Count.ShouldBe(2);
    }

    [Fact]
    public void RN_005_after_an_exit_without_its_entry_the_maximum_of_the_workday_counts_from_the_entry_that_continues_it()
    {
        // ClockIn + 16 h is 07:00 + 16 h = 23:00, not 06:00 + 16 h: the exit at 22:30 closes the segment of the workday.
        var group = Group(Around(Monday, Monday), Out($"{Monday}T06:00"), In($"{Monday}T07:00"), Out($"{Monday}T22:30")).ShouldHaveSingleItem();

        group.Pairing.Gross.ShouldBe(Duration.FromMinutes((15 * 60) + 30));
        group.OpenUntil.ShouldBeNull();
    }

    [Fact]
    public void RN_022_an_exit_after_a_closed_segment_within_the_reach_of_the_workday_stays_in_it_without_its_entry()
    {
        var calendar = Around(Monday, Monday);
        var second = Out($"{Monday}T20:00");

        var group = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T14:00"), second).ShouldHaveSingleItem();

        group.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, second.PunchId)]);
        group.Pairing.Gross.ShouldBe(Duration.FromHours(5));
    }

    [Fact]
    public void RN_025_an_exit_of_the_next_shift_within_the_reach_of_a_closed_workday_opens_the_workday_of_that_shift()
    {
        // The night of the Monday is closed at 06:00 and reaches 14:00; the exit at 13:00 without its entry is of the shift of the Tuesday (RN-025 c).
        var night = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var morning = Shift(($"{Tuesday}T08:00", $"{Tuesday}T13:00"));
        var calendar = Around(Monday, Tuesday, (Monday, night), (Tuesday, morning));
        var orphan = Out($"{Tuesday}T13:00");

        var groups = Group(calendar, In($"{Monday}T22:00"), Out($"{Tuesday}T06:00"), orphan);

        groups.Count.ShouldBe(2);
        groups[0].Pairing.Anomalies.ShouldBeEmpty();
        groups[0].Pairing.Gross.ShouldBe(Duration.FromHours(8));
        groups[1].WorkdayDate.ShouldBe(Day(Tuesday));
        groups[1].Scheduled.ShouldBe(morning);
        groups[1].Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, orphan.PunchId)]);
    }

    [Fact]
    public void RN_004_an_entry_while_a_workday_without_a_shift_is_open_opens_the_workday_of_the_shift_that_RN_004_gives_it()
    {
        // The second workday of the Monday did not take the shift (DoubleShift) and has no exit; the entry at 08:55 on Tuesday is of the Tuesday.
        var monday = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var tuesday = Shift(($"{Tuesday}T09:00", $"{Tuesday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        var groups = Group(
            calendar, In($"{Monday}T09:00"), Out($"{Monday}T10:00"), In($"{Monday}T17:00"), In($"{Tuesday}T08:55"), Out($"{Tuesday}T18:00"));

        groups.Select(group => (group.WorkdayDate, group.Scheduled)).ShouldBe([(Day(Monday), monday), (Day(Monday), null), (Day(Tuesday), tuesday)]);
        groups[1].OpenUntil.ShouldBe(At($"{Tuesday}T09:00"));
        groups[2].Pairing.Gross.ShouldBe(Duration.FromMinutes((9 * 60) + 5));
        groups[2].Anomalies.ShouldBeEmpty();

        // Out of the window and of the shift, the entry at 08:00 takes no shift; the entry at 13:58 opens the workday of the shift.
        var afternoon = Shift(($"{Monday}T14:00", $"{Monday}T22:00"));
        var early = Group(Around(Monday, Monday, (Monday, afternoon)), In($"{Monday}T08:00"), In($"{Monday}T13:58"), Out($"{Monday}T22:00"));

        early.Select(group => group.Scheduled).ShouldBe([null, afternoon]);
        early[0].OpenUntil.ShouldBe(At($"{Tuesday}T00:00"));
    }

    [Fact]
    public void RN_023_a_near_duplicate_stays_in_its_workday_out_of_sequence_even_when_the_workday_has_no_shift_of_its_own()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));
        var entryTwice = Punch(PunchTypeCode.ClockIn, $"{Monday}T17:00:20");
        var exitTwice = Punch(PunchTypeCode.ClockOut, $"{Monday}T18:30:20");

        // The second workday of the Monday is a DoubleShift without the shift; the double taps are of it, not of the shift of its date.
        var open = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T10:00"), In($"{Monday}T17:00"), entryTwice);
        var closed = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T10:00"), In($"{Monday}T17:00"), Out($"{Monday}T18:30"), exitTwice);

        open.Count.ShouldBe(2);
        open[1].Punches[^1].ShouldBe(entryTwice);
        open[1].Anomalies.ShouldContain(new OutOfSequence(entryTwice.PunchId));
        closed.Count.ShouldBe(2);
        closed[1].Anomalies.ShouldBe([new OutOfSequence(exitTwice.PunchId)]);

        // An entry at 04:30, out of the window, takes no shift; the double tap of its exit stays in it and does not take the shift.
        var early = Group(calendar, In($"{Monday}T04:30"), Out($"{Monday}T13:00"), Punch(PunchTypeCode.ClockOut, $"{Monday}T13:00:20")).ShouldHaveSingleItem();

        early.Scheduled.ShouldBeNull();
        early.Pairing.Gross.ShouldBe(Duration.FromMinutes((8 * 60) + 30));
    }

    [Theory]
    [InlineData("2027-01-18T05:00:30", 1)]
    [InlineData("2027-01-18T05:00:31", 2)]
    public void RN_023_the_window_of_the_near_duplicate_includes_its_edge(string second, int workdays)
    {
        // The first entry is 30 s out of the window of RN-004 and the second within it: only as a near duplicate (60 s) does it stay.
        var calendar = Around(Monday, Monday, (Monday, Shift(($"{Monday}T09:00", $"{Monday}T18:00"))));

        Group(calendar, Punch(PunchTypeCode.ClockIn, $"{Monday}T04:59:30"), Punch(PunchTypeCode.ClockIn, second)).Count.ShouldBe(workdays);
    }

    [Fact]
    public void RN_023_a_near_duplicate_after_the_maximum_or_after_a_late_exit_is_a_late_punch_of_its_workday()
    {
        var calendar = Around(Monday, Tuesday);
        var late = Out($"{Tuesday}T02:00");
        var lateTwice = Punch(PunchTypeCode.ClockOut, $"{Tuesday}T02:00:30");
        var lastExit = Punch(PunchTypeCode.ClockOut, $"{Tuesday}T00:59:50");
        var pastTheReach = Punch(PunchTypeCode.ClockOut, $"{Tuesday}T01:00:30");
        var atTheReach = Punch(PunchTypeCode.ClockOut, $"{Tuesday}T01:00:00");

        var afterLate = Group(calendar, In($"{Monday}T09:00"), late, lateTwice).ShouldHaveSingleItem();
        var afterClose = Group(calendar, In($"{Monday}T09:00"), lastExit, pastTheReach).ShouldHaveSingleItem();
        var onTheEdge = Group(calendar, In($"{Monday}T09:00"), lastExit, atTheReach).ShouldHaveSingleItem();

        afterLate.Late.ShouldBe([late, lateTwice]);
        afterClose.Late.ShouldBe([pastTheReach]);
        afterClose.OpenUntil.ShouldBeNull();
        afterClose.Anomalies.ShouldBe([new OutOfSequence(pastTheReach.PunchId)]);

        // At ClockIn + open_workday_max_hours it is still within the reach, like any punch.
        onTheEdge.Late.ShouldBeEmpty();
        onTheEdge.Anomalies.ShouldBe([new OutOfSequence(atTheReach.PunchId)]);

        // A late near duplicate that is not an exit leaves the late exit to come.
        var breakTwice = Punch(PunchTypeCode.BreakStart, $"{Tuesday}T01:00:30");
        var exit = Out($"{Tuesday}T02:00");
        var beforeTheExit = Group(calendar, In($"{Monday}T09:00"), Punch(PunchTypeCode.BreakStart, $"{Tuesday}T00:59:50"), breakTwice, exit);

        beforeTheExit.ShouldHaveSingleItem().Late.ShouldBe([breakTwice, exit]);
    }

    [Fact]
    public void RN_023_only_a_punch_of_the_same_type_as_the_last_one_is_a_near_duplicate()
    {
        // The entry at 04:30, out of the window, takes no shift. The entry at 09:00, 30 s after its exit, is not a near duplicate: RN-004 gives it the
        // shift of its date, which no workday took, and it opens the workday that takes it.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        var groups = Group(calendar, In($"{Monday}T04:30"), Punch(PunchTypeCode.ClockOut, $"{Monday}T08:59:30"), In($"{Monday}T09:00"), Out($"{Monday}T18:00"));

        groups.Select(group => group.Scheduled).ShouldBe([null, shift]);
    }

    [Fact]
    public void RN_025_a_punch_that_is_not_an_entry_leaves_the_workday_only_for_the_shift_of_another_date()
    {
        // The entry at 04:30 takes no shift; the second exit at 14:00 is within the shift of the same date, which is not another shift for it.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var second = Out($"{Monday}T14:00");

        var group = Group(Around(Monday, Monday, (Monday, shift)), In($"{Monday}T04:30"), Out($"{Monday}T13:00"), second).ShouldHaveSingleItem();

        group.Scheduled.ShouldBeNull();
        group.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, second.PunchId)]);
    }

    [Fact]
    public void RN_005_b_an_entry_in_the_shift_of_its_date_that_another_workday_took_is_not_another_shift()
    {
        // The first workday takes the shift at 05:30; the second (12:30, after 6.5 h) is a DoubleShift; the entry at 14:00, 1 h after its exit, continues it.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        var groups = Group(
            calendar, In($"{Monday}T05:30"), Out($"{Monday}T06:00"), In($"{Monday}T12:30"), Out($"{Monday}T13:00"), In($"{Monday}T14:00"), Out($"{Monday}T15:00"));

        groups.Select(group => group.Scheduled).ShouldBe([shift, null]);
        groups[1].Pairing.Gross.ShouldBe(Duration.FromMinutes(90));
    }

    [Fact]
    public void The_values_of_RN_004_RN_005_and_RN_023_come_from_the_rules_and_are_not_the_ones_of_the_catalog()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var scheduled = Around(Monday, Tuesday, (Monday, shift));
        var plain = Around(Monday, Tuesday);

        // workday_association_window_minutes = 60: 08:00 takes the shift and 07:59 does not.
        var window = Rules with { AssociationWindow = Duration.FromMinutes(60) };
        GroupWith(window, scheduled, In($"{Monday}T08:00")).ShouldHaveSingleItem().Scheduled.ShouldBe(shift);
        GroupWith(window, scheduled, In($"{Monday}T07:59")).ShouldHaveSingleItem().Scheduled.ShouldBeNull();

        // segment_merge_gap_hours = 2: a gap of 1:59 continues the workday and one of 2:00 opens another.
        var gap = Rules with { MergeGap = Duration.FromHours(2) };
        GroupWith(gap, plain, In($"{Monday}T08:00"), Out($"{Monday}T12:00"), In($"{Monday}T13:59")).Count.ShouldBe(1);
        GroupWith(gap, plain, In($"{Monday}T08:00"), Out($"{Monday}T12:00"), In($"{Monday}T14:00")).Count.ShouldBe(2);

        // missing_clockout_grace_hours = 1 and open_workday_max_hours = 10.
        var grace = Rules with { MissingClockOutGrace = Duration.FromHours(1) };
        GroupWith(grace, scheduled, In($"{Monday}T09:00")).ShouldHaveSingleItem().OpenUntil.ShouldBe(At($"{Monday}T19:00"));
        var maximum = Rules with { OpenWorkdayMax = Duration.FromHours(10) };
        GroupWith(maximum, plain, In($"{Monday}T09:00")).ShouldHaveSingleItem().OpenUntil.ShouldBe(At($"{Monday}T19:00"));
        GroupWith(maximum, plain, In($"{Monday}T09:00"), Out($"{Monday}T19:01")).ShouldHaveSingleItem().Late.Count.ShouldBe(1);

        // duplicate_window_seconds = 30: the second entry 31 s after the first is no longer a near duplicate and RN-004 gives it the shift.
        var duplicates = Rules with { DuplicateWindow = Duration.FromSeconds(30) };
        GroupWith(duplicates, scheduled, Punch(PunchTypeCode.ClockIn, $"{Monday}T04:59:30"), Punch(PunchTypeCode.ClockIn, $"{Monday}T05:00:00")).Count.ShouldBe(1);
        GroupWith(duplicates, scheduled, Punch(PunchTypeCode.ClockIn, $"{Monday}T04:59:30"), Punch(PunchTypeCode.ClockIn, $"{Monday}T05:00:01")).Count.ShouldBe(2);
    }

    [Fact]
    public void RN_005_only_the_first_workday_that_RN_004_gives_a_shift_takes_it()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));

        // The second entry is in the same shift, but the gap of 7 h is not below the merge gap and the shift is not split.
        var groups = Group(calendar, In($"{Monday}T09:00"), Out($"{Monday}T10:00"), In($"{Monday}T17:00"), Out($"{Monday}T18:00"));

        groups.Select(group => group.Scheduled).ShouldBe([shift, null]);
        groups[1].DoubleShift.ShouldBeTrue();
    }

    [Fact]
    public void RN_002_and_RN_003_each_workday_takes_the_zone_of_the_local_date_of_its_first_punch_and_keeps_it()
    {
        // CP-29: departure on Monday 8 March from Mexico City; the Tuesday is in Culiacán (America/Mazatlan). Scheduling gives each day its zone.
        var days = new[]
        {
            new CalendarDay(Day("2027-03-07"), MexicoCity, null),
            new CalendarDay(Day("2027-03-08"), MexicoCity, null),
            new CalendarDay(Day("2027-03-09"), Mazatlan, null),
            new CalendarDay(Day("2027-03-10"), Mazatlan, null),
        };
        var calendar = WorkdayCalendar.Of(days);
        var monday = Punch(PunchTypeCode.ClockIn, "2027-03-08T12:00");
        var mondayOut = new WorkdayPunch(NewId(), PunchTypeCode.ClockOut, Calendars.At("2027-03-09T00:30", Mazatlan), Calendars.At("2027-03-09T00:30", Mazatlan), PunchStatusCode.Valid);
        var tuesday = new WorkdayPunch(NewId(), PunchTypeCode.ClockIn, Calendars.At("2027-03-09T09:05", Mazatlan), Calendars.At("2027-03-09T09:05", Mazatlan), PunchStatusCode.Valid);

        var groups = WorkdayGrouping.Group([monday, mondayOut, tuesday], calendar, Rules);

        groups.Select(group => (group.WorkdayDate, group.ReferenceZone.Id)).ShouldBe(
            [(Day("2027-03-08"), "America/Mexico_City"), (Day("2027-03-09"), "America/Mazatlan")]);

        // The exit at 00:30 in Culiacán falls on the Tuesday, whose zone is America/Mazatlan; the workday of the Monday keeps Mexico City (RN-003).
        // 00:30 there is 01:30 in Mexico City, 13.5 real hours after the entry.
        calendar.At(calendar.DayOf(mondayOut.At)).Zone.ShouldBe(Mazatlan);
        groups[0].Punches.ShouldBe([monday, mondayOut]);
        groups[0].Pairing.Gross.ShouldBe(Duration.FromMinutes((13 * 60) + 30));
    }

    [Fact]
    public void RN_024_an_entry_that_syncs_late_joins_the_exit_that_was_alone_as_if_it_had_arrived_in_time()
    {
        var night = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var calendar = Around(Monday, Tuesday, (Monday, night));
        var clockOut = Out($"{Tuesday}T06:00");
        var offline = Punch(PunchTypeCode.ClockIn, $"{Monday}T21:58", receivedAt: At($"{Tuesday}T12:00"));

        var before = Group(calendar, clockOut).ShouldHaveSingleItem();
        var after = Group(calendar, clockOut, offline).ShouldHaveSingleItem();

        before.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, clockOut.PunchId)]);
        after.WorkdayDate.ShouldBe(Day(Monday));
        after.Anomalies.ShouldBeEmpty();
        after.Pairing.Gross.ShouldBe(Duration.FromMinutes(482));
    }

    [Fact]
    public void RN_024_example_an_offline_entry_before_an_online_one_opens_the_segment_and_regroups_nothing_else()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Monday, (Monday, shift));
        var online = In($"{Monday}T09:10");
        var offline = Punch(PunchTypeCode.ClockIn, $"{Monday}T08:55", receivedAt: At($"{Monday}T12:00"));

        var group = Group(calendar, online, offline, Out($"{Monday}T18:00")).ShouldHaveSingleItem();

        group.Pairing.Segments.ShouldHaveSingleItem().Start.ShouldBe(offline);
        group.Anomalies.ShouldBe([new OutOfSequence(online.PunchId)]);
    }

    [Fact]
    public void RN_020_an_invalidated_punch_does_not_open_or_join_a_workday()
    {
        var calendar = Around(Monday, Monday);

        var groups = Group(calendar, In($"{Monday}T07:00", PunchStatusCode.Invalidated), In($"{Monday}T09:00"), Out($"{Monday}T17:00"));

        groups.ShouldHaveSingleItem().Punches.Count.ShouldBe(2);
        Group(calendar, In($"{Monday}T07:00", PunchStatusCode.Invalidated)).ShouldBeEmpty();
    }

    [Fact]
    public void RN_023_a_double_tap_on_the_exit_stays_in_its_workday_out_of_sequence()
    {
        var calendar = Around(Monday, Monday);
        var clockOut = Out($"{Monday}T18:00");
        var tap = clockOut with { PunchId = NewId(), At = clockOut.At + Duration.FromSeconds(20) };

        var group = Group(calendar, In($"{Monday}T09:00"), clockOut, tap).ShouldHaveSingleItem();

        group.Anomalies.ShouldBe([new OutOfSequence(tap.PunchId)]);
    }

    [Fact]
    public void The_workdays_of_a_date_are_numbered_in_order()
    {
        var calendar = Around(Monday, Monday);

        var groups = Group(
            calendar,
            In($"{Monday}T00:30"), Out($"{Monday}T01:00"),
            In($"{Monday}T08:00"), Out($"{Monday}T09:00"),
            In($"{Monday}T16:00"), Out($"{Monday}T17:00"));

        groups.Select(group => group.Ordinal).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void A_change_of_zone_between_two_days_gives_an_instant_in_both_to_the_earliest_and_one_in_neither_to_the_previous()
    {
        var tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

        // Monday in Tijuana (UTC−8) and Tuesday in Mexico City (UTC−6): 07:00Z is in both.
        var overlap = WorkdayCalendar.Of(
        [
            new CalendarDay(Day("2027-01-17"), tijuana, null),
            new CalendarDay(Day(Monday), tijuana, null),
            new CalendarDay(Day(Tuesday), MexicoCity, null),
            new CalendarDay(Day("2027-01-20"), MexicoCity, null),
        ]);

        // Monday in Mexico City and Tuesday in Tijuana: 07:00Z is in neither.
        var gap = WorkdayCalendar.Of(
        [
            new CalendarDay(Day("2027-01-17"), MexicoCity, null),
            new CalendarDay(Day(Monday), MexicoCity, null),
            new CalendarDay(Day(Tuesday), tijuana, null),
            new CalendarDay(Day("2027-01-20"), tijuana, null),
        ]);

        var instant = Instant.FromUtc(2027, 1, 19, 7, 0);
        overlap.At(overlap.DayOf(instant)).Date.ShouldBe(Day(Monday));
        gap.At(gap.DayOf(instant)).Date.ShouldBe(Day(Monday));
        gap.At(gap.DayOf(Instant.FromUtc(2027, 1, 19, 8, 0))).Date.ShouldBe(Day(Tuesday));
    }

    [Fact]
    public void The_calendar_has_consecutive_days_with_segments_and_covers_the_day_before_and_after_each_punch()
    {
        var day = new CalendarDay(Day(Monday), MexicoCity, null);

        Should.Throw<ArgumentException>(() => WorkdayCalendar.Of([]));
        Should.Throw<ArgumentException>(() => WorkdayCalendar.Of([day, day]));
        Should.Throw<ArgumentException>(() => WorkdayCalendar.Of([day, day with { Date = Day("2027-01-20") }]));
        Should.Throw<ArgumentException>(() => WorkdayCalendar.Of([day with { Scheduled = Shift() }]));
        Should.Throw<ArgumentException>(() => WorkdayCalendar.Of([day, null!]));

        var calendar = Around(Monday, Monday);
        Should.Throw<ArgumentException>(() => Group(calendar, In("2027-01-17T12:00")));
        Should.Throw<ArgumentException>(() => Group(calendar, In("2027-01-19T12:00")));
        Should.Throw<ArgumentException>(() => Group(calendar, In("2027-01-16T12:00")));
        Should.Throw<ArgumentException>(() => Group(calendar, In("2027-01-21T12:00")));
        Group(calendar, In($"{Monday}T00:00"), Out($"{Monday}T23:59")).ShouldHaveSingleItem();
    }

    [Fact]
    public void The_windows_of_the_rules_may_be_zero()
    {
        var rules = Rules with { AssociationWindow = Duration.Zero, MergeGap = Duration.Zero, MissingClockOutGrace = Duration.Zero, DuplicateWindow = Duration.Zero };

        WorkdayGrouping.Group([], Around(Monday, Monday), rules).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, -1)]
    [InlineData(2, -1)]
    [InlineData(3, 0)]
    [InlineData(4, -1)]
    public void The_values_of_the_rules_are_not_negative_and_the_maximum_is_positive(int which, int seconds)
    {
        var value = Duration.FromSeconds(seconds);
        var rules = which switch
        {
            0 => Rules with { AssociationWindow = value },
            1 => Rules with { MergeGap = value },
            2 => Rules with { MissingClockOutGrace = value },
            3 => Rules with { OpenWorkdayMax = value },
            _ => Rules with { DuplicateWindow = value },
        };

        Should.Throw<ArgumentException>(() => WorkdayGrouping.Group([], Around(Monday, Monday), rules));
    }

    [Fact]
    public void RN_160_an_entry_reassigned_to_the_day_before_opens_a_workday_of_that_date_and_its_exit_follows_it()
    {
        var calendar = Around(Monday, Tuesday);

        Group(calendar, In($"{Tuesday}T03:00"), Out($"{Tuesday}T04:00")).ShouldHaveSingleItem().WorkdayDate.ShouldBe(Day(Tuesday), "RN-004 alone");
        var group = Group(calendar, In($"{Tuesday}T03:00") with { AssignedDate = Day(Monday) }, Out($"{Tuesday}T04:00")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Monday));
        group.ReferenceZone.ShouldBe(MexicoCity);
        group.Scheduled.ShouldBeNull();
        group.Pairing.Gross.ShouldBe(Duration.FromHours(1));
        group.Anomalies.ShouldBeEmpty();
    }

    [Fact]
    public void RN_160_a_reassigned_entry_takes_the_free_shift_of_its_date_when_it_comes_before_that_shift_ends()
    {
        var monday = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var tuesday = Shift(($"{Tuesday}T02:00", $"{Tuesday}T10:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        // 2:30 after the start of the Monday and 1:30 before that of the Tuesday: RN-004 gives it the Tuesday; the correction, the Monday and its shift.
        var alone = Group(calendar, In($"{Tuesday}T00:30"), Out($"{Tuesday}T06:00")).ShouldHaveSingleItem();
        var reassigned = Group(calendar, In($"{Tuesday}T00:30") with { AssignedDate = Day(Monday) }, Out($"{Tuesday}T06:00")).ShouldHaveSingleItem();

        (alone.WorkdayDate, alone.Scheduled).ShouldBe((Day(Tuesday), tuesday));
        (reassigned.WorkdayDate, reassigned.Scheduled).ShouldBe((Day(Monday), monday));
    }

    [Fact]
    public void RN_160_a_reassigned_entry_after_the_end_of_the_shift_of_its_date_takes_no_shift()
    {
        var monday = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday));

        var group = Group(calendar, In($"{Tuesday}T03:00") with { AssignedDate = Day(Monday) }, Out($"{Tuesday}T04:00")).ShouldHaveSingleItem();

        group.WorkdayDate.ShouldBe(Day(Monday));
        group.Scheduled.ShouldBeNull("as RN-004 leaves out of a shift an entry after its end");
    }

    [Fact]
    public void RN_160_a_reassigned_exit_moves_its_workday_which_gives_up_its_shift_and_takes_the_free_one_of_the_new_date()
    {
        var monday = Shift(($"{Monday}T22:00", $"{Tuesday}T06:00"));
        var tuesday = Shift(($"{Tuesday}T02:00", $"{Tuesday}T10:00"));
        var calendar = Around(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday));

        var moved = Group(calendar, In($"{Tuesday}T00:30"), Out($"{Tuesday}T06:00") with { AssignedDate = Day(Monday) }).ShouldHaveSingleItem();

        (moved.WorkdayDate, moved.Ordinal, moved.Scheduled).ShouldBe((Day(Monday), 1, monday));
        moved.Pairing.Gross.ShouldBe(Duration.FromMinutes(330));
    }

    [Fact]
    public void RN_160_a_reassigned_exit_of_a_workday_that_starts_after_the_shift_of_the_new_date_moves_it_without_a_shift()
    {
        var tuesday = Shift(($"{Tuesday}T09:00", $"{Tuesday}T18:00"));
        var calendar = Around(Monday, Tuesday, (Monday, Shift(($"{Monday}T09:00", $"{Monday}T18:00"))), (Tuesday, tuesday));

        var moved = Group(calendar, In($"{Tuesday}T09:00"), Out($"{Tuesday}T18:00") with { AssignedDate = Day(Monday) }).ShouldHaveSingleItem();

        (moved.WorkdayDate, moved.Scheduled).ShouldBe((Day(Monday), (ScheduledHours?)null));
    }

    [Fact]
    public void RN_160_an_entry_reassigned_elsewhere_does_not_continue_the_workday_it_would_join()
    {
        var calendar = Around(Monday, Tuesday);

        // Without a shift a gap of 30 minutes continues the workday (RN-005 b); the entry the correction gave the Tuesday opens a workday of that date.
        var alone = Group(calendar, In($"{Monday}T20:00"), Out($"{Monday}T22:00"), In($"{Monday}T22:30"), Out($"{Tuesday}T01:00"));
        var reassigned = Group(
            calendar, In($"{Monday}T20:00"), Out($"{Monday}T22:00"), In($"{Monday}T22:30") with { AssignedDate = Day(Tuesday) }, Out($"{Tuesday}T01:00"));

        alone.Select(static group => (group.WorkdayDate, group.Ordinal)).ShouldBe([(Day(Monday), 1)]);
        reassigned.Select(static group => (group.WorkdayDate, group.Ordinal)).ShouldBe([(Day(Monday), 1), (Day(Tuesday), 1)]);
        reassigned.Select(static group => group.Pairing.Gross).ShouldBe([Duration.FromHours(2), Duration.FromMinutes(150)]);
    }

    [Fact]
    public void RN_160_a_date_more_than_a_day_from_its_punch_is_ignored_and_RN_004_decides_whichever_days_the_calendar_covers()
    {
        // The Wednesday is two days from the Monday: a calendar of Sunday to Tuesday does not cover it and one of Saturday to Thursday does.
        foreach (var calendar in new[] { Around(Monday, Monday), Around("2027-01-17", Wednesday) })
        {
            var group = Group(calendar, In($"{Monday}T09:00") with { AssignedDate = Day(Wednesday) }, Out($"{Monday}T18:00")).ShouldHaveSingleItem();

            group.WorkdayDate.ShouldBe(Day(Monday));
        }
    }

    [Fact]
    public void RN_160_a_workday_with_a_punch_two_days_from_the_date_of_a_correction_keeps_the_date_and_the_shift_of_RN_004()
    {
        // An exit of the Tuesday given the Wednesday would move a workday whose entry is on the Monday: it stays where RN-004 puts it.
        var moved = Group(Around(Monday, Tuesday), In($"{Monday}T22:00"), Out($"{Tuesday}T06:00") with { AssignedDate = Day(Wednesday) }).ShouldHaveSingleItem();
        (moved.WorkdayDate, moved.Ordinal, moved.Pairing.Gross).ShouldBe((Day(Monday), 1, Duration.FromHours(8)));

        // An entry of the Tuesday given the Monday opens a workday whose exit is on the Wednesday: back to RN-004, with the shift it gives.
        var tuesday = Shift(($"{Tuesday}T20:00", $"{Wednesday}T04:00"));
        var calendar = Around(Tuesday, Wednesday, (Tuesday, tuesday));
        var opened = Group(calendar, In($"{Tuesday}T20:00") with { AssignedDate = Day(Monday) }, Out($"{Wednesday}T02:00")).ShouldHaveSingleItem();
        var alone = Group(calendar, In($"{Tuesday}T20:00"), Out($"{Wednesday}T02:00")).ShouldHaveSingleItem();

        (opened.WorkdayDate, opened.Ordinal, opened.Scheduled).ShouldBe((Day(Tuesday), 1, tuesday));
        (opened.WorkdayDate, opened.Scheduled, opened.Pairing.Gross).ShouldBe((alone.WorkdayDate, alone.Scheduled, alone.Pairing.Gross));
    }

    [Fact]
    public void RN_160_a_workday_moved_by_its_reassigned_exit_frees_its_shift_for_the_next_workday_of_that_date_as_if_its_entry_were_reassigned()
    {
        // A takes the Monday shift by its entry 90 minutes early and moves to the Sunday by its exit; C, which RN-004 also gives the Monday shift, opens
        // after it. With a gap below segment_merge_gap_hours (the catalogue) or above it, C opens a workday of its own that holds the shift.
        var shift = Shift(($"{Monday}T06:00", $"{Monday}T14:00"));
        var calendar = Around(Sunday, Monday, (Monday, shift));
        var reviewer = Rules with { AssociationWindow = Duration.FromMinutes(120), MergeGap = Duration.FromHours(1) };
        foreach (var rules in new[] { Rules, reviewer })
        {
            var exit = GroupWith(
                rules,
                calendar,
                In($"{Monday}T04:30"),
                Out($"{Monday}T05:00") with { AssignedDate = Day(Sunday) },
                In($"{Monday}T06:30"),
                Out($"{Monday}T14:00"));
            var entry = GroupWith(
                rules,
                calendar,
                In($"{Monday}T04:30") with { AssignedDate = Day(Sunday) },
                Out($"{Monday}T05:00"),
                In($"{Monday}T06:30"),
                Out($"{Monday}T14:00"));

            ScheduledHours? none = null;
            exit.Select(static group => (group.WorkdayDate, group.Ordinal, group.Scheduled, group.Pairing.Gross))
                .ShouldBe([(Day(Sunday), 1, none, Duration.FromMinutes(30)), (Day(Monday), 1, shift, Duration.FromMinutes(450))]);
            exit.Select(static group => (group.WorkdayDate, group.Ordinal, group.Scheduled, group.Pairing.Gross))
                .ShouldBe(entry.Select(static group => (group.WorkdayDate, group.Ordinal, group.Scheduled, group.Pairing.Gross)));
        }
    }

    [Fact]
    public void RN_160_a_workday_sent_back_to_RN_004_takes_the_shift_of_its_date_before_a_later_workday_of_that_date()
    {
        // The entry of the Tuesday given the Monday opens A; its exit of the Wednesday leaves the reach of the Monday, so A goes back to the Tuesday. E
        // opened later with the Tuesday shift, free while A was on the Monday: the shifts dealt again give it to A, the first workday of the Tuesday.
        var tuesday = Shift(($"{Tuesday}T20:00", $"{Wednesday}T04:00"));
        var calendar = Around(Tuesday, Wednesday, (Tuesday, tuesday));

        var groups = Group(
            calendar,
            In($"{Tuesday}T20:00") with { AssignedDate = Day(Monday) },
            Out($"{Wednesday}T02:00"),
            In($"{Wednesday}T03:00"),
            Out($"{Wednesday}T05:00"));

        ScheduledHours? none = null;
        groups.Select(static group => (group.WorkdayDate, group.Ordinal, group.Scheduled, group.Pairing.Gross))
            .ShouldBe([(Day(Tuesday), 1, tuesday, Duration.FromHours(6)), (Day(Tuesday), 2, none, Duration.FromHours(2))]);
    }

    [Fact]
    public void RN_024_a_workday_with_the_date_of_a_correction_is_calculated_on_one_day_whichever_day_is_recalculated()
    {
        // Each recalculation of a date d reads the punches of d−2..d+2 with the days of d−3..d+3 and keeps the workdays of d, as the reader does: together
        // they keep each workday once, on the date that the grouping of all the punches gives it.
        var cases = new (string Name, WorkdayPunch[] Punches, (LocalDate Date, Duration Gross) Expected)[]
        {
            ("an entry given a date two days away", [In($"{Monday}T09:00") with { AssignedDate = Day(Wednesday) }, Out($"{Monday}T18:00")], (Day(Monday), Duration.FromHours(9))),
            ("an exit that would leave the entry two days away", [In($"{Monday}T22:00"), Out($"{Tuesday}T06:00") with { AssignedDate = Day(Wednesday) }], (Day(Monday), Duration.FromHours(8))),
            ("an entry whose exit would be two days away", [In($"{Tuesday}T20:00") with { AssignedDate = Day(Monday) }, Out($"{Wednesday}T02:00")], (Day(Tuesday), Duration.FromHours(6))),
            ("an entry given the day before", [In($"{Tuesday}T00:30") with { AssignedDate = Day(Monday) }, Out($"{Tuesday}T06:00")], (Day(Monday), Duration.FromMinutes(330))),
        };

        foreach (var (name, punches, expected) in cases)
        {
            var all = Group(Around("2027-01-16", "2027-01-22"), punches).Select(static group => (group.WorkdayDate, group.Pairing.Gross)).ToList();
            var recalculated = new List<(LocalDate, Duration)>();
            for (var date = Day("2027-01-16"); date <= Day("2027-01-22"); date = date.PlusDays(1))
            {
                var d = date;
                var read = punches.Where(punch => punch.At.InZone(MexicoCity).Date is var local && local >= d.PlusDays(-2) && local <= d.PlusDays(2)).ToArray();
                var calendar = Around(LocalDatePattern.Iso.Format(d.PlusDays(-2)), LocalDatePattern.Iso.Format(d.PlusDays(2)));
                recalculated.AddRange(Group(calendar, read).Where(group => group.WorkdayDate == d).Select(static group => (group.WorkdayDate, group.Pairing.Gross)));
            }

            all.ShouldBe([expected], name);
            recalculated.ShouldBe([expected], name);
        }
    }

    private static IReadOnlyList<WorkdayGroup> Group(WorkdayCalendar calendar, params WorkdayPunch[] punches) =>
        WorkdayGrouping.Group(punches, calendar, Rules);

    private static IReadOnlyList<WorkdayGroup> GroupWith(WorkdayGroupingRules rules, WorkdayCalendar calendar, params WorkdayPunch[] punches) =>
        WorkdayGrouping.Group(punches, calendar, rules);
}
