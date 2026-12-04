using Jornada.Modules.TimeTracking.Domain;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>The detectors of an online punch: <c>NearDuplicate</c> (RN-023), <c>OutOfSequence</c> (RN-022) and <c>ClockSkewExceeded</c> (RN-008).</summary>
public sealed class SyncDetectorsTests
{
    private static readonly Instant Nine = Instant.FromUtc(2026, 12, 4, 15, 0);

    private static readonly Duration Window = Duration.FromSeconds(60);

    private static readonly Duration Threshold = Duration.FromSeconds(300);

    [Fact]
    public void The_same_type_inside_the_window_is_a_near_duplicate()
    {
        var last = new LastPunch(PunchType.ClockIn, Nine);

        SyncDetectors.NearDuplicate(last, PunchType.ClockIn, Nine + Duration.FromSeconds(60), Window)
            .ShouldBe(new RiskSignal(RiskSignalCode.NearDuplicate, Severity.Info));
        SyncDetectors.NearDuplicate(last, PunchType.ClockIn, Nine, Window).ShouldNotBeNull();
    }

    [Fact]
    public void Past_the_window_another_type_or_the_first_punch_is_no_duplicate()
    {
        var last = new LastPunch(PunchType.ClockIn, Nine);

        SyncDetectors.NearDuplicate(last, PunchType.ClockIn, Nine + Duration.FromSeconds(61), Window).ShouldBeNull();
        SyncDetectors.NearDuplicate(last, PunchType.BreakStart, Nine + Duration.FromSeconds(5), Window).ShouldBeNull();
        SyncDetectors.NearDuplicate(null, PunchType.ClockIn, Nine, Window).ShouldBeNull();
    }

    [Fact]
    public void A_punch_inside_the_window_before_the_last_one_is_also_a_near_duplicate()
    {
        // RN-023 "≤ 60 s de diferencia": two taps sent at once may be saved in another order than their receipt (MINOR of #151).
        var last = new LastPunch(PunchType.ClockOut, Nine);

        SyncDetectors.NearDuplicate(last, PunchType.ClockOut, Nine - Duration.FromMilliseconds(50), Window).ShouldNotBeNull();
        SyncDetectors.NearDuplicate(last, PunchType.ClockOut, Nine - Duration.FromSeconds(60), Window).ShouldNotBeNull();
        SyncDetectors.NearDuplicate(last, PunchType.ClockOut, Nine - Duration.FromSeconds(61), Window).ShouldBeNull();
    }

    [Fact]
    public void A_window_of_zero_only_catches_the_same_instant()
    {
        var last = new LastPunch(PunchType.ClockOut, Nine);

        SyncDetectors.NearDuplicate(last, PunchType.ClockOut, Nine, Duration.Zero).ShouldNotBeNull();
        SyncDetectors.NearDuplicate(last, PunchType.ClockOut, Nine + Duration.FromMilliseconds(1), Duration.Zero).ShouldBeNull();
        SyncDetectors.NearDuplicate(last, PunchType.ClockOut, Nine - Duration.FromMilliseconds(1), Duration.Zero).ShouldBeNull();
    }

    [Fact]
    public void Only_a_punch_out_of_sequence_carries_the_signal()
    {
        SyncDetectors.OutOfSequence(SequenceVerdict.OutOfSequence).ShouldBe(new RiskSignal(RiskSignalCode.OutOfSequence, Severity.Medium));
        SyncDetectors.OutOfSequence(SequenceVerdict.InSequence).ShouldBeNull();
        SyncDetectors.OutOfSequence(SequenceVerdict.MissingClockIn).ShouldBeNull();
    }

    [Fact]
    public void A_device_clock_past_the_threshold_either_way_is_a_skew_of_severity_info()
    {
        var offset = Offset.FromHours(-6);
        var ahead = (Nine + Duration.FromSeconds(301)).WithOffset(offset);
        var behind = (Nine - Duration.FromSeconds(301)).WithOffset(offset);

        SyncDetectors.ClockSkewExceeded(ahead, Nine, Threshold).ShouldBe(new RiskSignal(RiskSignalCode.ClockSkewExceeded, Severity.Info));
        SyncDetectors.ClockSkewExceeded(behind, Nine, Threshold).ShouldNotBeNull();
    }

    [Fact]
    public void A_device_clock_at_the_threshold_or_without_a_clock_is_no_skew()
    {
        var atThreshold = (Nine + Duration.FromSeconds(300)).WithOffset(Offset.FromHours(-6));

        SyncDetectors.ClockSkewExceeded(atThreshold, Nine, Threshold).ShouldBeNull();
        SyncDetectors.ClockSkewExceeded(null, Nine, Threshold).ShouldBeNull();
    }

    [Fact]
    public void The_skew_is_the_device_minus_the_trusted_time_in_whole_seconds()
    {
        var offset = Offset.FromHours(-6);

        SyncDetectors.ClockSkewSeconds((Nine + Duration.FromMilliseconds(1_800_900)).WithOffset(offset), Nine).ShouldBe(1800);
        SyncDetectors.ClockSkewSeconds((Nine - Duration.FromMilliseconds(90_500)).WithOffset(offset), Nine).ShouldBe(-90);
        SyncDetectors.ClockSkewSeconds(null, Nine).ShouldBeNull();
    }

    [Fact]
    public void A_device_clock_out_of_the_range_of_an_int_saturates_the_skew_and_is_still_a_skew()
    {
        // About −4.0e9 and +5.4e9 seconds from 2026: an int would wrap them into a false skew (06 ENT-Punch ClockSkewSeconds is an int).
        var reset = Instant.FromUtc(1900, 1, 1, 0, 0).WithOffset(Offset.Zero);
        var future = Instant.FromUtc(2200, 1, 1, 0, 0).WithOffset(Offset.FromHours(-6));

        SyncDetectors.ClockSkewSeconds(reset, Nine).ShouldBe(-int.MaxValue);
        SyncDetectors.ClockSkewSeconds(future, Nine).ShouldBe(int.MaxValue);
        SyncDetectors.ClockSkewExceeded(reset, Nine, Threshold).ShouldNotBeNull();
        SyncDetectors.ClockSkewExceeded(future, Nine, Threshold).ShouldNotBeNull();
    }
}
