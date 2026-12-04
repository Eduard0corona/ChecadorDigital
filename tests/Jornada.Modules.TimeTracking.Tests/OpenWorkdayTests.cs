using Jornada.Modules.TimeTracking.Domain;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-005 on the punch path: when an open workday closes without its exit, and where the next punch arrives in the sequence of RN-022.</summary>
public sealed class OpenWorkdayTests
{
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly Instant Six = Instant.FromUtc(2027, 1, 16, 0, 0);

    // The defaults of 03 §12.3: missing_clockout_grace_hours 4, open_workday_max_hours 16.
    private static readonly OpenWorkdayRules Defaults = new(Duration.FromHours(4), Duration.FromHours(16));

    [Fact]
    public void The_workday_closes_at_the_scheduled_end_plus_the_grace_or_at_the_maximum_after_the_entry_whichever_comes_first()
    {
        OpenWorkday.ExpiresAt(Nine, Six, Defaults).ShouldBe(Six + Duration.FromHours(4), "09:00–18:00: 18:00 + 4 h comes before 09:00 + 16 h");
        OpenWorkday.ExpiresAt(Nine, Six + Duration.FromHours(6), Defaults)
            .ShouldBe(Nine + Duration.FromHours(16), "a scheduled end far away: the maximum after the entry bounds it");
        OpenWorkday.ExpiresAt(Nine, null, Defaults).ShouldBe(Nine + Duration.FromHours(16), "a day without schedule: only the maximum");
        OpenWorkday.ExpiresAt(Nine, Six, new OpenWorkdayRules(Duration.FromHours(2), Duration.FromHours(12)))
            .ShouldBe(Six + Duration.FromHours(2), "the values of the worker, not constants");
    }

    [Fact]
    public void An_entry_after_the_scheduled_end_plus_the_grace_is_not_of_that_shift_and_only_the_maximum_bounds_it()
    {
        var late = Six + Duration.FromHours(5);

        OpenWorkday.ExpiresAt(late, Six, Defaults).ShouldBe(late + Duration.FromHours(16), "closing it at once would leave its exit without an entry");
        OpenWorkday.ExpiresAt(Six + Duration.FromHours(4), Six, Defaults)
            .ShouldBe(Six + Duration.FromHours(20), "an entry at the very instant the shift closes is not of that shift either");
    }

    [Fact]
    public void A_punch_after_the_open_workday_closed_arrives_out_of_any_workday()
    {
        var closes = Six + Duration.FromHours(4);

        OpenWorkday.Arrival(WorkState.Working, closes, closes - Duration.FromMilliseconds(1)).ShouldBe(WorkState.Working);
        OpenWorkday.Arrival(WorkState.Working, closes, closes).ShouldBe(WorkState.Off, "from the instant it closes");
        OpenWorkday.Arrival(WorkState.OnBreak, closes, closes + Duration.FromDays(1)).ShouldBe(WorkState.Off);
        OpenWorkday.Arrival(WorkState.Off, null, closes).ShouldBe(WorkState.Off);
    }

    [Fact]
    public void An_entry_fixes_when_its_workday_closes_a_punch_inside_keeps_it_and_one_that_leaves_the_workday_clears_it()
    {
        var closes = Six + Duration.FromHours(4);

        OpenWorkday.After(WorkState.Off, PunchSequence.Step(WorkState.Off, PunchType.ClockIn), null, Nine, Six, Defaults).ShouldBe(closes);
        OpenWorkday.After(WorkState.Working, PunchSequence.Step(WorkState.Working, PunchType.BreakStart), closes, Nine + Duration.FromHours(4), Six, Defaults)
            .ShouldBe(closes, "a break does not move it");
        OpenWorkday.After(WorkState.Working, PunchSequence.Step(WorkState.Working, PunchType.ClockIn), closes, Nine + Duration.FromHours(1), Six, Defaults)
            .ShouldBe(closes, "a second entry inside the workday is out of sequence and leaves it where it was");
        OpenWorkday.After(WorkState.OnBreak, PunchSequence.Step(WorkState.OnBreak, PunchType.ClockOut), closes, Six, Six, Defaults).ShouldBeNull();
        OpenWorkday.After(WorkState.Off, PunchSequence.Step(WorkState.Off, PunchType.ClockOut), null, Six, Six, Defaults)
            .ShouldBeNull("an exit without an entry leaves the worker out of any workday");
        OpenWorkday.After(WorkState.Off, PunchSequence.Step(WorkState.Off, PunchType.BreakStart), null, Six, Six, Defaults).ShouldBeNull();
    }

    [Fact]
    public void An_entry_after_a_forgotten_exit_opens_a_new_workday_in_sequence()
    {
        // Monday 09:00–18:00 without the exit; Tuesday 08:55 the worker arrives: the open workday of Monday closed at 22:00.
        var mondayCloses = OpenWorkday.ExpiresAt(Nine, Six, Defaults);
        var tuesday = Nine + Duration.FromDays(1) - Duration.FromMinutes(5);
        var arrival = OpenWorkday.Arrival(WorkState.Working, mondayCloses, tuesday);
        var step = PunchSequence.Step(arrival, PunchType.ClockIn);

        step.ShouldBe(new SequenceStep(WorkState.Working, SequenceVerdict.InSequence));
        OpenWorkday.After(arrival, step, mondayCloses, tuesday, Six + Duration.FromDays(1), Defaults).ShouldBe(Six + Duration.FromDays(1) + Duration.FromHours(4));
    }

    [Fact]
    public void A_worker_inside_a_workday_without_the_instant_it_closes_is_an_error()
    {
        Should.Throw<ArgumentException>(() =>
            OpenWorkday.After(WorkState.Working, PunchSequence.Step(WorkState.Working, PunchType.BreakStart), null, Nine, Six, Defaults));
    }
}
