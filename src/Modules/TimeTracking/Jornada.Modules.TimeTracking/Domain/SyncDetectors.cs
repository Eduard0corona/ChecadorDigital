using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>The last punch of a worker as the detectors read it (06 ENT-EmployeePunchState: <c>LastPunchType</c>, <c>LastTrustedOccurredAtUtc</c>).</summary>
/// <param name="Type">Its type.</param>
/// <param name="TrustedAt">Its trusted time (RN-007).</param>
internal readonly record struct LastPunch(PunchType Type, Instant TrustedAt);

/// <summary>
/// The detectors of the punch path that need no evaluator (05 §7.1 step 4; 06 §3.6.1, <c>Sync</c>), for an online punch. Pure: the caller gives the last punch,
/// the state of the workday and the values of the policies of the worker. Each one returns its signal, or null when it does not apply.
/// </summary>
internal static class SyncDetectors
{
    /// <summary>
    /// <c>NearDuplicate</c> (RN-023, P-4): a punch of the same type as the last one, at most <paramref name="window"/> after it. Both are kept; the second
    /// carries the signal, and RN-022 leaves it out of sequence. A different type, or a gap longer than the window, is no duplicate.
    /// </summary>
    /// <param name="last">The last punch of the worker; null when it is the first.</param>
    /// <param name="type">The type of the new punch.</param>
    /// <param name="trustedAt">The trusted time of the new punch.</param>
    /// <param name="window"><c>P.Attendance.duplicate_window_seconds</c> (60 by default; 0 to 60).</param>
    public static RiskSignal? NearDuplicate(LastPunch? last, PunchType type, Instant trustedAt, Duration window)
    {
        if (last is not { } previous || previous.Type != type)
        {
            return null;
        }

        var gap = trustedAt - previous.TrustedAt;
        return gap >= Duration.Zero && gap <= window ? RiskSignals.Of(RiskSignalCode.NearDuplicate) : null;
    }

    /// <summary><c>OutOfSequence</c> (RF-MAR-004, RN-022): only a punch the sequence leaves out; an exit with no entry is <c>MissingPunch</c> in the calculation, not a signal.</summary>
    public static RiskSignal? OutOfSequence(SequenceVerdict verdict) =>
        verdict == SequenceVerdict.OutOfSequence ? RiskSignals.Of(RiskSignalCode.OutOfSequence) : null;

    /// <summary>
    /// <c>ClockSkewExceeded</c> online (RN-008): the clock of the device differs from the trusted time by more than the threshold, either way. <c>Info</c>, because
    /// the official time of an online punch is the server's. Without the clock of the device, no signal.
    /// </summary>
    /// <param name="deviceWallClock">The clock of the device, kept with its offset (NRM-004); null when the request has none.</param>
    /// <param name="trustedAt">The trusted time: the receipt by the server.</param>
    /// <param name="threshold"><c>P.Verification.clock_skew_threshold_seconds</c> (300 by default).</param>
    public static RiskSignal? ClockSkewExceeded(OffsetDateTime? deviceWallClock, Instant trustedAt, Duration threshold) =>
        ClockSkewSeconds(deviceWallClock, trustedAt) is { } skew && Math.Abs(skew) > threshold.TotalSeconds
            ? RiskSignals.ClockSkewExceeded(offline: false)
            : null;

    /// <summary>
    /// 06 ENT-Punch <c>ClockSkewSeconds</c>: <c>DeviceWallClockUtc − TrustedTimestamp</c> in whole seconds (positive when the device is ahead), truncated
    /// toward zero; null without the clock of the device.
    /// </summary>
    public static long? ClockSkewSeconds(OffsetDateTime? deviceWallClock, Instant trustedAt) =>
        deviceWallClock is { } clock ? (long)(clock.ToInstant() - trustedAt).TotalSeconds : null;
}
