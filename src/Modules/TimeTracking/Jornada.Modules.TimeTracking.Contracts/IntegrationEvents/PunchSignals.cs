using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

/// <summary>
/// A risk signal of a punch: the canonical catalogue of 06 §3.6.1 (D35), in its order. The numbers are the wire format of the events and commands: a new
/// signal takes a new number and none is renumbered.
/// </summary>
public enum SignalCode
{
    NearDuplicate = 0,
    OffTripDestination = 1,
    OutsideScheduleWork = 2,
    EvidenceReencoded = 3,
    ClockSkewExceeded = 4,
    PunchDuringAbsence = 5,
    LowLocationAccuracy = 6,
    ApproximateLocationOnly = 7,
    SelfieQualityLow = 8,
    SequenceGap = 9,
    ForeignSite = 10,
    KioskBurstPunches = 11,
    NewDeviceLogin = 12,
    IpLocationMismatch = 13,
    WeakKeyStorage = 14,
    TimeUnverifiable = 15,
    OfflineDelayExceeded = 16,
    OutOfSequence = 17,
    ImpossibleTravel = 18,
    SharedDevice = 19,
    DeviceMismatch = 20,
    QrTokenExpired = 21,
    AnonymizerIp = 22,
    DeviceIntegrityFailed = 23,
    DeviceRevokedAfterCapture = 24,
    KioskRevokedAfterCapture = 25,
    NewDevice = 26,
    EvidenceNotReceived = 27,
    MockLocationDetected = 28,
    QrTokenReplayed = 29,
    KioskPinMismatch = 30,
    FaceMismatch = 31,
    LivenessFailed = 32,
    KioskUnmanaged = 33,
}

/// <summary>The severity of a risk signal (06 ENT-RiskSignal <c>Severity</c>, RN-143), from the least to the most. The numbers are the wire format.</summary>
public enum SignalSeverityCode
{
    /// <summary>Informs; weighs 0.</summary>
    Info = 0,

    /// <summary>Weighs 10.</summary>
    Low = 1,

    /// <summary>Weighs 30.</summary>
    Medium = 2,

    /// <summary>Weighs 60.</summary>
    High = 3,
}

/// <summary>Why the status of a punch changed after it was recorded (06 ENT-PunchStatusChange <c>Reason</c>, RN-180). The numbers are the wire format.</summary>
public enum PunchStatusChangeReasonCode
{
    /// <summary>A manager or HR validated a punch "en revisión" (RN-170).</summary>
    ReviewValidated = 0,

    /// <summary>The system validated it when what kept it there was approved (RN-145).</summary>
    AutoRevalidated = 1,

    /// <summary>HR reopened the review of a valid punch.</summary>
    ReviewReopened = 2,

    /// <summary>An accepted or resolved correction invalidated it (RN-164).</summary>
    InvalidatedByCorrection = 3,

    /// <summary>A signal added after the punch sent a valid punch to review (05 §7.1 step 9).</summary>
    AsyncSignalEscalation = 4,
}

/// <summary>
/// A signal was added to a punch after it was recorded (07 §5.2 <c>PunchSignalAddedV1</c>, 05 §7.1 step 9): its fact <c>PunchSignalAdded</c> is in the
/// chain of the worker. Only ids and enumerations (05 §3.5); the signal never sanctions (PRV-022).
/// </summary>
/// <param name="PunchId">The punch (06 ENT-Punch).</param>
/// <param name="EmployeeId">Its worker.</param>
/// <param name="Signal">The signal.</param>
/// <param name="Severity">The severity it was given.</param>
public sealed record PunchSignalAddedV1(Guid PunchId, EmployeeId EmployeeId, SignalCode Signal, SignalSeverityCode Severity);

/// <summary>
/// The status of a punch changed after it was recorded (07 §5.2 <c>PunchStatusChangedV1</c>, RN-180): its fact <c>PunchStatusChanged</c> is in the chain
/// of the worker. Attendance reads the punch again; Notifications may tell the worker. Only ids and enumerations (05 §3.5).
/// </summary>
/// <param name="PunchId">The punch.</param>
/// <param name="EmployeeId">Its worker.</param>
/// <param name="From">The status before the change.</param>
/// <param name="To">The status after it.</param>
/// <param name="Reason">Why.</param>
public sealed record PunchStatusChangedV1(Guid PunchId, EmployeeId EmployeeId, PunchStatusCode From, PunchStatusCode To, PunchStatusChangeReasonCode Reason);

/// <summary>
/// A command from another module to TimeTracking (07 §5.2 <c>AddRiskSignalV1</c> <i>(cmd)</i>, 05 §7.1 step 9, ADR-020): add a signal its detector found
/// to a punch, such as Attendance with <c>PunchDuringAbsence</c>. TimeTracking chains it as <c>PunchSignalAdded</c> and may send the punch to review
/// (RN-144); the punch itself is never touched (D18). Only ids and enumerations.
/// </summary>
/// <param name="PunchId">The punch.</param>
/// <param name="SignalCode">The signal, from the catalogue.</param>
/// <param name="Severity">Its severity in the case the detector found (06 §3.6.1: the default one or the other one of the signal).</param>
public sealed record AddRiskSignalV1(Guid PunchId, SignalCode SignalCode, SignalSeverityCode Severity);
