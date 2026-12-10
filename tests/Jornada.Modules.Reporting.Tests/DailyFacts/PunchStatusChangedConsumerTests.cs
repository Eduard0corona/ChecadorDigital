using Jornada.Modules.Reporting.DailyFacts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Reporting.Tests.DailyFacts;

/// <summary>
/// Which changes of the inputs of a workday rewrite the daily fact without waiting for a new workday (BLK-F1-032 part 32b-3, review of #319): those that
/// may change the status of a punch already in a workday; a punch recorded reaches the fact with the recalculation that adds its id.
/// </summary>
public sealed class PunchStatusChangedConsumerTests
{
    [Theory]
    [InlineData(WorkdayInputsChange.PunchStatusChanged, true)]
    [InlineData(WorkdayInputsChange.CorrectionApplied, true)]
    [InlineData(WorkdayInputsChange.PunchRecorded, false)]
    public void Only_a_change_that_may_change_the_status_of_a_punch_of_a_workday_rewrites_the_fact(WorkdayInputsChange reason, bool rewrites) =>
        PunchStatusChangedConsumer.Rewrites(reason).ShouldBe(rewrites);

    [Fact]
    public void Every_reason_of_the_contract_is_decided()
    {
        // A reason added to the contract must be decided here, not ignored by default without anyone noticing.
        Enum.GetValues<WorkdayInputsChange>().ShouldBe(
            [WorkdayInputsChange.PunchRecorded, WorkdayInputsChange.PunchStatusChanged, WorkdayInputsChange.CorrectionApplied], ignoreOrder: true);
    }
}
