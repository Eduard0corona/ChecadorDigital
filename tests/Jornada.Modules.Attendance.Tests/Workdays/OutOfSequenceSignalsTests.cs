using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The punches the recalculation sends to review because RN-022 leaves them out of sequence (BLK-F1-018 part 18e, <see cref="OutOfSequenceSignals"/>):
/// one <c>AddRiskSignalV1</c> (<c>OutOfSequence</c>, <c>Medium</c>) for each punch that no stored row of the date reported yet.
/// </summary>
public sealed class OutOfSequenceSignalsTests
{
    private const string Monday = "2027-03-08";

    private const string Tuesday = "2027-03-09";

    private static readonly Instant Later = Instant.FromUtc(2027, 3, 20, 0, 0);

    private static readonly EmployeeId Ana = EmployeeId.From(new Guid("0193a1b2-0000-7000-8000-000000000002"));

    private static readonly ScheduledHours NineToSix = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));

    [Fact]
    public void RN_022_a_second_entry_in_a_row_is_sent_to_review_once_and_the_stored_row_that_reports_it_sends_nothing_more()
    {
        var entry = In($"{Monday}T09:00");
        var second = In($"{Monday}T09:10");
        var exit = Out($"{Monday}T18:00");
        var calculated = Calculate(Week(Monday, Monday, (Monday, NineToSix)), Later, entry, second, exit);
        calculated.ShouldHaveSingleItem().Anomalies.ShouldBe([new OutOfSequence(second.PunchId)]);

        // The first recalculation: no row stored yet, so the punch is sent.
        OutOfSequenceSignals.Reported([]).ShouldBeEmpty();
        OutOfSequenceSignals.ToSend(calculated, new HashSet<Guid>())
            .ShouldBe([new AddRiskSignalV1(second.PunchId, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);

        // The next one reads the row it wrote: the punch was reported, so it is not sent again (a validated punch stays validated).
        var row = WorkdayRecords.New(Ana, calculated[0], WorkdayRecordsTests.Placement, WorkdayRecordsTests.Sources);
        var reported = OutOfSequenceSignals.Reported([row]);
        reported.ShouldBe([second.PunchId]);
        OutOfSequenceSignals.ToSend(calculated, reported).ShouldBeEmpty();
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
        OutOfSequenceSignals.ToSend(calculated, new HashSet<Guid>())
            .ShouldBe([new AddRiskSignalV1(exit.PunchId, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);
    }

    [Fact]
    public void A_missing_punch_is_not_sent_and_only_the_punches_not_reported_are()
    {
        // An entry alone: MissingPunch(ClockOut), which the engine reports and never sends as a signal (RN-025).
        var alone = Calculate(Week(Monday, Monday, (Monday, NineToSix)), Later, In($"{Monday}T09:00"));
        alone.ShouldHaveSingleItem().Anomalies.ShouldHaveSingleItem().ShouldBeOfType<MissingPunch>();
        OutOfSequenceSignals.ToSend(alone, new HashSet<Guid>()).ShouldBeEmpty();
        OutOfSequenceSignals.Reported([WorkdayRecords.New(Ana, alone[0], WorkdayRecordsTests.Placement, WorkdayRecordsTests.Sources)]).ShouldBeEmpty();

        // Two strays: the one already reported is not sent again, the other one is, in the order of the workday.
        var entry = In($"{Monday}T09:00");
        var second = In($"{Monday}T09:10");
        var third = In($"{Monday}T09:20");
        var calculated = Calculate(Week(Monday, Monday, (Monday, NineToSix)), Later, entry, second, third, Out($"{Monday}T18:00"));
        calculated.ShouldHaveSingleItem().Anomalies.ShouldBe([new OutOfSequence(second.PunchId), new OutOfSequence(third.PunchId)]);
        OutOfSequenceSignals.ToSend(calculated, new HashSet<Guid> { second.PunchId })
            .ShouldBe([new AddRiskSignalV1(third.PunchId, SignalCode.OutOfSequence, SignalSeverityCode.Medium)]);
        OutOfSequenceSignals.ToSend(calculated, new HashSet<Guid>()).Select(static signal => signal.PunchId).ShouldBe([second.PunchId, third.PunchId]);
    }
}
