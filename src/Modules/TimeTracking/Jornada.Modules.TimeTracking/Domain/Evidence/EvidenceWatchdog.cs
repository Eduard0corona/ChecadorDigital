using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// The predicates of <c>EvidenceWatchdogJob</c> (05 §7.1 step 9, §9.2): <c>EvidenceNotReceived</c> (Medium, asynchronous; RN-143, D35, 06 §3.6.1) when the
/// photo a rule required has not arrived within the offline window plus 7 days (TST-082), and whether a photo that did arrive came late. The window is
/// <c>Verification.offline_max_window_hours</c> (03 §12.3, 72 by default, 168 at most) of the policy frozen with the punch, passed in.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (recommendation applied, pending formalization; block note): the count starts at the capture, which is the <c>TrustedOccurredAtUtc</c> of
/// the punch (never the declared time nor the reception), with the window of the historical policy of the punch, online and offline alike. The photo has not
/// arrived while the evidence waits (<c>AwaitingUpload</c>) and also after a photo that is not the signed one (<c>HashMismatch</c>): the required photo is
/// still missing. Due is strictly after the deadline; equality is still on time.
/// </remarks>
internal static class EvidenceWatchdog
{
    /// <summary>The 7 days the photo has after the offline window (RN-143, 06 <c>RetainUntilUtc</c>, 07 retries).</summary>
    public static readonly Duration Grace = Duration.FromDays(7);

    private static readonly Duration MinWindow = Duration.FromHours(1);
    private static readonly Duration MaxWindow = Duration.FromHours(168);

    /// <summary>The last instant at which the photo is still on time: capture + window + 7 days.</summary>
    /// <param name="capturedAt">The <c>TrustedOccurredAtUtc</c> of the punch.</param>
    /// <param name="offlineWindow">The offline window of the policy frozen with the punch.</param>
    public static Instant DueAt(Instant capturedAt, Duration offlineWindow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(offlineWindow, MinWindow);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offlineWindow, MaxWindow);
        return capturedAt + offlineWindow + Grace;
    }

    /// <summary><c>EvidenceNotReceived</c> when it is due at <paramref name="now"/>; null otherwise.</summary>
    /// <param name="selfieRequired">Whether the rule of the punch required the photo (a photo that was only optional is never chased).</param>
    /// <param name="status">The status of the evidence.</param>
    /// <param name="capturedAt">The <c>TrustedOccurredAtUtc</c> of the punch.</param>
    /// <param name="offlineWindow">The offline window of the policy frozen with the punch.</param>
    /// <param name="now">The job's time.</param>
    public static RiskSignal? NotReceived(bool selfieRequired, EvidenceStatus status, Instant capturedAt, Duration offlineWindow, Instant now) =>
        selfieRequired && status is (EvidenceStatus.AwaitingUpload or EvidenceStatus.HashMismatch) && now > DueAt(capturedAt, offlineWindow)
            ? RiskSignals.Of(RiskSignalCode.EvidenceNotReceived)
            : null;

    /// <summary>
    /// Whether a photo stored at <paramref name="uploadedAt"/> (the durable <c>UploadedAtUtc</c>) arrived after <see cref="DueAt"/>: strictly after, equality is
    /// on time. A late photo is stored but never passes as on time: the incidence is recorded once whether the job or the upload sees it first (23e).
    /// </summary>
    /// <param name="uploadedAt">The durable <c>UploadedAtUtc</c> of the photo.</param>
    /// <param name="capturedAt">The <c>TrustedOccurredAtUtc</c> of the punch.</param>
    /// <param name="offlineWindow">The offline window of the policy frozen with the punch.</param>
    public static bool ArrivedLate(Instant uploadedAt, Instant capturedAt, Duration offlineWindow) => uploadedAt > DueAt(capturedAt, offlineWindow);
}
