using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>
/// Why a punch is "en revisión", as the worker sees it (07 <c>StatusReasonCategory</c>, RN-143: "el trabajador ve la categoría del motivo, no la
/// heurística"). Never the signal or the method: a category.
/// </summary>
internal enum StatusReasonCategory
{
    /// <summary>The place was not verified: geofence, free location, QR of the site or IP of the web, or a signal of location.</summary>
    LocationNotVerified,

    /// <summary>The time was not verified: a clock out of its threshold offline, a time that cannot be verified or a late synchronization.</summary>
    TimeNotVerified,

    /// <summary>The device was not verified: another, shared, revoked, new or without integrity.</summary>
    DeviceNotVerified,

    /// <summary>The person was not verified: selfie, PIN of the kiosk or face.</summary>
    IdentityNotVerified,

    /// <summary>The punch is out of the sequence of the workday (RN-022, RF-MAR-004).</summary>
    OutOfSequence,

    /// <summary>A person sent it to review, or nothing above explains it.</summary>
    ManualReview,
}

/// <summary>
/// The category of the initial status "en revisión" of a punch (RN-144): what put it there, in the order RN-144 reads it.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 06 §3.6.1 and 07 give the categories but not which signal or method falls in each one. The table here is the one of this block, and
/// the order is the one of RN-144:
/// <list type="number">
/// <item>a rule that did not pass (<c>Fail</c>, or <c>Pending</c> for more than 24 h): the category of the first method of the rule without <c>Pass</c>, in
/// the order of <see cref="VerificationMethod"/>;</item>
/// <item>a punch out of sequence: <see cref="StatusReasonCategory.OutOfSequence"/>, which RN-022 always sends to review;</item>
/// <item>otherwise, the signal of the highest severity (in a tie, the first one of the catalogue of 06 §3.6.1): its category;</item>
/// <item>otherwise, when no method and no signal names the reason (no signal, or only signals of <see cref="StatusReasonCategory.ManualReview"/>):
/// <see cref="StatusReasonCategory.ManualReview"/>.</item>
/// </list>
/// A score that reaches its threshold always comes from signals, so it takes the category of its strongest one (in a tie, of the first one of the
/// catalogue): five signals <c>Low</c>, the first one of them of location, are <see cref="StatusReasonCategory.LocationNotVerified"/>, not a manual review.
/// A change of status that a person makes (RN-180) records its own reason.
/// </remarks>
internal static class ReviewCategory
{
    /// <summary>The category of a punch that RN-144 records "en revisión".</summary>
    /// <param name="verification">The result of the rule and of each of its methods.</param>
    /// <param name="pendingOverdue">Whether the result has been <c>Pending</c> more than 24 h, as <see cref="InitialStatus.Decide"/> reads it.</param>
    /// <param name="signals">The signals of the punch.</param>
    public static StatusReasonCategory Of(PunchVerification verification, bool pendingOverdue, IReadOnlyCollection<RiskSignal> signals)
    {
        ArgumentNullException.ThrowIfNull(verification);
        ArgumentNullException.ThrowIfNull(signals);
        if ((verification.Outcome == VerificationOutcome.Fail || (verification.Outcome == VerificationOutcome.Pending && pendingOverdue))
            && verification.Results.Where(static result => result.Outcome != MethodOutcome.Pass).Select(static result => (MethodResult?)result).FirstOrDefault()
                is { } failed)
        {
            return Of(failed.Method);
        }

        if (signals.Any(static signal => signal.Code == RiskSignalCode.OutOfSequence))
        {
            return StatusReasonCategory.OutOfSequence;
        }

        return signals.OrderByDescending(static signal => signal.Severity).ThenBy(static signal => signal.Code).Select(static signal => (RiskSignal?)signal)
                .FirstOrDefault() is { } strongest
            ? Of(strongest.Code)
            : StatusReasonCategory.ManualReview;
    }

    /// <summary>The category of a method of verification that did not pass.</summary>
    public static StatusReasonCategory Of(VerificationMethod method) => method switch
    {
        VerificationMethod.RotatingQr or VerificationMethod.Geofence or VerificationMethod.FreeLocation or VerificationMethod.WebIp
            => StatusReasonCategory.LocationNotVerified,
        VerificationMethod.SelfieEvidence or VerificationMethod.FaceVerification => StatusReasonCategory.IdentityNotVerified,
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, "A method of verification of 06 has a category."),
    };

    /// <summary>The category of a signal of the catalogue of 06 §3.6.1.</summary>
    public static StatusReasonCategory Of(RiskSignalCode code) => code switch
    {
        RiskSignalCode.OffTripDestination or RiskSignalCode.LowLocationAccuracy or RiskSignalCode.ApproximateLocationOnly or RiskSignalCode.ForeignSite
            or RiskSignalCode.IpLocationMismatch or RiskSignalCode.ImpossibleTravel or RiskSignalCode.QrTokenExpired or RiskSignalCode.AnonymizerIp
            or RiskSignalCode.MockLocationDetected or RiskSignalCode.QrTokenReplayed => StatusReasonCategory.LocationNotVerified,
        RiskSignalCode.ClockSkewExceeded or RiskSignalCode.TimeUnverifiable or RiskSignalCode.OfflineDelayExceeded => StatusReasonCategory.TimeNotVerified,
        RiskSignalCode.SequenceGap or RiskSignalCode.KioskBurstPunches or RiskSignalCode.NewDeviceLogin or RiskSignalCode.WeakKeyStorage
            or RiskSignalCode.SharedDevice or RiskSignalCode.DeviceMismatch or RiskSignalCode.DeviceIntegrityFailed or RiskSignalCode.DeviceRevokedAfterCapture
            or RiskSignalCode.KioskRevokedAfterCapture or RiskSignalCode.NewDevice or RiskSignalCode.KioskUnmanaged => StatusReasonCategory.DeviceNotVerified,
        RiskSignalCode.EvidenceReencoded or RiskSignalCode.SelfieQualityLow or RiskSignalCode.EvidenceNotReceived or RiskSignalCode.KioskPinMismatch
            or RiskSignalCode.FaceMismatch or RiskSignalCode.LivenessFailed => StatusReasonCategory.IdentityNotVerified,
        RiskSignalCode.NearDuplicate or RiskSignalCode.OutOfSequence => StatusReasonCategory.OutOfSequence,
        RiskSignalCode.OutsideScheduleWork or RiskSignalCode.PunchDuringAbsence => StatusReasonCategory.ManualReview,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "A signal of the catalogue of 06 §3.6.1 has a category."),
    };
}
