namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>The severity of a risk signal (06 §3.6.1, RN-143), from the least to the most: the order compares them (RN-144, <c>review_min_severity</c>).</summary>
internal enum Severity
{
    /// <summary>Weighs 0: informs, never sends a punch to review by its score.</summary>
    Info,

    /// <summary>Weighs 10.</summary>
    Low,

    /// <summary>Weighs 30.</summary>
    Medium,

    /// <summary>Weighs 60; with the policy, asks for a justification (RN-144).</summary>
    High,
}

/// <summary>Who detects a signal (06 §3.6.1, <c>DetectedBy</c>): the punch path, or a job after it.</summary>
internal enum SignalDetection
{
    /// <summary>On the punch path, before the punch is recorded.</summary>
    Sync,

    /// <summary>After the punch, by a job that adds it (<c>PunchSignalAdded</c>).</summary>
    Async,
}

/// <summary>
/// The canonical catalogue of risk signals (06 §3.6.1, D35): the only names of <c>time.RiskSignal.SignalCode</c>. A <c>Reject</c> of RN-143 is never a
/// signal: an attributable one is a <see cref="AttemptReason"/>, a non-attributable one a <c>RejectedSubmission</c>.
/// </summary>
internal enum RiskSignalCode
{
    NearDuplicate,
    OffTripDestination,
    OutsideScheduleWork,
    EvidenceReencoded,
    ClockSkewExceeded,
    PunchDuringAbsence,
    LowLocationAccuracy,
    ApproximateLocationOnly,
    SelfieQualityLow,
    SequenceGap,
    ForeignSite,
    KioskBurstPunches,
    NewDeviceLogin,
    IpLocationMismatch,
    WeakKeyStorage,
    TimeUnverifiable,
    OfflineDelayExceeded,
    OutOfSequence,
    ImpossibleTravel,
    SharedDevice,
    DeviceMismatch,
    QrTokenExpired,
    AnonymizerIp,
    DeviceIntegrityFailed,
    DeviceRevokedAfterCapture,
    KioskRevokedAfterCapture,
    NewDevice,
    EvidenceNotReceived,
    MockLocationDetected,
    QrTokenReplayed,
    KioskPinMismatch,
    FaceMismatch,
    LivenessFailed,
    KioskUnmanaged,
}

/// <summary>A risk signal of a punch with its severity (RN-143). It never sanctions (PRV-022).</summary>
/// <param name="Code">The signal, from the catalogue.</param>
/// <param name="Severity">Its severity.</param>
internal sealed record RiskSignal(RiskSignalCode Code, Severity Severity);

/// <summary>An entry of the catalogue of 06 §3.6.1: who detects the signal and its default severity; two for a signal whose severity depends on its case.</summary>
/// <param name="Code">The signal.</param>
/// <param name="Detection">Who detects it.</param>
/// <param name="Default">Its default severity; for a signal with two, the lesser one.</param>
/// <param name="Otherwise">The other severity of a signal with two (online or offline, allowed or not, vacation or sick leave); null for the others.</param>
internal sealed record SignalDefinition(RiskSignalCode Code, SignalDetection Detection, Severity Default, Severity? Otherwise = null);

/// <summary>
/// The catalogue of 06 §3.6.1 with the default severities of RN-143, and the signals of a case. <c>SUPUESTO:</c> the severities are the defaults: 03 §12.3 has
/// no key to adjust them by tenant yet, and RN-143 says they are adjustable (except a <c>Reject</c>, which is never a signal).
/// </summary>
internal static class RiskSignals
{
    /// <summary>Every signal of 06 §3.6.1, in its order.</summary>
    public static IReadOnlyList<SignalDefinition> Catalogue { get; } =
    [
        new(RiskSignalCode.NearDuplicate, SignalDetection.Sync, Severity.Info),
        new(RiskSignalCode.OffTripDestination, SignalDetection.Sync, Severity.Info),
        new(RiskSignalCode.OutsideScheduleWork, SignalDetection.Async, Severity.Info),
        new(RiskSignalCode.EvidenceReencoded, SignalDetection.Sync, Severity.Info),
        new(RiskSignalCode.ClockSkewExceeded, SignalDetection.Sync, Severity.Info, Severity.Medium),
        new(RiskSignalCode.PunchDuringAbsence, SignalDetection.Async, Severity.Info, Severity.High),
        new(RiskSignalCode.LowLocationAccuracy, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.ApproximateLocationOnly, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.SelfieQualityLow, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.SequenceGap, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.ForeignSite, SignalDetection.Sync, Severity.Low, Severity.Medium),
        new(RiskSignalCode.KioskBurstPunches, SignalDetection.Async, Severity.Low),
        new(RiskSignalCode.NewDeviceLogin, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.IpLocationMismatch, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.WeakKeyStorage, SignalDetection.Sync, Severity.Low),
        new(RiskSignalCode.TimeUnverifiable, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.OfflineDelayExceeded, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.OutOfSequence, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.ImpossibleTravel, SignalDetection.Async, Severity.Medium),
        new(RiskSignalCode.SharedDevice, SignalDetection.Async, Severity.Medium),
        new(RiskSignalCode.DeviceMismatch, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.QrTokenExpired, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.AnonymizerIp, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.DeviceIntegrityFailed, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.DeviceRevokedAfterCapture, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.KioskRevokedAfterCapture, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.NewDevice, SignalDetection.Sync, Severity.Medium),
        new(RiskSignalCode.EvidenceNotReceived, SignalDetection.Async, Severity.Medium),
        new(RiskSignalCode.MockLocationDetected, SignalDetection.Sync, Severity.High),
        new(RiskSignalCode.QrTokenReplayed, SignalDetection.Async, Severity.High),
        new(RiskSignalCode.KioskPinMismatch, SignalDetection.Sync, Severity.High),
        new(RiskSignalCode.FaceMismatch, SignalDetection.Async, Severity.High),
        new(RiskSignalCode.LivenessFailed, SignalDetection.Async, Severity.High),
        new(RiskSignalCode.KioskUnmanaged, SignalDetection.Sync, Severity.Low),
    ];

    private static readonly Dictionary<RiskSignalCode, SignalDefinition> ByCode = Catalogue.ToDictionary(static definition => definition.Code);

    /// <summary>The entry of <paramref name="code"/>.</summary>
    public static SignalDefinition Definition(RiskSignalCode code) =>
        ByCode.TryGetValue(code, out var definition)
            ? definition
            : throw new ArgumentOutOfRangeException(nameof(code), code, "A signal outside the catalogue of 06 §3.6.1.");

    /// <summary>A signal with its only default severity. A signal with two takes its case: <see cref="ClockSkewExceeded"/>, <see cref="ForeignSite"/>, <see cref="PunchDuringAbsence"/>.</summary>
    public static RiskSignal Of(RiskSignalCode code)
    {
        var definition = Definition(code);
        return definition.Otherwise is null
            ? new(code, definition.Default)
            : throw new ArgumentException($"{code} has a severity for each case; use its own method.", nameof(code));
    }

    /// <summary><c>ClockSkewExceeded</c> (RN-008): <c>Info</c> online, because the official time is the server's; <c>Medium</c> offline.</summary>
    public static RiskSignal ClockSkewExceeded(bool offline) => new(RiskSignalCode.ClockSkewExceeded, offline ? Severity.Medium : Severity.Info);

    /// <summary><c>ForeignSite</c> (RN-151): <c>Low</c> when the work site is allowed to the worker; <c>Medium</c> when it is not.</summary>
    public static RiskSignal ForeignSite(bool allowed) => new(RiskSignalCode.ForeignSite, allowed ? Severity.Low : Severity.Medium);

    /// <summary><c>PunchDuringAbsence</c>: <c>Info</c> on vacation; <c>High</c> on sick leave.</summary>
    public static RiskSignal PunchDuringAbsence(bool sickLeave) => new(RiskSignalCode.PunchDuringAbsence, sickLeave ? Severity.High : Severity.Info);

    /// <summary>
    /// The signals of a punch with each code once, the first time it appears and with the greatest severity it was given: a punch has each signal once
    /// (<c>UQ_RiskSignal_PunchId_SignalCode</c>), so its rows, its score and the entry of the chain name the same signals.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> two detectors of the punch path that give the same code count once, with the greater severity, instead of adding their weights or
    /// making the row fail its unique key, which would lose a real punch (D18). The fixed detectors give distinct codes; this is for the ones a later block
    /// registers (<c>IRiskSignalDetector</c>).
    /// </remarks>
    public static IReadOnlyList<RiskSignal> OnePerCode(IEnumerable<RiskSignal> signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        var kept = new List<RiskSignal>();
        foreach (var signal in signals)
        {
            var place = kept.FindIndex(existing => existing.Code == signal.Code);
            if (place < 0)
            {
                kept.Add(signal);
            }
            else if (signal.Severity > kept[place].Severity)
            {
                kept[place] = signal;
            }
        }

        return kept;
    }
}

/// <summary>
/// RN-143: <c>RiskScore = Σ peso(severidad)</c>, with <c>Info 0, Low 10, Medium 30, High 60</c>. <c>SUPUESTO:</c> the weights are the defaults: RN-143
/// calls them configurable and 03 §12.3 has no key for them yet.
/// </summary>
internal static class RiskScore
{
    /// <summary>The weight of a severity.</summary>
    public static int Weight(Severity severity) => severity switch
    {
        Severity.Info => 0,
        Severity.Low => 10,
        Severity.Medium => 30,
        Severity.High => 60,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unknown severity."),
    };

    /// <summary>The score of the signals of a punch: the sum of their weights; 0 without signals.</summary>
    public static int Of(IEnumerable<RiskSignal> signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        return signals.Sum(static signal => Weight(signal.Severity));
    }

    /// <summary>The greatest severity among the signals; null without signals (06 ENT-PunchView <c>MaxSeverity</c>).</summary>
    public static Severity? MaxSeverity(IEnumerable<RiskSignal> signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        Severity? max = null;
        foreach (var signal in signals)
        {
            if (max is null || signal.Severity > max)
            {
                max = signal.Severity;
            }
        }

        return max;
    }
}
