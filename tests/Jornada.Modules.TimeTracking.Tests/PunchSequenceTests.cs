using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-022 and RF-MAR-004: the sequence of a workday.</summary>
public sealed class PunchSequenceTests
{
    [Theory]
    [InlineData("Off", "ClockIn", "Working")]
    [InlineData("Working", "BreakStart", "OnBreak")]
    [InlineData("OnBreak", "BreakEnd", "Working")]
    [InlineData("Working", "ClockOut", "Off")]
    [InlineData("OnBreak", "ClockOut", "Off")]
    public void Each_step_of_the_sequence_is_in_sequence(string state, string type, string next)
    {
        PunchSequence.Step(Enum.Parse<WorkState>(state), Enum.Parse<PunchType>(type))
            .ShouldBe(new SequenceStep(Enum.Parse<WorkState>(next), SequenceVerdict.InSequence));
    }

    [Theory]
    [InlineData("Working", "ClockIn")]
    [InlineData("OnBreak", "ClockIn")]
    [InlineData("Off", "BreakStart")]
    [InlineData("OnBreak", "BreakStart")]
    [InlineData("Off", "BreakEnd")]
    [InlineData("Working", "BreakEnd")]
    public void Any_other_punch_is_out_of_sequence_and_leaves_the_state_as_it_was(string state, string type)
    {
        var before = Enum.Parse<WorkState>(state);

        PunchSequence.Step(before, Enum.Parse<PunchType>(type)).ShouldBe(new SequenceStep(before, SequenceVerdict.OutOfSequence));
    }

    [Fact]
    public void An_exit_without_an_entry_is_a_missing_entry_not_out_of_sequence()
    {
        PunchSequence.Step(WorkState.Off, PunchType.ClockOut).ShouldBe(new SequenceStep(WorkState.Off, SequenceVerdict.MissingClockIn));
    }

    [Fact]
    public void A_near_duplicate_is_out_of_sequence_whatever_its_type()
    {
        PunchSequence.Step(WorkState.Off, PunchType.ClockOut, nearDuplicate: true).ShouldBe(new SequenceStep(WorkState.Off, SequenceVerdict.OutOfSequence));
        PunchSequence.Step(WorkState.Working, PunchType.ClockIn, nearDuplicate: true).ShouldBe(new SequenceStep(WorkState.Working, SequenceVerdict.OutOfSequence));
        PunchSequence.Step(WorkState.OnBreak, PunchType.BreakStart, nearDuplicate: true).ShouldBe(new SequenceStep(WorkState.OnBreak, SequenceVerdict.OutOfSequence));
    }

    [Fact]
    public void Two_entries_in_a_row_keep_the_worker_working()
    {
        var first = PunchSequence.Step(WorkState.Off, PunchType.ClockIn);
        var second = PunchSequence.Step(first.Next, PunchType.ClockIn);

        second.ShouldBe(new SequenceStep(WorkState.Working, SequenceVerdict.OutOfSequence));
    }

    [Fact]
    public void Replay_follows_the_punches_in_their_order()
    {
        PunchSequence.Replay([]).ShouldBe(WorkState.Off);
        PunchSequence.Replay([PunchType.ClockIn, PunchType.BreakStart]).ShouldBe(WorkState.OnBreak);
        PunchSequence.Replay([PunchType.ClockIn, PunchType.BreakStart, PunchType.BreakEnd]).ShouldBe(WorkState.Working);
        PunchSequence.Replay([PunchType.ClockIn, PunchType.BreakStart, PunchType.ClockOut]).ShouldBe(WorkState.Off);
        PunchSequence.Replay([PunchType.ClockIn, PunchType.ClockIn, PunchType.ClockOut]).ShouldBe(WorkState.Off);
    }

    [Fact]
    public void Expected_offers_the_buttons_that_follow_the_sequence()
    {
        PunchSequence.Expected(WorkState.Off).ShouldBe([PunchType.ClockIn]);
        PunchSequence.Expected(WorkState.Working).ShouldBe([PunchType.BreakStart, PunchType.ClockOut]);
        PunchSequence.Expected(WorkState.OnBreak).ShouldBe([PunchType.BreakEnd, PunchType.ClockOut]);
    }

    [Fact]
    public void What_is_expected_is_exactly_what_steps_in_sequence()
    {
        foreach (var state in Enum.GetValues<WorkState>())
        {
            var inSequence = Enum.GetValues<PunchType>()
                .Where(type => PunchSequence.Step(state, type).Verdict == SequenceVerdict.InSequence)
                .Order();

            inSequence.ShouldBe(PunchSequence.Expected(state).Order(), $"state {state}");
        }
    }
}
