using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The category of the initial status "en revisión" (07 <c>StatusReasonCategory</c>, RN-143: the worker sees the category, not the heuristic), in the order
/// of RN-144 (SUPUESTO of BLK-F1-006 part 6f).
/// </summary>
public sealed class ReviewCategoryTests
{
    private static readonly PunchVerification Passed = new(VerificationOutcome.Pass, []);

    [Fact]
    public void A_rule_that_did_not_pass_is_the_category_of_its_first_method_without_a_pass_before_any_signal()
    {
        var verification = new PunchVerification(
            VerificationOutcome.Fail,
            [
                new MethodResult(VerificationMethod.RotatingQr, MethodOutcome.Pass),
                new MethodResult(VerificationMethod.WebIp, MethodOutcome.Indeterminate),
                new MethodResult(VerificationMethod.SelfieEvidence, MethodOutcome.Fail),
            ]);

        ReviewCategory.Of(verification, pendingOverdue: false, [RiskSignals.Of(RiskSignalCode.OutOfSequence), RiskSignals.Of(RiskSignalCode.MockLocationDetected)])
            .ShouldBe(StatusReasonCategory.LocationNotVerified, "the WebIp of the web, first in the order of the methods");
        ReviewCategory.Of(new PunchVerification(VerificationOutcome.Fail, [new MethodResult(VerificationMethod.SelfieEvidence, MethodOutcome.Fail)]), false, [])
            .ShouldBe(StatusReasonCategory.IdentityNotVerified);
    }

    [Fact]
    public void A_result_pending_counts_only_past_24_hours()
    {
        var pending = new PunchVerification(VerificationOutcome.Pending, [new MethodResult(VerificationMethod.SelfieEvidence, MethodOutcome.Pending)]);

        ReviewCategory.Of(pending, pendingOverdue: true, [RiskSignals.Of(RiskSignalCode.OutOfSequence)]).ShouldBe(StatusReasonCategory.IdentityNotVerified);
        ReviewCategory.Of(pending, pendingOverdue: false, [RiskSignals.Of(RiskSignalCode.OutOfSequence)]).ShouldBe(StatusReasonCategory.OutOfSequence);
    }

    [Fact]
    public void Out_of_sequence_comes_before_any_other_signal_and_then_the_strongest_signal_decides()
    {
        ReviewCategory.Of(Passed, false, [RiskSignals.Of(RiskSignalCode.MockLocationDetected), RiskSignals.Of(RiskSignalCode.OutOfSequence)])
            .ShouldBe(StatusReasonCategory.OutOfSequence, "RN-022 always sends it to review");
        ReviewCategory.Of(Passed, false, [RiskSignals.ClockSkewExceeded(offline: true), RiskSignals.Of(RiskSignalCode.MockLocationDetected)])
            .ShouldBe(StatusReasonCategory.LocationNotVerified, "High over Medium");
        ReviewCategory.Of(Passed, false, [RiskSignals.Of(RiskSignalCode.DeviceMismatch), RiskSignals.ClockSkewExceeded(offline: true)])
            .ShouldBe(StatusReasonCategory.TimeNotVerified, "a tie of Medium: the first one of the catalogue of 06 §3.6.1");
    }

    [Fact]
    public void A_score_of_several_signals_of_the_same_severity_is_the_category_of_the_first_one_of_the_catalogue()
    {
        // Five Low signals: 50 points, the default risk_score_threshold (RN-143). The score always comes from signals, so it is never a manual review.
        // In each set the first one of the catalogue arrives neither first nor last, it is the only one of its category, and the last one of the catalogue
        // names another category. The first set wins with its highest category, the second with its lowest: only the order of the catalogue gives both
        // (MINOR of #158).
        (RiskSignalCode[] Codes, RiskSignalCode First, StatusReasonCategory Category)[] sets =
        [
            (
                [RiskSignalCode.NewDeviceLogin, RiskSignalCode.IpLocationMismatch, RiskSignalCode.SelfieQualityLow, RiskSignalCode.KioskUnmanaged, RiskSignalCode.SequenceGap],
                RiskSignalCode.SelfieQualityLow,
                StatusReasonCategory.IdentityNotVerified),
            (
                [RiskSignalCode.SequenceGap, RiskSignalCode.LowLocationAccuracy, RiskSignalCode.SelfieQualityLow, RiskSignalCode.KioskUnmanaged, RiskSignalCode.NewDeviceLogin],
                RiskSignalCode.LowLocationAccuracy,
                StatusReasonCategory.LocationNotVerified),
        ];

        foreach (var (codes, first, category) in sets)
        {
            RiskSignal[] lows = [.. codes.Select(static code => RiskSignals.Of(code))];
            var categories = codes.Select(static code => ReviewCategory.Of(code)).ToList();

            lows.ShouldAllBe(static signal => signal.Severity == Severity.Low);
            codes.Min().ShouldBe(first);
            Array.IndexOf(codes, first).ShouldBeInRange(1, codes.Length - 2);
            categories.Count(found => found == category).ShouldBe(1);
            ReviewCategory.Of(codes.Max()).ShouldNotBe(category);
            RiskScore.Of(lows).ShouldBe(50);
            ReviewCategory.Of(Passed, false, lows).ShouldBe(category, $"{first}, the first one of the catalogue (06 §3.6.1)");
        }

        sets[0].Category.ShouldBe(sets[0].Codes.Select(static code => ReviewCategory.Of(code)).Max());
        sets[1].Category.ShouldBe(sets[1].Codes.Select(static code => ReviewCategory.Of(code)).Min());
    }

    [Fact]
    public void Without_a_method_or_a_signal_to_name_it_is_a_manual_review()
    {
        ReviewCategory.Of(Passed, false, []).ShouldBe(StatusReasonCategory.ManualReview);
        ReviewCategory.Of(Passed, false, [RiskSignals.Of(RiskSignalCode.OutsideScheduleWork)]).ShouldBe(StatusReasonCategory.ManualReview);
    }

    [Fact]
    public void Every_signal_of_the_catalogue_and_every_method_has_a_category()
    {
        foreach (var code in Enum.GetValues<RiskSignalCode>())
        {
            Should.NotThrow(() => ReviewCategory.Of(code), code.ToString());
        }

        foreach (var method in Enum.GetValues<VerificationMethod>())
        {
            Should.NotThrow(() => ReviewCategory.Of(method), method.ToString());
        }

        ReviewCategory.Of(RiskSignalCode.OfflineDelayExceeded).ShouldBe(StatusReasonCategory.TimeNotVerified);
        ReviewCategory.Of(RiskSignalCode.DeviceRevokedAfterCapture).ShouldBe(StatusReasonCategory.DeviceNotVerified);
        ReviewCategory.Of(RiskSignalCode.KioskPinMismatch).ShouldBe(StatusReasonCategory.IdentityNotVerified);
        ReviewCategory.Of(VerificationMethod.Geofence).ShouldBe(StatusReasonCategory.LocationNotVerified);
    }

    [Fact]
    public void The_categories_are_the_ones_of_07()
    {
        Enum.GetNames<StatusReasonCategory>().ShouldBe(
            ["LocationNotVerified", "TimeNotVerified", "DeviceNotVerified", "IdentityNotVerified", "OutOfSequence", "ManualReview"]);
    }
}
