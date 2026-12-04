using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

/// <summary>Why an attributable attempt is not a punch (06 ENT-PunchAttempt <c>Reason</c>). The numbers are the wire format of the events: a new reason takes a new number and none is renumbered.</summary>
public enum PunchAttemptReasonCode
{
    /// <summary>No labour relation in force at the trusted time (RF-MAR-001 CA3).</summary>
    InactiveEmployment = 0,

    /// <summary>The QR of the kiosk had a false signature.</summary>
    QrSignatureInvalid = 1,

    /// <summary>The phone of the worker was revoked before the capture.</summary>
    DeviceRevokedBeforeCapture = 2,

    /// <summary>The kiosk was revoked before the capture.</summary>
    KioskRevokedBeforeCapture = 3,

    /// <summary>The rule of the worker does not offer the channel in the work mode of the day (RN-141).</summary>
    ChannelNotAllowed = 4,
}

/// <summary>
/// An attributable attempt was kept as a <c>PunchAttempt</c> instead of a punch (07 §5.2 <c>PunchAttemptRecordedV1</c>, RF-MAR-001 CA3): Attendance reads
/// it as evidence of an absence (RN-124) and Notifications may tell someone. Only ids and an enumeration (05 §3.5).
/// </summary>
/// <param name="AttemptId">The attempt (06 ENT-PunchAttempt).</param>
/// <param name="EmployeeId">Its worker.</param>
/// <param name="Reason">Why it is not a punch.</param>
public sealed record PunchAttemptRecordedV1(Guid AttemptId, EmployeeId EmployeeId, PunchAttemptReasonCode Reason);
