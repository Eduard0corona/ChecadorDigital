using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>The set in force (RN-020), the order (RN-021) and the pairing into segments and breaks (RN-022), with the examples of 03.</summary>
public sealed class PunchPairingTests
{
    [Fact]
    public void RN_021_orders_by_time_then_by_the_rank_of_the_type_then_by_receipt_then_by_id()
    {
        var receivedEarly = At("2027-01-11T12:00");
        var receivedLate = At("2027-01-11T13:00");
        var first = NewId();
        var second = NewId();
        WorkdayPunch[] expected =
        [
            Punch(PunchTypeCode.ClockOut, "2027-01-11T08:59"),
            Punch(PunchTypeCode.ClockIn, "2027-01-11T09:00"),
            Punch(PunchTypeCode.BreakEnd, "2027-01-11T09:00"),
            Punch(PunchTypeCode.BreakStart, "2027-01-11T09:00", receivedAt: receivedEarly),
            Punch(PunchTypeCode.BreakStart, "2027-01-11T09:00", receivedAt: receivedLate, id: first),
            Punch(PunchTypeCode.BreakStart, "2027-01-11T09:00", receivedAt: receivedLate, id: second),
            Punch(PunchTypeCode.ClockOut, "2027-01-11T09:00"),
        ];

        var ordered = expected.Reverse().Order(PunchOrder.Instance).ToArray();

        ordered.ShouldBe(expected);
        Pair(expected.Reverse()).Punches.ShouldBe(expected);
    }

    [Fact]
    public void RN_021_the_rank_of_an_unknown_type_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => PunchOrder.Rank((PunchTypeCode)9));
        Should.Throw<ArgumentException>(() => Pair([Punch((PunchTypeCode)9, "2027-01-11T09:00")]));
    }

    [Fact]
    public void RN_022_an_entry_a_break_and_an_exit_make_one_segment_with_its_break()
    {
        var clockIn = In("2027-01-11T08:57");
        var breakStart = BreakStart("2027-01-11T14:00");
        var breakEnd = BreakEnd("2027-01-11T15:10");
        var clockOut = Out("2027-01-11T18:05");

        var pairing = Pair([clockOut, breakEnd, clockIn, breakStart]);

        var segment = pairing.Segments.ShouldHaveSingleItem();
        segment.Start.ShouldBe(clockIn);
        segment.End.ShouldBe(clockOut);
        segment.IsClosed.ShouldBeTrue();
        var taken = segment.Breaks.ShouldHaveSingleItem();
        taken.ShouldBe(new TakenBreak(breakStart, breakEnd, ClosedByClockOut: false));
        taken.Duration.ShouldBe(Duration.FromMinutes(70));
        segment.Punches.ShouldBe([clockIn, breakStart, breakEnd, clockOut]);
        pairing.Anomalies.ShouldBeEmpty();

        // RN-027: 08:57 to 18:05 is 548 gross minutes, whatever the breaks.
        pairing.Gross.ShouldBe(Duration.FromMinutes(548));
    }

    [Fact]
    public void RN_005_example_a_split_schedule_punched_four_times_makes_two_segments_of_nine_hours_and_eight_minutes()
    {
        var pairing = Pair(
            [In("2027-01-11T08:58"), Out("2027-01-11T14:02"), In("2027-01-11T15:57"), Out("2027-01-11T20:01")]);

        pairing.Segments.Count.ShouldBe(2);
        pairing.Segments.ShouldAllBe(static segment => segment.IsClosed && segment.Breaks.Count == 0);
        pairing.Gross.ShouldBe(Duration.FromHours(9) + Duration.FromMinutes(8));
        pairing.Anomalies.ShouldBeEmpty();
    }

    [Fact]
    public void RN_022_an_exit_during_a_break_closes_the_break_with_its_mark_and_the_segment()
    {
        var breakStart = BreakStart("2027-01-11T14:00");
        var clockOut = Out("2027-01-11T15:00");

        var pairing = Pair([In("2027-01-11T09:00"), breakStart, clockOut]);

        var segment = pairing.Segments.ShouldHaveSingleItem();
        segment.End.ShouldBe(clockOut);
        segment.Breaks.ShouldHaveSingleItem().ShouldBe(new TakenBreak(breakStart, clockOut, ClosedByClockOut: true));
        segment.Punches.Count().ShouldBe(3);
        pairing.Gross.ShouldBe(Duration.FromHours(6));
        pairing.Anomalies.ShouldBeEmpty();
    }

    [Fact]
    public void RN_022_an_exit_with_no_entry_is_a_missing_entry_and_is_not_paired()
    {
        var clockOut = Out("2027-01-11T18:00");

        var pairing = Pair([clockOut]);

        pairing.Segments.ShouldBeEmpty();
        pairing.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockIn, clockOut.PunchId)]);
        pairing.Gross.ShouldBe(Duration.Zero);
    }

    [Fact]
    public void RN_022_an_entry_never_closed_leaves_an_open_segment_that_adds_nothing_and_a_missing_exit()
    {
        // RN-025: "reportes muestran «incompleta» con 0 min imputados al tramo abierto" (P-2).
        var clockIn = In("2027-01-11T09:00");

        var pairing = Pair([clockIn]);

        var segment = pairing.Segments.ShouldHaveSingleItem();
        segment.Start.ShouldBe(clockIn);
        segment.End.ShouldBeNull();
        segment.IsClosed.ShouldBeFalse();
        segment.Gross.ShouldBe(Duration.Zero);
        pairing.Gross.ShouldBe(Duration.Zero);
        pairing.Anomalies.ShouldBe([new MissingPunch(PunchTypeCode.ClockOut, clockIn.PunchId)]);
    }

    [Fact]
    public void RN_022_a_break_never_closed_is_a_missing_end_of_break_and_a_missing_exit()
    {
        var clockIn = In("2027-01-11T09:00");
        var breakStart = BreakStart("2027-01-11T14:00");

        var pairing = Pair([clockIn, breakStart]);

        var segment = pairing.Segments.ShouldHaveSingleItem();
        segment.End.ShouldBeNull();
        var taken = segment.Breaks.ShouldHaveSingleItem();
        taken.ShouldBe(new TakenBreak(breakStart, End: null, ClosedByClockOut: false));
        taken.IsClosed.ShouldBeFalse();
        taken.Duration.ShouldBe(Duration.Zero);
        pairing.Gross.ShouldBe(Duration.Zero);
        pairing.Anomalies.ShouldBe(
            [new MissingPunch(PunchTypeCode.BreakEnd, breakStart.PunchId), new MissingPunch(PunchTypeCode.ClockOut, clockIn.PunchId)]);
    }

    public static TheoryData<string, PunchTypeCode[], int> OutOfSequenceCases() => new()
    {
        // Off: a break cannot start or end with no segment open.
        { "a break that starts with no entry", [PunchTypeCode.BreakStart, PunchTypeCode.ClockIn, PunchTypeCode.ClockOut], 0 },
        { "a break that ends with no entry", [PunchTypeCode.BreakEnd, PunchTypeCode.ClockIn, PunchTypeCode.ClockOut], 0 },
        { "a break that starts after the exit", [PunchTypeCode.ClockIn, PunchTypeCode.ClockOut, PunchTypeCode.BreakStart], 2 },

        // Working: a second entry, or a break that ends before it starts.
        { "a second entry while working", [PunchTypeCode.ClockIn, PunchTypeCode.ClockIn, PunchTypeCode.ClockOut], 1 },
        { "a break that ends while working", [PunchTypeCode.ClockIn, PunchTypeCode.BreakEnd, PunchTypeCode.ClockOut], 1 },

        // OnBreak: an entry or a second start of break.
        { "an entry during a break", [PunchTypeCode.ClockIn, PunchTypeCode.BreakStart, PunchTypeCode.ClockIn, PunchTypeCode.BreakEnd, PunchTypeCode.ClockOut], 2 },
        { "a second start of break", [PunchTypeCode.ClockIn, PunchTypeCode.BreakStart, PunchTypeCode.BreakStart, PunchTypeCode.BreakEnd, PunchTypeCode.ClockOut], 2 },
    };

    [Theory]
    [MemberData(nameof(OutOfSequenceCases))]
    public void RN_022_any_other_punch_is_out_of_sequence_and_is_not_paired(string reason, PunchTypeCode[] types, int strayIndex)
    {
        // One punch per minute from 09:00, in the order given.
        var punches = types.Select((type, minute) => Punch(type, $"2027-01-11T09:{minute:00}")).ToArray();
        var stray = punches[strayIndex];

        var pairing = Pair(punches);

        pairing.Anomalies.ShouldBe([new OutOfSequence(stray.PunchId)], reason);
        var segment = pairing.Segments.ShouldHaveSingleItem(reason);
        segment.IsClosed.ShouldBeTrue(reason);
        segment.Punches.ShouldNotContain(stray, reason);
        segment.Punches.Count().ShouldBe(punches.Length - 1, reason);
    }

    [Fact]
    public void RN_022_edge_two_entries_in_a_row_the_first_opens_and_if_a_correction_invalidates_it_the_second_does()
    {
        var first = In("2027-01-11T08:50");
        var second = In("2027-01-11T09:05");
        var clockOut = Out("2027-01-11T18:00");

        var pairing = Pair([first, second, clockOut]);
        pairing.Segments.ShouldHaveSingleItem().Start.ShouldBe(first);
        pairing.Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);

        // RN-020: a punch whose status in force is Invalidated leaves the set; the recalculation uses the second.
        var recalculated = Pair([first with { Status = PunchStatusCode.Invalidated }, second, clockOut]);
        recalculated.Punches.ShouldBe([second, clockOut]);
        recalculated.Segments.ShouldHaveSingleItem().Start.ShouldBe(second);
        recalculated.Anomalies.ShouldBeEmpty();
    }

    [Fact]
    public void RN_024_example_an_offline_entry_that_arrives_after_an_online_one_opens_the_segment_and_the_online_one_is_out_of_sequence()
    {
        // The online ClockIn of 09:10 arrived first; the offline one of 08:55 arrived at 12:00 (RF-MAR-004 CA2, CP-31 b).
        var online = Punch(PunchTypeCode.ClockIn, "2027-01-11T09:10");
        var offline = Punch(PunchTypeCode.ClockIn, "2027-01-11T08:55", receivedAt: At("2027-01-11T12:00"));

        var pairing = Pair([online, offline, Out("2027-01-11T18:00")]);

        pairing.Segments.ShouldHaveSingleItem().Start.ShouldBe(offline);
        pairing.Anomalies.ShouldBe([new OutOfSequence(online.PunchId)]);
    }

    [Fact]
    public void RN_023_two_entries_less_than_a_minute_apart_are_both_kept_and_the_second_is_out_of_sequence()
    {
        var first = In("2027-01-11T09:00");
        var second = first with { PunchId = NewId(), At = first.At + Duration.FromSeconds(30), ServerReceivedAt = first.At + Duration.FromSeconds(31) };

        var clockOut = Out("2027-01-11T18:00");

        var pairing = Pair([clockOut, second, first]);

        pairing.Punches.ShouldBe([first, second, clockOut]);
        pairing.Segments.ShouldHaveSingleItem().Start.ShouldBe(first);
        pairing.Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);
    }

    [Theory]
    [InlineData(60, 35, true)]
    [InlineData(60, 60, true)]
    [InlineData(60, 61, false)]
    [InlineData(0, 0, true)]
    [InlineData(0, 1, false)]
    public void RN_023_a_second_exit_within_the_window_after_the_first_is_out_of_sequence_and_not_an_exit_without_its_entry(
        int windowSeconds, int secondsApart, bool doubleTap)
    {
        var clockIn = In("2027-01-11T09:00");
        var first = Out("2027-01-11T18:00");
        var second = first with { PunchId = NewId(), At = first.At + Duration.FromSeconds(secondsApart) };

        var pairing = PunchPairing.Pair([second, first, clockIn], Duration.FromSeconds(windowSeconds));

        var segment = pairing.Segments.ShouldHaveSingleItem();
        segment.End.ShouldBe(first);
        pairing.Gross.ShouldBe(Duration.FromHours(9));
        pairing.Anomalies.ShouldBe([doubleTap ? new OutOfSequence(second.PunchId) : new MissingPunch(PunchTypeCode.ClockIn, second.PunchId)]);
    }

    [Fact]
    public void RN_023_the_window_counts_from_the_previous_exit_even_with_another_punch_between_them_or_without_an_entry()
    {
        var first = Out("2027-01-11T18:00");
        var stray = Punch(PunchTypeCode.BreakEnd, "2027-01-11T18:00") with { At = first.At + Duration.FromSeconds(20) };
        var second = first with { PunchId = NewId(), At = first.At + Duration.FromSeconds(40) };

        var pairing = Pair([first, stray, second]);

        pairing.Segments.ShouldBeEmpty();
        pairing.Anomalies.ShouldBe(
            [new MissingPunch(PunchTypeCode.ClockIn, first.PunchId), new OutOfSequence(stray.PunchId), new OutOfSequence(second.PunchId)]);
    }

    [Fact]
    public void RN_023_the_window_of_the_policy_is_not_negative() =>
        Should.Throw<ArgumentException>(() => PunchPairing.Pair([In("2027-01-11T09:00")], Duration.FromSeconds(-1)));

    [Fact]
    public void RN_020_and_RN_030_a_punch_under_review_counts_and_its_segment_is_provisional_and_a_disputed_value_marks_it_disputed()
    {
        var clockIn = In("2027-01-11T09:00", PunchStatusCode.UnderReview);
        var clockOut = Punch(PunchTypeCode.ClockOut, "2027-01-11T18:00", corrected: true, disputed: true);

        var pairing = Pair([clockIn, clockOut]);

        var segment = pairing.Segments.ShouldHaveSingleItem();
        clockIn.Provisional.ShouldBeTrue();
        segment.Provisional.ShouldBeTrue();
        segment.Disputed.ShouldBeTrue();
        pairing.Gross.ShouldBe(Duration.FromHours(9));

        var plain = Pair([In("2027-01-11T09:00"), Out("2027-01-11T18:00")]).Segments.ShouldHaveSingleItem();
        plain.Provisional.ShouldBeFalse();
        plain.Disputed.ShouldBeFalse();
    }

    [Fact]
    public void RN_027_provisional_and_disputed_also_come_from_the_punches_of_a_break()
    {
        var provisional = Pair(
            [In("2027-01-11T09:00"), BreakStart("2027-01-11T14:00", PunchStatusCode.UnderReview), BreakEnd("2027-01-11T15:00"), Out("2027-01-11T18:00")]);
        provisional.Segments.ShouldHaveSingleItem().Provisional.ShouldBeTrue();

        var disputed = Pair(
            [In("2027-01-11T09:00"), BreakStart("2027-01-11T14:00"), Punch(PunchTypeCode.BreakEnd, "2027-01-11T15:00", disputed: true), Out("2027-01-11T18:00")]);
        disputed.Segments.ShouldHaveSingleItem().Disputed.ShouldBeTrue();
    }

    [Fact]
    public void Another_punch_with_a_type_of_break_or_an_unknown_type_is_refused()
    {
        // CK_Punch_BreakType, the same rule the table keeps.
        var typedEntry = In("2027-01-11T09:00") with { BreakType = BreakKind.Meal };
        var unknown = BreakStart("2027-01-11T14:00") with { BreakType = (BreakKind)9 };

        Should.Throw<ArgumentException>(() => Pair([typedEntry]));
        Should.Throw<ArgumentException>(() => Pair([In("2027-01-11T09:00"), unknown]));
    }

    [Fact]
    public void D18_a_start_of_break_without_its_type_is_a_real_punch_and_opens_its_break()
    {
        // The table (CK_Punch_BreakType) and POST /punches accept a BreakStart without its type: it is paired like any other.
        var untyped = BreakStart("2027-01-11T14:00") with { BreakType = null };

        var pairing = Pair([In("2027-01-11T09:00"), untyped, BreakEnd("2027-01-11T14:30"), Out("2027-01-11T18:00")]);

        pairing.Anomalies.ShouldBeEmpty();
        var taken = pairing.Segments.ShouldHaveSingleItem().Breaks.ShouldHaveSingleItem();
        taken.Start.ShouldBe(untyped);
        taken.Duration.ShouldBe(Duration.FromMinutes(30));
    }

    [Fact]
    public void A_punch_that_appears_twice_in_the_set_is_refused()
    {
        var clockIn = In("2027-01-11T09:00");

        Should.Throw<ArgumentException>(() => Pair([clockIn, clockIn with { At = clockIn.At + Duration.FromMinutes(1) }]));
    }

    [Fact]
    public void An_entry_and_an_exit_at_the_same_instant_make_a_segment_of_zero()
    {
        // RN-021: at the same instant the ClockIn goes first, so the ClockOut closes it.
        var pairing = Pair([Out("2027-01-11T09:00"), In("2027-01-11T09:00")]);

        pairing.Segments.ShouldHaveSingleItem().Gross.ShouldBe(Duration.Zero);
        pairing.Anomalies.ShouldBeEmpty();
    }
}
