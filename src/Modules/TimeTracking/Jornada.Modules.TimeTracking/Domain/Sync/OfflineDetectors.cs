using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>Where the <c>deviceSeq</c> of an envelope stands against what the server saw (05 §6.2, 06 ENT-EmployeeDevice <c>LastDeviceSeq</c>).</summary>
internal enum DeviceSeqVerdict
{
    /// <summary>
    /// The server saw no sequence of the device before. <c>SUPUESTO:</c> no signal: 05 §6.2 does not fix the first value of the counter, so there is nothing
    /// to measure a gap from.
    /// </summary>
    First,

    /// <summary>The next one after the last seen.</summary>
    Next,

    /// <summary>Beyond the next one: sequences are missing in between (05 §6.2, 06 §3.6.1, 07 §4.6: <c>SequenceGap</c>).</summary>
    Gap,

    /// <summary>Another <c>clientPunchId</c> already carried it on the device (10 BLK-F1-013, 08 F08): <c>SequenceGap</c> and a security event.</summary>
    Repeat,

    /// <summary>
    /// At or below the last seen, and no other punch carried it: it arrives out of order. <c>PREGUNTA ABIERTA:</c> 08 F08 counts "<c>seq</c> fuera de orden"
    /// with <c>SequenceGap</c>, while 05 §6.2, 06 and 07 §4.6 give the signal only for a gap. Either way changes the score of the punch, so this core decides
    /// nothing: it carries no signal here, and the composition (13c) must not take this verdict as signal-free until the owner answers.
    /// </summary>
    Behind,
}

/// <summary>The check of a <c>deviceSeq</c>.</summary>
/// <param name="Verdict">Where it stands.</param>
/// <param name="Missing">How many sequences a <see cref="DeviceSeqVerdict.Gap"/> skipped; 0 for the other verdicts.</param>
internal readonly record struct DeviceSeqCheck(DeviceSeqVerdict Verdict, long Missing)
{
    /// <summary><c>SequenceGap</c> (<c>Low</c>, 06 §3.6.1) for a gap or a repeat; null otherwise.</summary>
    public RiskSignal? Signal => Verdict is DeviceSeqVerdict.Gap or DeviceSeqVerdict.Repeat ? RiskSignals.Of(RiskSignalCode.SequenceGap) : null;

    /// <summary>Whether the caller raises a security event (10 BLK-F1-013: "repetido con otro <c>clientPunchId</c> → [...] evento de seguridad").</summary>
    public bool RaisesSecurityEvent => Verdict == DeviceSeqVerdict.Repeat;
}

/// <summary>
/// The detectors of an offline capture that need no evaluator (05 §7.1 step 6; 06 §3.6.1, <c>Sync</c>). Pure: the caller gives what the server knows of the
/// device and the values of the policies. None of their signals discards a punch: past its window or with a gap it is still recorded (D18, D25).
/// </summary>
internal static class OfflineDetectors
{
    /// <summary>
    /// <c>OfflineDelayExceeded</c> (RN-008, D25): the delay is longer than the window, on the exact durations at whole milliseconds; a delay equal to the
    /// window gives no signal. <c>Medium</c>, so the punch is recorded "en revisión" (RN-144), never discarded.
    /// </summary>
    /// <param name="syncDelay">
    /// RN-001 <c>SyncDelaySeconds</c>, exact, as <c>TrustedTimeResult.SyncDelay</c> gives it (not the truncated <c>SyncDelaySeconds</c>: 72 h and 1 ms
    /// pass a window of 72 h).
    /// </param>
    /// <param name="window">
    /// The offline window of the device: <c>P.Verification.offline_max_window_hours</c> (72 h by default, 1 to 168) for a hardware key, or the one of a
    /// software key (24 h, <c>WeakKeyStorage</c>), as BLK-F1-011 computes it.
    /// </param>
    public static RiskSignal? OfflineDelayExceeded(Duration syncDelay, Duration window) =>
        syncDelay > window ? RiskSignals.Of(RiskSignalCode.OfflineDelayExceeded) : null;

    /// <summary>The <c>deviceSeq</c> of an envelope against the last one seen for the device.</summary>
    /// <param name="lastSeen">06 ENT-EmployeeDevice <c>LastDeviceSeq</c>; null when the server saw none.</param>
    /// <param name="deviceSeq">The <c>deviceSeq</c> of the envelope (07: 0 to 2^53 − 1).</param>
    /// <param name="usedByAnotherPunch">Whether a punch of the device with another <c>clientPunchId</c> already carries this sequence.</param>
    public static DeviceSeqCheck DeviceSequence(long? lastSeen, long deviceSeq, bool usedByAnotherPunch)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deviceSeq);
        if (usedByAnotherPunch)
        {
            return new(DeviceSeqVerdict.Repeat, 0);
        }

        if (lastSeen is not { } last)
        {
            return new(DeviceSeqVerdict.First, 0);
        }

        // Both are never negative, so the difference cannot overflow.
        ArgumentOutOfRangeException.ThrowIfNegative(last, nameof(lastSeen));
        return (deviceSeq - last) switch
        {
            <= 0 => new(DeviceSeqVerdict.Behind, 0),
            1 => new(DeviceSeqVerdict.Next, 0),
            var ahead => new(DeviceSeqVerdict.Gap, ahead - 1),
        };
    }
}
