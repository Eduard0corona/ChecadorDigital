using System.Diagnostics;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Time;

/// <summary>Where the trusted time of a punch comes from (06 ENT-Punch <c>TrustedTimeSource</c>, RN-007), in the order of 06.</summary>
internal enum TrustedTimeSource
{
    /// <summary>Online: the receipt by the server, the only instant the server observes.</summary>
    ServerReceipt,

    /// <summary>Offline with a usable anchor: the instant the server sealed for the device plus its monotonic counter since then.</summary>
    MonotonicEstimate,

    /// <summary>Offline without a usable anchor: the clock of the device minus the offset the server last measured for it (<c>LastClockOffsetMs</c>).</summary>
    DeviceClockCorrected,

    /// <summary>Offline without a usable anchor nor a measured offset: the clock of the device as it came.</summary>
    Unverifiable,
}

/// <summary>
/// What the trusted time is worth as evidence (06 ENT-Punch <c>TimeEvidenceStatus</c>, RN-007), in the order of 06. Only <c>ServerObserved</c> is a time the
/// server observed; the other two are estimates, shown as "estimada" and never presented as certified.
/// </summary>
internal enum TimeEvidenceStatus
{
    /// <summary>Online: the receipt observed by the server.</summary>
    ServerObserved,

    /// <summary>Offline with <see cref="TrustedTimeCalculator.HasUsableAnchor"/>: computable from an authenticated anchor, still an estimate.</summary>
    AnchoredEstimate,

    /// <summary>Offline without <see cref="TrustedTimeCalculator.HasUsableAnchor"/>: nothing bounds it from below.</summary>
    UnanchoredEstimate,
}

/// <summary>
/// The condition of <see cref="TrustedTimeCalculator.HasUsableAnchor"/> that failed first (RN-007 (2), 06 ENT-Punch <c>TimeUncertaintyReason</c>): the six
/// words of 06 in the order RN-007 evaluates them, then <see cref="AnchorDataMissing"/>, which is evaluated between them.
/// </summary>
internal enum AnchorFailure
{
    /// <summary>The envelope has no <c>lastSync</c>, or its <c>timeToken</c> is null.</summary>
    TokenMissing,

    /// <summary>The <c>timeToken</c> does not verify: forged, of another device, or over another <c>serverInstant</c>.</summary>
    TokenInvalid,

    /// <summary>The <c>bootId</c> of the capture is not the one of the anchor.</summary>
    Reboot,

    /// <summary>The monotonic counter of the capture is below the one of the anchor.</summary>
    MonotonicRegression,

    /// <summary>The counter ran more than <c>Verification.max_anchor_age</c> since the anchor.</summary>
    AnchorExpired,

    /// <summary>The anchor is later than the receipt by the server.</summary>
    AnchorAfterReceipt,

    /// <summary>
    /// The capture has no <c>bootId</c> or no <c>monotonicNs</c> (07 <c>EnvelopeTime</c> lets it omit them; <c>LastSync</c> requires both), so the boot or
    /// the counter cannot be compared with the anchor: it is neither a <see cref="Reboot"/> nor a <see cref="MonotonicRegression"/>. Each absence is checked
    /// where its value is read: no <c>bootId</c> after <see cref="TokenInvalid"/> and before <see cref="Reboot"/>; no counter after <see cref="Reboot"/> and
    /// before <see cref="MonotonicRegression"/> (recommended answer to question 3 of the note, pending its formalization by the owner).
    /// <c>SUPUESTO:</c> it is not a word of 06 <c>TimeUncertaintyReason</c> yet, so 13d cannot persist it until the docs PR adds it; it is last so the six
    /// words of 06 keep their order.
    /// </summary>
    AnchorDataMissing,
}

/// <summary>
/// Which data of the anchor an offline capture lacked (07 <c>EnvelopeTime</c>: <c>bootId</c> and <c>monotonicNs</c> may be null): only their absence, never
/// a value of the device. The detail of <see cref="AnchorFailure.AnchorDataMissing"/>.
/// </summary>
[Flags]
internal enum AnchorDataFields
{
    /// <summary>Nothing lacked, or the reason is not <see cref="AnchorFailure.AnchorDataMissing"/>.</summary>
    None = 0,

    /// <summary>The capture has no <c>bootId</c>.</summary>
    BootId = 1,

    /// <summary>The capture has no <c>monotonicNs</c>.</summary>
    MonotonicNs = 2,
}

/// <summary>
/// The verdict on the <c>timeToken</c> of <c>lastSync</c> (07 §4.7: <c>base64url(HMAC-SHA256(K_time, deviceId ‖ serverInstant))</c>). The caller checks the
/// seal with the key of the platform (a later part of BLK-F1-013) and passes only the verdict; this core holds no key.
/// </summary>
internal enum TimeTokenVerdict
{
    /// <summary>The <c>timeToken</c> is null.</summary>
    Missing,

    /// <summary>The seal does not verify for this <c>deviceId</c> and this <c>serverInstant</c>.</summary>
    Invalid,

    /// <summary>The seal verifies for this <c>deviceId</c> and this <c>serverInstant</c>.</summary>
    Valid,
}

/// <summary>The <c>lastSync</c> block of the envelope (05 §6.2, 07 <c>LastSync</c>), as the device claims it, with the verdict on its seal.</summary>
/// <param name="ServerInstant">The instant of the server the device copied from <c>GET /time</c>.</param>
/// <param name="MonotonicNs">The monotonic counter of the device at that instant (07: up to 20 digits, beyond a <see cref="ulong"/>).</param>
/// <param name="BootId">The boot of the device at that instant.</param>
/// <param name="Token">The verdict on its <c>timeToken</c>.</param>
internal sealed record LastSyncClaim(Instant ServerInstant, Int128 MonotonicNs, string BootId, TimeTokenVerdict Token);

/// <summary>What RN-007 reads to compute the trusted time of a capture. It never carries <c>ClaimedTimeJcs</c>, kept before and apart (D50).</summary>
/// <param name="CapturedOffline">Whether the capture was made without a connection (RN-001).</param>
/// <param name="DeviceWallClock">The clock of the device with its offset (07 <c>EnvelopeTime.deviceWallClock</c>, required), kept as it came (NRM-004).</param>
/// <param name="MonotonicNs">The monotonic counter of the device at the capture; null when the envelope has none.</param>
/// <param name="BootId">The boot of the device at the capture; null when the envelope has none.</param>
/// <param name="LastSync">The anchor the device claims; null when the envelope has none.</param>
/// <param name="LastClockOffsetMs">
/// 06 ENT-EmployeeDevice <c>LastClockOffsetMs</c>: the clock of the device minus the server, measured by the server in an authenticated <c>GET /time</c> or an
/// online batch and never taken from an offline envelope; null when it was never measured.
/// </param>
/// <param name="ServerReceivedAt">
/// The receipt by the server (<c>ServerReceivedAt</c>), taken once per batch at whole milliseconds: the precision of 06 <c>ReceivedAtUtc</c>
/// (<c>datetime2(3)</c>) and of 07 <c>Instant</c>. The caller truncates it once, on entry; the core refuses one with a finer part.
/// </param>
internal sealed record TrustedTimeInput(
    bool CapturedOffline,
    OffsetDateTime DeviceWallClock,
    Int128? MonotonicNs,
    string? BootId,
    LastSyncClaim? LastSync,
    int? LastClockOffsetMs,
    Instant ServerReceivedAt);

/// <summary>
/// The window to judge the plausibility of an estimate (RN-007 <c>timeBound</c>), never a claim that the event happened inside it. <c>NotAfter</c> is always
/// the receipt, the only thing the server observes; <c>NotBefore</c> is the receipt online, the anchor the server sealed only with
/// <see cref="TrustedTimeCalculator.HasUsableAnchor"/>, and null otherwise.
/// </summary>
/// <remarks>
/// A later part of BLK-F1-013 tells by it a capture the server proves was outside the binding of the device (a bound it observed or sealed, such as
/// <c>NotAfter</c> before <c>BoundAtUtc</c>) from one whose estimate alone falls before it (question 10 of BLK-F1-011): the bounds are the server's, the
/// trusted time of an offline capture is not.
/// </remarks>
/// <param name="NotBefore">The lower bound, or null when nothing the server sealed bounds the capture from below.</param>
/// <param name="NotAfter">The receipt.</param>
internal readonly record struct TrustedTimeBound(Instant? NotBefore, Instant NotAfter);

/// <summary>
/// The trusted time of a capture (RN-007) and what RN-001 and RN-008 derive from it, at whole milliseconds: the precision the instants are persisted with
/// (06 <c>datetime2(3)</c> and <c>datetimeoffset(3)</c>, 07 <c>Instant</c>).
/// </summary>
/// <param name="TrustedAt">The official time (<c>TrustedTimestamp</c>), at whole milliseconds and at most the receipt.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="Status">What it is worth as evidence.</param>
/// <param name="Bound">The window to judge it.</param>
/// <param name="AnchorFailure">The first condition of <see cref="TrustedTimeCalculator.HasUsableAnchor"/> that failed; null online or when it holds.</param>
/// <param name="MissingAnchorData">
/// With <c>AnchorDataMissing</c>, which of <c>bootId</c> and <c>monotonicNs</c> the capture lacked (both when both did); <c>None</c> with any other reason.
/// </param>
/// <param name="ClampedToReceipt">Whether the estimate passed the receipt and was cut to it (RN-007 (3)).</param>
/// <param name="ClockSkew">
/// RN-001 <c>ClockSkewSeconds</c>, exact: the clock of the device, floored to whole milliseconds, minus <paramref name="TrustedAt"/>; positive when the
/// device is ahead. RN-008 compares this duration with the threshold.
/// </param>
/// <param name="SyncDelay">
/// RN-001 <c>SyncDelaySeconds</c>, exact: the receipt minus <paramref name="TrustedAt"/>; never negative, zero online. RN-008 compares this duration with the
/// offline window (<c>OfflineDetectors.OfflineDelayExceeded</c>).
/// </param>
/// <param name="Signals">
/// The signals of the time (RN-007, RN-008), each code once: <c>TimeUnverifiable</c> offline without a usable anchor; <c>ClockSkewExceeded</c> when the
/// estimate was clamped or <paramref name="ClockSkew"/> passes the threshold (<c>Medium</c> offline, <c>Info</c> online).
/// </param>
internal sealed record TrustedTimeResult(
    Instant TrustedAt,
    TrustedTimeSource Source,
    TimeEvidenceStatus Status,
    TrustedTimeBound Bound,
    AnchorFailure? AnchorFailure,
    AnchorDataFields MissingAnchorData,
    bool ClampedToReceipt,
    Duration ClockSkew,
    Duration SyncDelay,
    IReadOnlyList<RiskSignal> Signals)
{
    /// <summary>06 <c>TimeUncertaintyReason</c> when nothing applies.</summary>
    public const string NoUncertainty = "None";

    /// <summary>The marker RN-007 (3) adds when the estimate was cut to the receipt.</summary>
    public const string Clamped = "ClampedToReceipt";

    /// <summary>07 <c>isEstimated</c>: true unless the server observed the time itself.</summary>
    public bool IsEstimated => Status != TimeEvidenceStatus.ServerObserved;

    /// <summary>
    /// 06 ENT-Punch <c>ClockSkewSeconds</c> (an <c>int</c> column): <see cref="ClockSkew"/> in whole seconds, truncated toward zero and saturated at
    /// ±<see cref="int.MaxValue"/>. Informative: RN-008 compares the exact <see cref="ClockSkew"/>, so 300.5 s here reads 300 and still passes 300.
    /// </summary>
    public int ClockSkewSeconds => WholeSeconds(ClockSkew);

    /// <summary>
    /// 06 ENT-Punch <c>SyncDelaySeconds</c> (an <c>int</c> column): <see cref="SyncDelay"/> in whole seconds, truncated toward zero and saturated at
    /// <see cref="int.MaxValue"/> (a clock of the device decades behind); never negative. Informative, like <see cref="ClockSkewSeconds"/>.
    /// </summary>
    public int SyncDelaySeconds => WholeSeconds(SyncDelay);

    /// <summary>
    /// 06 ENT-Punch <c>TimeUncertaintyReason</c>: the first failed condition, then <c>ClampedToReceipt</c> when the estimate was cut, separated by a comma;
    /// <c>None</c> when neither applies. <c>SUPUESTO:</c> 06 says "lista separada por comas" without a space; this writes none. <c>AnchorDataMissing</c> is
    /// not a word of 06 yet: 13d persists it only once the docs PR adds it.
    /// </summary>
    public string UncertaintyReason => (AnchorFailure, ClampedToReceipt) switch
    {
        (null, false) => NoUncertainty,
        (null, true) => Clamped,
        ({ } failure, false) => failure.ToString(),
        ({ } failure, true) => $"{failure},{Clamped}",
    };

    // Integer division of Int128 truncates toward zero; the bounds are symmetric so a skew can be negated. No floating point.
    private static int WholeSeconds(Duration duration) =>
        (int)Int128.Clamp(duration.ToInt128Nanoseconds() / NodaConstants.NanosecondsPerSecond, -int.MaxValue, int.MaxValue);
}

/// <summary>
/// RN-007, implemented from its pseudocode and its decision table (the source of truth for TST-056 and TST-096): the official time of a capture and its
/// evidence. Pure: the verdict on the <c>timeToken</c>, the offset measured by the server, the receipt and every value of the policies come as arguments.
/// It never reads nor changes what the device claimed (D50): <c>ClaimedTimeJcs</c> is kept before, and the clock of the device stays as it came (NRM-004).
/// </summary>
/// <remarks>
/// It works at whole milliseconds, the precision the instants are persisted with (06 <c>datetime2(3)</c> and <c>datetimeoffset(3)</c>, 07 <c>Instant</c>):
/// the receipt comes so, and the estimate and the clock of the device are floored toward the past before anything is compared. The thresholds of RN-008
/// are then compared on the exact durations, with a strict <c>&gt;</c>: equality gives no signal (recommended answer to question 1 of the note, pending
/// its formalization by the owner).
/// </remarks>
internal static class TrustedTimeCalculator
{
    /// <summary>
    /// <c>Verification.max_anchor_age</c>: 14 days (05 §6.6, 07 §4.8), a constant of the platform, not a policy of the tenant (recommended answer to
    /// question 2 of the note, pending its formalization by the owner in 03 §12.3). The caller still passes the value, so the evidence can say which one it
    /// used; the core refuses one above this or not positive. It is measured on the monotonic counter (RN-007), not on the receipt.
    /// </summary>
    public static readonly Duration PlatformMaxAnchorAge = Duration.FromDays(14);

    /// <summary>
    /// RN-007 (1), the single predicate of a usable anchor (audit V3-02), reused as it is by 05 §6.5, 07 §4.7 and the tests: an offline capture whose
    /// <c>timeToken</c> verifies for this device and this <c>serverInstant</c>, on the same boot as the anchor, with a counter that did not go back nor run
    /// more than <paramref name="maxAnchorAge"/>, and with an anchor not later than the receipt.
    /// </summary>
    /// <param name="input">The capture.</param>
    /// <param name="maxAnchorAge"><c>Verification.max_anchor_age</c> (RN-007): <see cref="PlatformMaxAnchorAge"/>, or a shorter positive value.</param>
    /// <exception cref="ArgumentException">The receipt is not at whole milliseconds.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxAnchorAge"/> is not positive or passes <see cref="PlatformMaxAnchorAge"/>.</exception>
    public static bool HasUsableAnchor(TrustedTimeInput input, Duration maxAnchorAge)
    {
        Validate(input, maxAnchorAge);
        return input.CapturedOffline && FirstFailedCondition(input, maxAnchorAge) is null;
    }

    /// <summary>RN-007 (2) and (3): the trusted time of a capture, its source, its status, its window, its uncertainty and its signals.</summary>
    /// <param name="input">The capture.</param>
    /// <param name="maxAnchorAge"><c>Verification.max_anchor_age</c> (RN-007): <see cref="PlatformMaxAnchorAge"/>, or a shorter positive value.</param>
    /// <param name="clockSkewThreshold"><c>P.Verification.clock_skew_threshold_seconds</c> (RN-008; 300 s by default).</param>
    /// <exception cref="ArgumentException">The receipt is not at whole milliseconds.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxAnchorAge"/> is not positive or passes <see cref="PlatformMaxAnchorAge"/>.</exception>
    public static TrustedTimeResult Compute(TrustedTimeInput input, Duration maxAnchorAge, Duration clockSkewThreshold)
    {
        Validate(input, maxAnchorAge);
        var receivedAt = input.ServerReceivedAt;
        if (!input.CapturedOffline)
        {
            var observed = new TrustedTimeBound(receivedAt, receivedAt);
            return Finish(input, receivedAt, TrustedTimeSource.ServerReceipt, TimeEvidenceStatus.ServerObserved, observed, null, clockSkewThreshold);
        }

        // The predicate held, so the anchor and the counter are there; the pattern only names them.
        if (HasUsableAnchor(input, maxAnchorAge) && input is { LastSync: { } anchor, MonotonicNs: { } monotonic })
        {
            var estimate = Plus(anchor.ServerInstant, monotonic - anchor.MonotonicNs);
            var anchored = new TrustedTimeBound(anchor.ServerInstant, receivedAt);
            return Finish(input, estimate, TrustedTimeSource.MonotonicEstimate, TimeEvidenceStatus.AnchoredEstimate, anchored, null, clockSkewThreshold);
        }

        var failure = FirstFailedCondition(input, maxAnchorAge)
            ?? throw new UnreachableException("An offline capture without a usable anchor fails a condition.");
        var wallClock = input.DeviceWallClock.ToInstant();
        var (unanchored, source) = input.LastClockOffsetMs is { } offsetMs
            ? (Minus(wallClock, Duration.FromMilliseconds(offsetMs)), TrustedTimeSource.DeviceClockCorrected)
            : (wallClock, TrustedTimeSource.Unverifiable);
        var time = Finish(input, unanchored, source, TimeEvidenceStatus.UnanchoredEstimate, new(null, receivedAt), failure, clockSkewThreshold);
        return failure == AnchorFailure.AnchorDataMissing ? time with { MissingAnchorData = MissingOf(input) } : time;
    }

    /// <summary>
    /// The conditions of <see cref="HasUsableAnchor"/> after <c>CapturedOffline</c>, in the order of RN-007: the first that fails, or null when all hold.
    /// Meaningful only for an offline capture: an online one takes the receipt before any anchor is read.
    /// </summary>
    /// <remarks>
    /// 07 lets the envelope omit <c>bootId</c> and <c>monotonicNs</c> of the capture, and RN-007 does not say what then. A missing value cannot satisfy its
    /// condition, and it does not show a reboot nor a regression either: <see cref="AnchorFailure.AnchorDataMissing"/>, checked right where the value is read,
    /// so the token still wins and a reboot shown by a present <c>bootId</c> wins over a missing counter. The capture is kept as an unanchored estimate, as
    /// with any other failed condition; it is never rejected (D18).
    /// </remarks>
    private static AnchorFailure? FirstFailedCondition(TrustedTimeInput input, Duration maxAnchorAge)
    {
        if (input.LastSync is not { } anchor || anchor.Token == TimeTokenVerdict.Missing)
        {
            return AnchorFailure.TokenMissing;
        }

        if (anchor.Token != TimeTokenVerdict.Valid)
        {
            return AnchorFailure.TokenInvalid;
        }

        if (input.BootId is null)
        {
            return AnchorFailure.AnchorDataMissing;
        }

        if (!string.Equals(input.BootId, anchor.BootId, StringComparison.Ordinal))
        {
            return AnchorFailure.Reboot;
        }

        if (input.MonotonicNs is not { } monotonic)
        {
            return AnchorFailure.AnchorDataMissing;
        }

        if (monotonic < anchor.MonotonicNs)
        {
            return AnchorFailure.MonotonicRegression;
        }

        if (monotonic - anchor.MonotonicNs > maxAnchorAge.ToInt128Nanoseconds())
        {
            return AnchorFailure.AnchorExpired;
        }

        return anchor.ServerInstant > input.ServerReceivedAt ? AnchorFailure.AnchorAfterReceipt : null;
    }

    // Only which fields were absent, never a value of the device.
    private static AnchorDataFields MissingOf(TrustedTimeInput input) =>
        (input.BootId is null ? AnchorDataFields.BootId : AnchorDataFields.None) | (input.MonotonicNs is null ? AnchorDataFields.MonotonicNs : AnchorDataFields.None);

    /// <summary>
    /// The instant floored to whole milliseconds, toward the past also before 1970 (NodaTime truncates <see cref="Instant.ToUnixTimeMilliseconds"/> toward
    /// the start of time): the precision of 06 <c>datetime2(3)</c> and <c>datetimeoffset(3)</c> and of 07 <c>Instant</c>.
    /// </summary>
    internal static Instant ToWholeMilliseconds(Instant instant) => Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds());

    // The receipt and the age are the server's: a receipt with a finer part than the persisted precision, or an age the platform does not allow, is a mistake
    // of the caller, not of the device (13e truncates the receipt once).
    private static void Validate(TrustedTimeInput input, Duration maxAnchorAge)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxAnchorAge, Duration.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxAnchorAge, PlatformMaxAnchorAge);
        if (ToWholeMilliseconds(input.ServerReceivedAt) != input.ServerReceivedAt)
        {
            throw new ArgumentException("ServerReceivedAt must be at whole milliseconds, the precision it is persisted with (06 datetime2(3)).", nameof(input));
        }
    }

    /// <summary>
    /// RN-007 (3), RN-001 and RN-008: floors the estimate and the clock of the device to whole milliseconds, cuts the estimate to the receipt, then derives
    /// the exact skew, the exact delay and the signals from the trusted time. The cut adds <c>ClampedToReceipt</c> and one <c>ClockSkewExceeded</c>, and
    /// never touches what the device claimed.
    /// </summary>
    private static TrustedTimeResult Finish(
        TrustedTimeInput input,
        Instant estimate,
        TrustedTimeSource source,
        TimeEvidenceStatus status,
        TrustedTimeBound bound,
        AnchorFailure? failure,
        Duration clockSkewThreshold)
    {
        var receivedAt = input.ServerReceivedAt;
        var atWholeMilliseconds = ToWholeMilliseconds(estimate);

        // Instant.MaxValue is not at whole milliseconds, so it is no receipt: an estimate saturated there is past every receipt and always cut.
        var clamped = estimate == Instant.MaxValue || atWholeMilliseconds > receivedAt;
        var trustedAt = clamped ? receivedAt : atWholeMilliseconds;

        // Any two instants of NodaTime are closer than the range of a Duration, so neither difference overflows. The clock of the device is required in the
        // envelope, so the skew always has a value.
        var clockSkew = ToWholeMilliseconds(input.DeviceWallClock.ToInstant()) - trustedAt;
        var syncDelay = receivedAt - trustedAt;

        // Only an offline estimate can pass the receipt (online, the trusted time is the receipt), so the cut is an offline ClockSkewExceeded (RN-008), and
        // it counts once even if the skew also passes the threshold.
        var skew = clamped
            ? RiskSignals.ClockSkewExceeded(offline: true)
            : SkewExceeded(clockSkew, clockSkewThreshold) ? RiskSignals.ClockSkewExceeded(input.CapturedOffline) : null;
        RiskSignal[] signals = [.. new[] { failure is null ? null : RiskSignals.Of(RiskSignalCode.TimeUnverifiable), skew }.OfType<RiskSignal>()];
        return new(trustedAt, source, status, bound, failure, AnchorDataFields.None, clamped, clockSkew, syncDelay, signals);
    }

    // RN-008: |skew| > threshold on the exact durations, either way; equality gives no signal.
    private static bool SkewExceeded(Duration clockSkew, Duration threshold) => (clockSkew < Duration.Zero ? -clockSkew : clockSkew) > threshold;

    /// <summary>
    /// The anchor plus the counter since then, in nanoseconds and without floating point, saturated at <see cref="Instant.MaxValue"/> instead of overflowing:
    /// an anchor within <c>max_anchor_age</c> of the last instant does not throw and lose the punch (D18), and the saturated estimate is cut to the receipt
    /// (RN-007 (3)), so <c>ClampedToReceipt</c> keeps its meaning.
    /// </summary>
    private static Instant Plus(Instant anchor, Int128 elapsedNs) =>
        elapsedNs > (Instant.MaxValue - anchor).ToInt128Nanoseconds() ? Instant.MaxValue : anchor + Duration.FromNanoseconds(elapsedNs);

    /// <summary>
    /// <paramref name="instant"/> minus <paramref name="duration"/>, kept inside the range of <see cref="Instant"/>. The clock of the device is not ours: one
    /// set at an end of the range does not throw and lose the punch (D18): past an end it stays at that end, and past the last instant RN-007 (3) then cuts
    /// it to the receipt.
    /// </summary>
    private static Instant Minus(Instant instant, Duration duration)
    {
        if (duration < Duration.Zero && Instant.MaxValue - instant < -duration)
        {
            return Instant.MaxValue;
        }

        return duration > Duration.Zero && instant - Instant.MinValue < duration ? Instant.MinValue : instant - duration;
    }
}
