using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>06 §3.6.1 and RN-143: the catalogue of signals, their severities and the score.</summary>
public sealed class RiskSignalsTests
{
    [Fact]
    public void The_catalogue_has_every_code_once()
    {
        RiskSignals.Catalogue.Count.ShouldBe(34);
        RiskSignals.Catalogue.Select(definition => definition.Code).ShouldBeUnique();
        RiskSignals.Catalogue.Select(definition => definition.Code).Order().ShouldBe(Enum.GetValues<RiskSignalCode>().Order());
    }

    [Fact]
    public void Only_three_signals_have_a_severity_for_each_case()
    {
        RiskSignals.Catalogue.Where(definition => definition.Otherwise is not null).Select(definition => definition.Code).ShouldBe(
            [RiskSignalCode.ClockSkewExceeded, RiskSignalCode.PunchDuringAbsence, RiskSignalCode.ForeignSite],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("NearDuplicate", "Info")]
    [InlineData("LowLocationAccuracy", "Low")]
    [InlineData("OutOfSequence", "Medium")]
    [InlineData("NewDevice", "Medium")]
    [InlineData("MockLocationDetected", "High")]
    [InlineData("KioskPinMismatch", "High")]
    public void A_signal_takes_its_default_severity(string code, string severity)
    {
        var signal = Enum.Parse<RiskSignalCode>(code);

        RiskSignals.Of(signal).ShouldBe(new RiskSignal(signal, Enum.Parse<Severity>(severity)));
    }

    [Theory]
    [InlineData("ClockSkewExceeded")]
    [InlineData("ForeignSite")]
    [InlineData("PunchDuringAbsence")]
    public void A_signal_with_two_severities_asks_for_its_case(string code)
    {
        Should.Throw<ArgumentException>(() => RiskSignals.Of(Enum.Parse<RiskSignalCode>(code)));
    }

    [Fact]
    public void The_case_picks_the_severity()
    {
        RiskSignals.ClockSkewExceeded(offline: false).Severity.ShouldBe(Severity.Info);
        RiskSignals.ClockSkewExceeded(offline: true).Severity.ShouldBe(Severity.Medium);
        RiskSignals.ForeignSite(allowed: true).Severity.ShouldBe(Severity.Low);
        RiskSignals.ForeignSite(allowed: false).Severity.ShouldBe(Severity.Medium);
        RiskSignals.PunchDuringAbsence(sickLeave: false).Severity.ShouldBe(Severity.Info);
        RiskSignals.PunchDuringAbsence(sickLeave: true).Severity.ShouldBe(Severity.High);
    }

    [Fact]
    public void The_detector_of_each_signal_is_the_one_of_the_catalogue()
    {
        RiskSignals.Definition(RiskSignalCode.NearDuplicate).Detection.ShouldBe(SignalDetection.Sync);
        RiskSignals.Definition(RiskSignalCode.OutsideScheduleWork).Detection.ShouldBe(SignalDetection.Async);
        RiskSignals.Definition(RiskSignalCode.EvidenceNotReceived).Detection.ShouldBe(SignalDetection.Async);
        RiskSignals.Definition(RiskSignalCode.ClockSkewExceeded).Detection.ShouldBe(SignalDetection.Sync);
    }

    [Theory]
    [InlineData("Info", 0)]
    [InlineData("Low", 10)]
    [InlineData("Medium", 30)]
    [InlineData("High", 60)]
    public void Each_severity_weighs_as_RN_143(string severity, int weight)
    {
        RiskScore.Weight(Enum.Parse<Severity>(severity)).ShouldBe(weight);
    }

    [Fact]
    public void The_score_is_the_sum_of_the_weights_and_the_greatest_severity_is_kept()
    {
        RiskSignal[] signals = [RiskSignals.Of(RiskSignalCode.LowLocationAccuracy), RiskSignals.Of(RiskSignalCode.ApproximateLocationOnly), RiskSignals.Of(RiskSignalCode.NearDuplicate)];

        RiskScore.Of(signals).ShouldBe(20);
        RiskScore.MaxSeverity(signals).ShouldBe(Severity.Low);
    }

    [Fact]
    public void Without_signals_the_score_is_zero_and_there_is_no_severity()
    {
        RiskScore.Of([]).ShouldBe(0);
        RiskScore.MaxSeverity([]).ShouldBeNull();
    }

    [Fact]
    public void D18_a_punch_has_each_signal_once_with_the_greatest_severity_two_detectors_gave_it_so_its_unique_key_never_loses_the_punch()
    {
        var travel = RiskSignals.Of(RiskSignalCode.ImpossibleTravel);
        var signals = RiskSignals.OnePerCode(
        [
            RiskSignals.ClockSkewExceeded(offline: false),
            travel,
            RiskSignals.ClockSkewExceeded(offline: true),
            RiskSignals.ClockSkewExceeded(offline: false),
            travel,
        ]);

        signals.ShouldBe([RiskSignals.ClockSkewExceeded(offline: true), travel], "the first place of each code, with the greater severity");
        RiskScore.Of(signals).ShouldBe(60, "30 + 30: each code weighs once");
        RiskSignals.OnePerCode([]).ShouldBeEmpty();
    }
}
