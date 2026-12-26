using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Jornada.Modules.TimeTracking.Domain.Time;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>The offline window of RN-008 and D25 (<c>OfflineDelayExceeded</c>) and the <c>deviceSeq</c> of 05 §6.2 (<c>SequenceGap</c>).</summary>
public sealed class OfflineDetectorsTests
{
    private const long Top = 9_007_199_254_740_991;

    private static readonly Instant AnchorAt = Instant.FromUtc(2027, 1, 15, 14, 0);
    private static readonly Duration MaxAge = TrustedTimeCalculator.PlatformMaxAnchorAge;
    private static readonly Duration Threshold = Duration.FromSeconds(300);
    private static readonly Duration Window72 = Duration.FromHours(72);
    private static readonly RiskSignal Delay = new(RiskSignalCode.OfflineDelayExceeded, Severity.Medium);
    private static readonly RiskSignal Gap = new(RiskSignalCode.SequenceGap, Severity.Low);

    [Theory]
    [InlineData(24, -1, false)]
    [InlineData(24, 0, false)]
    [InlineData(24, 1, true)]
    [InlineData(72, -1_000, false)]
    [InlineData(72, -1, false)]
    [InlineData(72, 0, false)]
    [InlineData(72, 1, true)]
    [InlineData(72, 999, true)]
    [InlineData(72, 1_000, true)]
    [InlineData(168, -1, false)]
    [InlineData(168, 0, false)]
    [InlineData(168, 1, true)]
    public void The_delay_passes_the_window_on_the_exact_duration(int windowHours, long msPastWindow, bool exceeded)
    {
        // RN-008 with the recommended answer to question 1: receipt − trusted time > window on the exact duration at whole milliseconds; a delay equal to
        // the window gives no signal. The 24 h of a software key, the 72 h by default and the 168 h at most (D25). SyncDelaySeconds stays truncated.
        var window = Duration.FromHours(windowHours);
        var time = Received(window + Duration.FromMilliseconds(msPastWindow));

        time.SyncDelay.ShouldBe(window + Duration.FromMilliseconds(msPastWindow));
        time.SyncDelaySeconds.ShouldBe((int)((window.ToInt64Nanoseconds() / 1_000_000 + msPastWindow) / 1_000));
        OfflineDetectors.OfflineDelayExceeded(time.SyncDelay, window).ShouldBe(exceeded ? Delay : null);
    }

    [Fact]
    public void Eighty_hours_pass_a_window_of_72_not_one_of_168_and_thirty_hours_pass_the_24_of_a_software_key()
    {
        // The cases of TST-057 on the pure core. The time itself carries no signal (anchored, the clock of the device right), so only the window decides
        // the status (RN-144, D25).
        var eighty = Received(Duration.FromHours(80));
        var thirty = Received(Duration.FromHours(30));

        eighty.Signals.ShouldBeEmpty();
        Status(eighty, Window72).ShouldBe(PunchStatus.UnderReview);
        Status(eighty, Duration.FromHours(168)).ShouldBe(PunchStatus.Valid);
        Status(thirty, Duration.FromHours(24)).ShouldBe(PunchStatus.UnderReview);
        Status(thirty, Window72).ShouldBe(PunchStatus.Valid);
    }

    [Fact]
    public void A_delay_from_a_clock_at_the_start_of_time_still_passes_the_window()
    {
        // An unanchored capture whose clock says the first instant: the delay is exact (its int saturates), and it passes even the longest window.
        var input = new TrustedTimeInput(true, Instant.MinValue.WithOffset(Offset.Zero), null, null, null, null, AnchorAt);
        var time = TrustedTimeCalculator.Compute(input, MaxAge, Threshold);

        time.SyncDelay.ShouldBe(AnchorAt - Instant.MinValue);
        time.SyncDelaySeconds.ShouldBe(int.MaxValue);
        OfflineDetectors.OfflineDelayExceeded(time.SyncDelay, Duration.FromHours(168)).ShouldBe(Delay);
        OfflineDetectors.OfflineDelayExceeded(Duration.Zero, Duration.FromHours(1)).ShouldBeNull();
    }

    [Fact]
    public void The_first_sequence_of_a_device_and_the_next_one_carry_nothing()
    {
        OfflineDetectors.DeviceSequence(null, 311, usedByAnotherPunch: false).ShouldBe(new DeviceSeqCheck(DeviceSeqVerdict.First, 0));
        OfflineDetectors.DeviceSequence(310, 311, usedByAnotherPunch: false).ShouldBe(new DeviceSeqCheck(DeviceSeqVerdict.Next, 0));
        OfflineDetectors.DeviceSequence(Top - 1, Top, usedByAnotherPunch: false).Verdict.ShouldBe(DeviceSeqVerdict.Next);
        OfflineDetectors.DeviceSequence(310, 311, usedByAnotherPunch: false).Signal.ShouldBeNull();
        OfflineDetectors.DeviceSequence(null, 0, usedByAnotherPunch: false).Signal.ShouldBeNull();
    }

    [Theory]
    [InlineData(310, 312, 1)]
    [InlineData(310, 315, 4)]
    [InlineData(0, Top, Top - 1)]
    public void A_sequence_beyond_the_next_one_is_a_gap_of_severity_low_with_what_it_skipped(long last, long seq, long missing)
    {
        var check = OfflineDetectors.DeviceSequence(last, seq, usedByAnotherPunch: false);

        check.ShouldBe(new DeviceSeqCheck(DeviceSeqVerdict.Gap, missing));
        check.Signal.ShouldBe(Gap);
        check.RaisesSecurityEvent.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, 311L)]
    [InlineData(310L, 311L)]
    [InlineData(311L, 311L)]
    [InlineData(400L, 311L)]
    public void A_sequence_another_punch_already_carried_is_a_repeat_with_a_gap_and_a_security_event(long? last, long seq)
    {
        var check = OfflineDetectors.DeviceSequence(last, seq, usedByAnotherPunch: true);

        check.ShouldBe(new DeviceSeqCheck(DeviceSeqVerdict.Repeat, 0));
        check.Signal.ShouldBe(Gap);
        check.RaisesSecurityEvent.ShouldBeTrue();
    }

    [Theory]
    [InlineData(311, 311)]
    [InlineData(311, 310)]
    [InlineData(311, 0)]
    public void A_sequence_at_or_below_the_last_seen_that_nobody_carried_is_behind_and_decides_no_signal(long last, long seq)
    {
        // PREGUNTA ABIERTA of the note: 08 F08 ("fuera de orden") against 05 §6.2, 06 and 07 §4.6 (only gaps). The core leaves the signal undecided.
        var check = OfflineDetectors.DeviceSequence(last, seq, usedByAnotherPunch: false);

        check.ShouldBe(new DeviceSeqCheck(DeviceSeqVerdict.Behind, 0));
        check.Signal.ShouldBeNull();
        check.RaisesSecurityEvent.ShouldBeFalse();
    }

    [Fact]
    public void A_negative_sequence_never_reaches_the_check()
    {
        // 07 deviceSeq has a minimum of 0, so the envelope rejects it before (13b); here it would make the difference overflow.
        Should.Throw<ArgumentOutOfRangeException>(() => OfflineDetectors.DeviceSequence(null, -1, usedByAnotherPunch: false));
        Should.Throw<ArgumentOutOfRangeException>(() => OfflineDetectors.DeviceSequence(long.MinValue, 1, usedByAnotherPunch: false));
    }

    // An anchored capture an hour after the anchor, its clock right, received after the given delay.
    private static TrustedTimeResult Received(Duration delay)
    {
        var capturedAt = AnchorAt + Duration.FromHours(1);
        var input = new TrustedTimeInput(
            CapturedOffline: true,
            DeviceWallClock: capturedAt.WithOffset(Offset.FromHours(-6)),
            MonotonicNs: 3_600_000_000_000,
            BootId: "57",
            LastSync: new LastSyncClaim(AnchorAt, 0, "57", TimeTokenVerdict.Valid),
            LastClockOffsetMs: null,
            ServerReceivedAt: capturedAt + delay);
        var time = TrustedTimeCalculator.Compute(input, MaxAge, Threshold);
        time.TrustedAt.ShouldBe(capturedAt);
        return time;
    }

    private static PunchStatus Status(TrustedTimeResult time, Duration window)
    {
        RiskSignal[] signals = [.. time.Signals, .. new[] { OfflineDetectors.OfflineDelayExceeded(time.SyncDelay, window) }.OfType<RiskSignal>()];
        var thresholds = new ReviewThresholds(Severity.Medium, 50, JustificationOnHigh: false);
        var decision = InitialStatus.Decide(null, true, VerificationOutcome.Pass, false, signals, thresholds);
        return decision.ShouldBeOfType<PunchDecision.Record>().Status;
    }
}
