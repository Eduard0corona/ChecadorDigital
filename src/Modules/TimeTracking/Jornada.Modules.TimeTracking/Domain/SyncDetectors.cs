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
    /// <c>NearDuplicate</c> (RN-023, P-4): a punch of the same type as the last one, at most <paramref name="window"/> apart from it either way ("≤ 60 s de
    /// diferencia"). Either way, because two taps sent at once may be saved in another order than their receipt: the one saved second still carries the
    /// signal. Both are kept; the second carries it, and RN-022 leaves it out of sequence. A different type, or a gap longer than the window, is no duplicate.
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
        return (gap < Duration.Zero ? -gap : gap) <= window ? RiskSignals.Of(RiskSignalCode.NearDuplicate) : null;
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
        SkewSeconds(deviceWallClock, trustedAt) is { } skew && Math.Abs(skew) > threshold.TotalSeconds
            ? RiskSignals.ClockSkewExceeded(offline: false)
            : null;

    /// <summary>
    /// <c>AnonymizerIp</c> (RF-VER-009 CA2, RN-142, F12): the address of the client is in the local base of the networks of cloud, hosting, VPN and relay
    /// providers, and the rule of the day asked for <c>WebIp</c> and the address did not pass it. <c>SUPUESTO:</c> only then, as RF-VER-009 CA2 says ("una IP
    /// fuera del rango [...] si la IP es de un anonimizador se agrega la señal"): an address in an allowed range is one the organization chose, its VPN
    /// included (F12: "excluir de la lista permitida las salidas de VPN corporativa, salvo decisión explícita"), and a rule without <c>WebIp</c> does not
    /// restrict the network. Without an address the method is <c>Indeterminate</c> and there is nothing to look up.
    /// </summary>
    /// <param name="anonymizer">Whether the address is in the base (<c>PunchNetwork.IsAnonymizer</c>).</param>
    /// <param name="ipCheck">The check of <c>WebIp</c>; null when the rule did not ask for it.</param>
    public static RiskSignal? AnonymizerIp(bool anonymizer, IpCheck? ipCheck) =>
        anonymizer && ipCheck is { Result: IpCheckResult.IpNotAllowed } ? RiskSignals.Of(RiskSignalCode.AnonymizerIp) : null;

    /// <summary>
    /// 06 ENT-Punch <c>ClockSkewSeconds</c> (an <c>int</c> column): <c>DeviceWallClockUtc − TrustedTimestamp</c> in whole seconds (positive when the device is
    /// ahead), truncated toward zero; null without the clock of the device. The clock of the device is not ours: one set before about 1958 or after about 2094
    /// does not fit an <c>int</c>, so the skew saturates at ±<see cref="int.MaxValue"/> (symmetric, so it can be negated) instead of wrapping into a false small
    /// skew or throwing and losing the punch (D18). The clock itself is kept as it came (<c>DeviceWallClock</c>, NRM-004).
    /// </summary>
    public static int? ClockSkewSeconds(OffsetDateTime? deviceWallClock, Instant trustedAt) =>
        SkewSeconds(deviceWallClock, trustedAt) is { } skew ? (int)Math.Clamp(skew, -int.MaxValue, int.MaxValue) : null;

    // Any two instants of NodaTime are less than 2^40 seconds apart, so the difference always fits a long.
    private static long? SkewSeconds(OffsetDateTime? deviceWallClock, Instant trustedAt) =>
        deviceWallClock is { } clock ? (long)(clock.ToInstant() - trustedAt).TotalSeconds : null;
}
