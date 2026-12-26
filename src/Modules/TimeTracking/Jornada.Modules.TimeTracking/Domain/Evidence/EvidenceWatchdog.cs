using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// The predicate of <c>EvidenceWatchdogJob</c> (05 §7.1 step 9, §9.2): <c>EvidenceNotReceived</c> (Medium, asynchronous; RN-143, D35, 06 §3.6.1) when the photo
/// a rule required has not arrived within the offline window plus 7 days (TST-082). The window is <c>Verification.offline_max_window_hours</c> of the policy
/// (03 §12.3, 72 by default, 168 at most), passed in.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the count starts at <c>CapturedAtUtc</c>, the trusted time of the punch, and is the same online and offline (a photo that is not sent while
/// online has the same retries). The photo has not arrived while the evidence waits (<c>AwaitingUpload</c>) and also after a photo that is not the signed one
/// (<c>HashMismatch</c>): the required photo is still missing. Due is strictly after the deadline.
/// </remarks>
internal static class EvidenceWatchdog
{
    /// <summary>The 7 days the photo has after the offline window (RN-143, 06 <c>RetainUntilUtc</c>, 07 retries).</summary>
    public static readonly Duration Grace = Duration.FromDays(7);

    private static readonly Duration MinWindow = Duration.FromHours(1);
    private static readonly Duration MaxWindow = Duration.FromHours(168);

    /// <summary>The last instant at which the photo is still on time: <c>CapturedAtUtc</c> + window + 7 days.</summary>
    public static Instant DueAt(Instant capturedAt, Duration offlineWindow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(offlineWindow, MinWindow);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offlineWindow, MaxWindow);
        return capturedAt + offlineWindow + Grace;
    }

    /// <summary><c>EvidenceNotReceived</c> when it is due at <paramref name="now"/>; null otherwise.</summary>
    /// <param name="selfieRequired">Whether the rule of the punch required the photo (a photo that was only optional is never chased).</param>
    /// <param name="status">The status of the evidence.</param>
    /// <param name="capturedAt">The trusted time of the punch.</param>
    /// <param name="offlineWindow">The policy's offline window.</param>
    /// <param name="now">The job's time.</param>
    public static RiskSignal? NotReceived(bool selfieRequired, EvidenceStatus status, Instant capturedAt, Duration offlineWindow, Instant now) =>
        selfieRequired && status is (EvidenceStatus.AwaitingUpload or EvidenceStatus.HashMismatch) && now > DueAt(capturedAt, offlineWindow)
            ? RiskSignals.Of(RiskSignalCode.EvidenceNotReceived)
            : null;
}
