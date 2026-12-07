using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-160: the sequence a correction would leave, simulated as the punch path judges it (RN-022, RN-005), before anything is saved.</summary>
public sealed class CorrectionSequenceTests
{
    private static readonly LocalDate Day = new(2027, 1, 14);

    // 2027-01-14 in Mexico City (UTC-6): 09:00 local is 15:00 UTC.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 14, 15, 0);

    private static readonly Instant Now = Instant.FromUtc(2027, 1, 16, 15, 0);

    private static readonly Duration Max = Duration.FromHours(16);

    private static readonly Guid Entry = Guid.Parse("0193c1d0-0000-7000-8000-000000000001");

    private static readonly Guid Second = Guid.Parse("0193c1d0-0000-7000-8000-000000000002");

    private static readonly Guid Exit = Guid.Parse("0193c1d0-0000-7000-8000-000000000003");

    private static readonly Guid Third = Guid.Parse("0193c1d0-0000-7000-8000-000000000004");

    [Fact]
    [Trait("TST", "TST-068")]
    public void RN_160_an_exit_at_08_30_added_to_a_workday_with_its_entry_at_09_00_is_rejected_for_its_sequence()
    {
        var simulation = Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Add(PunchType.ClockOut, Nine - Duration.FromMinutes(30)));

        simulation.IsValid.ShouldBeFalse();
        var offending = simulation.Offending.ShouldHaveSingleItem();
        offending.Punch.PunchId.ShouldBe(CorrectionSequence.AddedPunchId);
        offending.Verdict.ShouldBe(SequenceVerdict.MissingClockIn, "an exit before any entry");
        offending.Touched.ShouldBeTrue();
        simulation.Sequence.Select(static verdict => verdict.Punch.Type).ShouldBe([PunchType.ClockOut, PunchType.ClockIn], "RN-021: by the time in force");
    }

    [Fact]
    public void The_exit_added_after_the_entry_closes_the_workday_and_an_open_one_is_not_out_of_sequence()
    {
        Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Add(PunchType.ClockOut, Nine + Duration.FromHours(9))).IsValid.ShouldBeTrue();
        Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Add(PunchType.BreakStart, Nine + Duration.FromHours(4)))
            .IsValid.ShouldBeTrue("RN-160: a workday left open is the example, not a mistake");
        Simulate([], Add(PunchType.ClockIn, Nine)).IsValid.ShouldBeTrue("the entry of a day without punches");
    }

    [Fact]
    public void A_workday_stays_open_up_to_its_maximum_after_the_entry_without_the_grace_after_the_scheduled_end()
    {
        Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Add(PunchType.ClockOut, Nine + Duration.FromHours(14)))
            .IsValid.ShouldBeTrue("23:00 fixes a forgotten exit even after 18:00 + 4 h");
        var late = Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Add(PunchType.ClockOut, Nine + Max));
        late.IsValid.ShouldBeFalse("from ClockIn + open_workday_max_hours the exit arrives out of any workday (RN-005)");
        late.Offending.ShouldHaveSingleItem().Verdict.ShouldBe(SequenceVerdict.MissingClockIn);
        Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Add(PunchType.ClockOut, Nine + Max), Duration.FromHours(17))
            .IsValid.ShouldBeTrue("the value of the worker, not a constant");
    }

    [Fact]
    public void A_new_time_or_type_is_judged_in_its_new_place()
    {
        var day = new[] { Punch(Entry, PunchType.ClockIn, Nine), Punch(Exit, PunchType.ClockOut, Nine + Duration.FromHours(9)) };

        Simulate(day, Change(Exit, at: Nine + Duration.FromHours(10))).IsValid.ShouldBeTrue("RF-COR-001: 18:00 → 19:00");
        var before = Simulate(day, Change(Exit, at: Nine - Duration.FromHours(1)));
        before.IsValid.ShouldBeFalse("an exit moved before its entry");
        var moved = before.Offending.ShouldHaveSingleItem().Punch;
        (moved.PunchId, moved.At, moved.ReceivedAt).ShouldBe((Exit, Nine - Duration.FromHours(1), day[1].ReceivedAt), "the proposed time, received when it was");
        var retyped = Simulate(day, Change(Exit, type: PunchType.ClockIn));
        retyped.IsValid.ShouldBeFalse("a second entry in a row");
        retyped.Offending.ShouldHaveSingleItem().Verdict.ShouldBe(SequenceVerdict.OutOfSequence);
        Simulate(day, Change(Exit, type: PunchType.BreakStart)).IsValid.ShouldBeTrue("a break left open");
    }

    [Fact]
    public void An_invalidation_proposes_no_value_so_it_is_admitted_with_the_sequence_it_leaves_and_the_entry_is_added_after_it()
    {
        // RN-170: the entry at 09:00 is under review and the exit at 18:00 is legitimate.
        var day = new[] { Punch(Entry, PunchType.ClockIn, Nine), Punch(Exit, PunchType.ClockOut, Nine + Duration.FromHours(9)) };

        var invalidation = Simulate(day, Invalidate(Entry));
        invalidation.IsValid.ShouldBeTrue("nothing is moved: the exit is left without its entry until one is added (RN-180)");
        invalidation.Sequence.Select(static verdict => (verdict.Punch.PunchId, verdict.Verdict)).ShouldBe([(Exit, SequenceVerdict.MissingClockIn)], "what it leaves");
        Simulate(day, Invalidate(Exit)).IsValid.ShouldBeTrue("the entry stays open");

        // An entry added beside the one under review is a second entry; once the invalidation applies, the same entry completes the workday.
        var fivePast = Add(PunchType.ClockIn, Nine + Duration.FromMinutes(5));
        var beside = Simulate(day, fivePast);
        beside.IsValid.ShouldBeFalse();
        beside.Offending.ShouldHaveSingleItem().Verdict.ShouldBe(SequenceVerdict.OutOfSequence);
        var after = Simulate([day[1]], fivePast);
        after.IsValid.ShouldBeTrue();
        after.Sequence.ShouldAllBe(static verdict => verdict.Verdict == SequenceVerdict.InSequence);
    }

    [Fact]
    public void An_invalidation_of_the_start_of_a_whole_break_is_admitted_and_shows_its_end_left_out_of_sequence()
    {
        var day = new[]
        {
            Punch(Entry, PunchType.ClockIn, Nine),
            Punch(Second, PunchType.BreakStart, Nine + Duration.FromHours(4)),
            Punch(Third, PunchType.BreakEnd, Nine + Duration.FromHours(5)),
            Punch(Exit, PunchType.ClockOut, Nine + Duration.FromHours(9)),
        };

        var simulation = Simulate(day, Invalidate(Second));

        simulation.IsValid.ShouldBeTrue();
        simulation.Sequence.Single(static verdict => verdict.Punch.PunchId == Third).Verdict.ShouldBe(SequenceVerdict.OutOfSequence);
    }

    [Fact]
    public void A_new_time_that_takes_the_entry_past_the_exit_is_rejected_for_the_exit_it_leaves_without_its_entry()
    {
        var day = new[] { Punch(Entry, PunchType.ClockIn, Nine), Punch(Exit, PunchType.ClockOut, Nine + Duration.FromHours(9)) };

        var simulation = Simulate(day, Change(Entry, at: Nine + Duration.FromHours(10)));

        simulation.IsValid.ShouldBeFalse("like the example of RN-160: an exit before its entry");
        var orphan = simulation.Offending.ShouldHaveSingleItem();
        (orphan.Punch.PunchId, orphan.Verdict, orphan.Touched).ShouldBe((Exit, SequenceVerdict.MissingClockIn, false));
    }

    [Fact]
    public void A_punch_already_out_of_sequence_elsewhere_does_not_stop_a_correction_that_fixes_the_workday_one_step_at_a_time()
    {
        // 09:00 entry, 13:00 a second entry that was the end of a break, 18:00 exit.
        var day = new[]
        {
            Punch(Entry, PunchType.ClockIn, Nine),
            Punch(Second, PunchType.ClockIn, Nine + Duration.FromHours(4)),
            Punch(Exit, PunchType.ClockOut, Nine + Duration.FromHours(9)),
        };

        var breakStart = Simulate(day, Add(PunchType.BreakStart, Nine + Duration.FromHours(3)));
        breakStart.IsValid.ShouldBeTrue("the 13:00 entry was out of sequence before, and the break added is in sequence");
        breakStart.Sequence.Single(verdict => verdict.Punch.PunchId == Second).Verdict.ShouldBe(SequenceVerdict.OutOfSequence);

        var withBreak = day.Append(Punch(Guid.Parse("0193c1d0-0000-7000-8000-000000000004"), PunchType.BreakStart, Nine + Duration.FromHours(3))).ToList();
        Simulate(withBreak, Change(Second, type: PunchType.BreakEnd)).IsValid.ShouldBeTrue("once the break is in force, 13:00 becomes its end");
        Simulate(day, Change(Second, type: PunchType.BreakEnd)).IsValid.ShouldBeFalse("the corrected punch itself must be in sequence");
    }

    [Fact]
    public void A_reassignment_does_not_move_a_punch_in_time_so_it_never_changes_the_sequence()
    {
        var orphan = new[] { Punch(Exit, PunchType.ClockOut, Nine) };
        var change = new ProposedChange(CorrectionKind.ReassignWorkdayDate, Day, Exit, null, null, Day.PlusDays(-1));

        var simulation = Simulate(orphan, change);

        simulation.IsValid.ShouldBeTrue();
        simulation.Sequence.ShouldHaveSingleItem().Touched.ShouldBeFalse();
    }

    [Fact]
    public void The_added_punch_comes_after_a_recorded_one_of_the_same_time_and_type_since_the_server_receives_it_now()
    {
        var simulation = Simulate([Punch(Exit, PunchType.ClockIn, Nine)], Add(PunchType.ClockIn, Nine));

        simulation.Sequence.Select(static verdict => verdict.Punch.PunchId).ShouldBe([Exit, CorrectionSequence.AddedPunchId]);
        simulation.Offending.ShouldHaveSingleItem().Punch.PunchId.ShouldBe(CorrectionSequence.AddedPunchId, "the recorded entry stays in sequence");
    }

    [Fact]
    public void The_replay_follows_the_order_of_RN_021_not_the_order_it_is_given()
    {
        var verdicts = CorrectionSequence.Replay(
            [Punch(Exit, PunchType.ClockOut, Nine + Duration.FromHours(9)), Punch(Entry, PunchType.ClockIn, Nine)],
            Max);

        verdicts.Select(static verdict => (verdict.Punch.PunchId, verdict.Verdict))
            .ShouldBe([(Entry, SequenceVerdict.InSequence), (Exit, SequenceVerdict.InSequence)]);
    }

    [Fact]
    public void A_punch_to_correct_outside_the_punches_in_force_and_a_maximum_that_is_not_positive_are_mistakes_of_the_caller()
    {
        Should.Throw<ArgumentException>(() => Simulate([Punch(Entry, PunchType.ClockIn, Nine)], Invalidate(Exit)));
        Should.Throw<ArgumentException>(() => CorrectionSequence.Replay([], Duration.Zero));
        Should.Throw<ArgumentException>(() => Simulate([], new ProposedChange(CorrectionKind.AddPunch, Day, null, null, Nine, null)));
    }

    private static SimulatedPunch Punch(Guid id, PunchType type, Instant at) => new(id, type, at, at + Duration.FromSeconds(1));

    private static ProposedChange Add(PunchType type, Instant at) => new(CorrectionKind.AddPunch, Day, null, type, at, null);

    private static ProposedChange Change(Guid target, Instant? at = null, PunchType? type = null) =>
        at is null ? new(CorrectionKind.ChangeType, Day, target, type, null, null) : new(CorrectionKind.ChangeTime, Day, target, null, at, null);

    private static ProposedChange Invalidate(Guid target) => new(CorrectionKind.InvalidatePunch, Day, target, null, null, null);

    private static SequenceSimulation Simulate(IReadOnlyCollection<SimulatedPunch> punches, ProposedChange change, Duration? max = null) =>
        CorrectionSequence.Simulate(punches, change, Now, max ?? Max);
}
