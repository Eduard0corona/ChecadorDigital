using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-144 (D18): the initial status of a punch, with the examples of 03.</summary>
public sealed class InitialStatusTests
{
    private static readonly ReviewThresholds Defaults = new(Severity.Medium, 50, JustificationOnHigh: false);

    private static PunchDecision Decide(
        VerificationOutcome verification,
        IReadOnlyCollection<RiskSignal> signals,
        ReviewThresholds? thresholds = null,
        bool pendingOverdue = false,
        AttemptReason? reject = null,
        bool employmentInForce = true) =>
        InitialStatus.Decide(reject, employmentInForce, verification, pendingOverdue, signals, thresholds ?? Defaults);

    [Fact]
    public void Without_signals_and_with_a_pass_the_punch_is_valid()
    {
        Decide(VerificationOutcome.Pass, []).ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 0, null));
    }

    [Fact]
    public void A_failed_verification_records_the_punch_under_review_never_blocks_it()
    {
        Decide(VerificationOutcome.Fail, []).ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 0, null));
    }

    [Fact]
    public void Two_low_signals_with_a_pass_stay_valid()
    {
        RiskSignal[] signals = [RiskSignals.Of(RiskSignalCode.LowLocationAccuracy), RiskSignals.Of(RiskSignalCode.NewDeviceLogin)];

        Decide(VerificationOutcome.Pass, signals).ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 20, Severity.Low));
    }

    [Fact]
    public void A_signal_of_the_minimum_severity_sends_it_to_review()
    {
        // NewDevice is Medium (30, under the threshold of 50) and is not OutOfSequence, which goes to review by its own branch: only the severity sends it.
        Decide(VerificationOutcome.Pass, [RiskSignals.Of(RiskSignalCode.NewDevice)])
            .ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
    }

    [Fact]
    public void The_minimum_severity_is_inclusive_and_a_signal_below_it_stays_valid()
    {
        var low = new ReviewThresholds(Severity.Low, 50, JustificationOnHigh: false);

        Decide(VerificationOutcome.Pass, [RiskSignals.Of(RiskSignalCode.LowLocationAccuracy)], low)
            .ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 10, Severity.Low));
        Decide(VerificationOutcome.Pass, [RiskSignals.Of(RiskSignalCode.LowLocationAccuracy)])
            .ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 10, Severity.Low));
    }

    [Fact]
    public void A_punch_out_of_sequence_is_under_review_whatever_the_thresholds()
    {
        var lenient = new ReviewThresholds(Severity.High, 100, JustificationOnHigh: false);

        Decide(VerificationOutcome.Pass, [RiskSignals.Of(RiskSignalCode.OutOfSequence)], lenient)
            .ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
        Decide(VerificationOutcome.Pass, [RiskSignals.Of(RiskSignalCode.NewDevice)], lenient)
            .ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 30, Severity.Medium));
    }

    [Fact]
    public void A_score_at_the_threshold_sends_it_to_review_even_with_low_signals()
    {
        var signals = Enumerable.Repeat(RiskSignals.Of(RiskSignalCode.LowLocationAccuracy), 5).ToList();
        var lenient = Defaults with { ReviewMinSeverity = Severity.High };

        Decide(VerificationOutcome.Pass, signals, lenient).ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 50, Severity.Low));
        Decide(VerificationOutcome.Pass, signals.Take(4).ToList(), lenient).ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 40, Severity.Low));
    }

    [Fact]
    public void An_info_signal_never_sends_it_to_review_by_itself()
    {
        Decide(VerificationOutcome.Pass, [RiskSignals.ClockSkewExceeded(offline: false), RiskSignals.Of(RiskSignalCode.NearDuplicate)])
            .ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 0, Severity.Info));
    }

    [Fact]
    public void A_pending_result_is_valid_until_it_is_overdue()
    {
        Decide(VerificationOutcome.Pending, []).ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 0, null));
        Decide(VerificationOutcome.Pending, [], pendingOverdue: true).ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 0, null));
        Decide(VerificationOutcome.Pass, [], pendingOverdue: true).ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 0, null));
    }

    [Fact]
    public void A_reject_keeps_an_attempt_before_anything_else()
    {
        Decide(VerificationOutcome.Fail, [RiskSignals.Of(RiskSignalCode.MockLocationDetected)], reject: AttemptReason.ChannelNotAllowed, employmentInForce: false)
            .ShouldBe(new PunchDecision.Attempt(AttemptReason.ChannelNotAllowed));
    }

    [Fact]
    public void An_employment_not_in_force_keeps_an_attempt()
    {
        Decide(VerificationOutcome.Pass, [], employmentInForce: false).ShouldBe(new PunchDecision.Attempt(AttemptReason.InactiveEmployment));
    }

    [Fact]
    public void A_high_signal_asks_for_a_justification_only_with_the_policy()
    {
        RiskSignal[] high = [RiskSignals.Of(RiskSignalCode.MockLocationDetected)];

        Decide(VerificationOutcome.Pass, high).ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 60, Severity.High));
        Decide(VerificationOutcome.Pass, high, Defaults with { JustificationOnHigh = true })
            .ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, true, 60, Severity.High));
        Decide(VerificationOutcome.Pass, [RiskSignals.Of(RiskSignalCode.OutOfSequence)], Defaults with { JustificationOnHigh = true })
            .ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
    }
}
