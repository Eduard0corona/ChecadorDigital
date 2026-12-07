using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The punches the recalculation sends to review because RN-022 leaves them out of sequence (BLK-F1-018 part 18e, <see cref="OutOfSequenceSignals"/>):
/// one <c>AddRiskSignalV1</c> (<c>OutOfSequence</c>, <c>Medium</c>) for each punch out of sequence of the workdays, with every recalculation.
/// </summary>
public sealed class OutOfSequenceSignalsTests
{
    private const string Monday = "2027-03-08";

    private const string Tuesday = "2027-03-09";

    private static readonly Instant Later = Instant.FromUtc(2027, 3, 20, 0, 0);

    private static readonly ScheduledHours NineToSix = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));

    [Fact]
    public void RN_022_a_second_entry_in_a_row_is_sent_to_review()
    {
        var entry = In($"{Monday}T09:00");
        var second = In($"{Monday}T09:10");
        var exit = Out($"{Monday}T18:00");
        var calculated = Calculate(Week(Monday, Monday, (Monday, NineToSix)), Later, entry, second, exit);
        calculated.ShouldHaveSingleItem().Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);

        OutOfSequenceSignals.ToSend(calculated).ShouldBe([new AddRiskSignalV1(second.PunchId, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);
    }

    [Fact]
    public void RN_005_the_late_exit_17_h_after_its_entry_is_sent_to_review()
    {
        // 16 h of open_workday_max_hours: an exit at 02:00 of the next day enters the open workday out of sequence.
        var entry = In($"{Monday}T09:00");
        var exit = Out($"{Tuesday}T02:00");
        var calculated = Calculate(Week(Monday, Tuesday, (Monday, NineToSix)), Later, entry, exit);

        var workday = calculated.ShouldHaveSingleItem();
        workday.Anomalies.ShouldContain(new OutOfSequence(exit.PunchId));
        OutOfSequenceSignals.ToSend(calculated).ShouldBe([new AddRiskSignalV1(exit.PunchId, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);
    }

    [Fact]
    public void A_missing_punch_is_not_sent_and_two_strays_are_sent_once_each_in_the_order_of_the_workday()
    {
        // An entry alone: MissingPunch(ClockOut), which the engine reports and never sends as a signal (RN-025).
        var alone = Calculate(Week(Monday, Monday, (Monday, NineToSix)), Later, In($"{Monday}T09:00"));
        alone.ShouldHaveSingleItem().Anomalies.ShouldHaveSingleItem().ShouldBeOfType<MissingPunch>();
        OutOfSequenceSignals.ToSend(alone).ShouldBeEmpty();

        var entry = In($"{Monday}T09:00");
        var second = In($"{Monday}T09:10");
        var third = In($"{Monday}T09:20");
        var calculated = Calculate(Week(Monday, Monday, (Monday, NineToSix)), Later, entry, second, third, Out($"{Monday}T18:00"));
        calculated.ShouldHaveSingleItem().Anomalies.ShouldBe([new OutOfSequence(second.PunchId), new OutOfSequence(third.PunchId)]);
        OutOfSequenceSignals.ToSend(calculated).Select(static signal => signal.PunchId).ShouldBe([second.PunchId, third.PunchId]);

        // The same punch reported by two workdays of the date is sent once.
        OutOfSequenceSignals.ToSend([calculated[0], calculated[0]]).Select(static signal => signal.PunchId).ShouldBe([second.PunchId, third.PunchId]);
    }
}
