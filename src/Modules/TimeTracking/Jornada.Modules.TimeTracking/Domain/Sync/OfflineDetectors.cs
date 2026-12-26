using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// Where the <c>deviceSeq</c> of an envelope stands against the highest the server observed for the device (05 §6.2, 06 ENT-EmployeeDevice
/// <c>LastDeviceSeq</c>). The counter is no key of idempotency nor a condition to accept the punch: no verdict discards it (D18).
/// </summary>
internal enum DeviceSeqVerdict
{
    /// <summary>
    /// The envelope has no <c>deviceSeq</c>, which the schema of 07 allows: nothing to compare, no signal, and the highest observed stays as it was. Not the
    /// same as 0 (recommended answer to question 5 of the note, pending its formalization by the owner).
    /// </summary>
    Absent,

    /// <summary>
    /// The server saw no sequence of the device before. <c>SUPUESTO:</c> no signal: 05 §6.2 does not fix the first value of the counter, so there is nothing
    /// to measure a gap from.
    /// </summary>
    First,

    /// <summary>The next one after the highest observed.</summary>
    Next,

    /// <summary>Beyond the next one: sequences are missing in between (05 §6.2, 06 §3.6.1, 07 §4.6: <c>SequenceGap</c>).</summary>
    Gap,

    /// <summary>
    /// At or below the highest observed, and no other punch carried it: it arrives late. <c>SequenceGap</c> (<c>Low</c>), as 08 F08 counts "<c>seq</c> fuera
    /// de orden" (recommended answer to question 4 of the note, pending its formalization in 06 §3.6.1 and 07 §4.6, which give the signal only to a gap). A
    /// delay is no fraud: it changes neither the time nor the order of the workday (RN-021), and it does not lower the highest observed.
    /// </summary>
    Behind,

    /// <summary>Another <c>clientPunchId</c> already carried it on the device (10 BLK-F1-013, 08 F08): <c>SequenceGap</c> and a security event.</summary>
    Repeat,
}

/// <summary>The check of a <c>deviceSeq</c>.</summary>
/// <param name="Verdict">Where it stands.</param>
/// <param name="Missing">How many sequences a <see cref="DeviceSeqVerdict.Gap"/> skipped; 0 for the other verdicts.</param>
/// <param name="LastDeviceSeq">
/// What the caller stores in 06 ENT-EmployeeDevice <c>LastDeviceSeq</c>: the highest sequence observed, this one included. Never lowered by a late one,
/// unchanged by an absent one, and null while the server observed none.
/// </param>
internal readonly record struct DeviceSeqCheck(DeviceSeqVerdict Verdict, long Missing, long? LastDeviceSeq)
{
    /// <summary>
    /// <c>SequenceGap</c> (<c>Low</c>, 06 §3.6.1), one per fact, for a gap, a late sequence or a repeat; null for the first, the next and an absent one. The
    /// verdict still tells the three apart.
    /// </summary>
    public RiskSignal? Signal =>
        Verdict is DeviceSeqVerdict.Gap or DeviceSeqVerdict.Behind or DeviceSeqVerdict.Repeat ? RiskSignals.Of(RiskSignalCode.SequenceGap) : null;

    /// <summary>Whether the caller raises a security event (10 BLK-F1-013: "repetido con otro <c>clientPunchId</c> → [...] evento de seguridad").</summary>
    public bool RaisesSecurityEvent => Verdict == DeviceSeqVerdict.Repeat;
}

/// <summary>
/// The detectors of an offline capture that need no evaluator (05 §7.1 step 6; 06 §3.6.1, <c>Sync</c>). Pure: the caller gives what the server knows of the
/// device and the values of the policies. None of their signals discards a punch: past its window or with a gap it is still recorded (D18, D25).
/// </summary>
internal static class OfflineDetectors
{
    /// <summary>The largest <c>deviceSeq</c> of 07 (<c>maximum: 9007199254740991</c>, 2^53 − 1); the smallest is 0.</summary>
    public const long MaxDeviceSeq = 9_007_199_254_740_991;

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

    /// <summary>The <c>deviceSeq</c> of an envelope against the highest one observed for the device.</summary>
    /// <param name="lastSeen">06 ENT-EmployeeDevice <c>LastDeviceSeq</c>, the highest observed (0 to 2^53 − 1); null when the server observed none.</param>
    /// <param name="deviceSeq">The <c>deviceSeq</c> of the envelope (07: 0 to 2^53 − 1); null when the envelope has none.</param>
    /// <param name="usedByAnotherPunch">
    /// Whether a punch of the device with another <c>clientPunchId</c> already carries this sequence, at or below the highest observed. Always false without
    /// a sequence.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A sequence is outside 0 to 2^53 − 1 (the envelope rejects it before, 13b).</exception>
    /// <exception cref="ArgumentException">No sequence, yet another punch is said to carry it.</exception>
    public static DeviceSeqCheck DeviceSequence(long? lastSeen, long? deviceSeq, bool usedByAnotherPunch)
    {
        if (lastSeen is { } seen)
        {
            ThrowIfOutsideTheDomain(seen, nameof(lastSeen));
        }

        if (deviceSeq is not { } seq)
        {
            return usedByAnotherPunch
                ? throw new ArgumentException("An envelope without a deviceSeq cannot repeat one.", nameof(usedByAnotherPunch))
                : new(DeviceSeqVerdict.Absent, 0, lastSeen);
        }

        ThrowIfOutsideTheDomain(seq, nameof(deviceSeq));
        var highest = lastSeen is { } previous ? Math.Max(previous, seq) : seq;
        if (usedByAnotherPunch)
        {
            return new(DeviceSeqVerdict.Repeat, 0, highest);
        }

        if (lastSeen is not { } last)
        {
            return new(DeviceSeqVerdict.First, 0, highest);
        }

        // Both are inside 0 to 2^53 − 1, so the difference cannot overflow.
        return (seq - last) switch
        {
            <= 0 => new(DeviceSeqVerdict.Behind, 0, highest),
            1 => new(DeviceSeqVerdict.Next, 0, highest),
            var ahead => new(DeviceSeqVerdict.Gap, ahead - 1, highest),
        };
    }

    private static void ThrowIfOutsideTheDomain(long sequence, string paramName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence, paramName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, MaxDeviceSeq, paramName);
    }
}
