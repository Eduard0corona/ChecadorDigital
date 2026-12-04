using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

/// <summary>The type of a punch (06 ENT-Punch <c>PunchType</c>). The numbers are the wire format of the events: a new type takes a new number and none is renumbered.</summary>
public enum PunchTypeCode
{
    /// <summary>Entry.</summary>
    ClockIn = 0,

    /// <summary>Exit.</summary>
    ClockOut = 1,

    /// <summary>Start of a break.</summary>
    BreakStart = 2,

    /// <summary>End of a break.</summary>
    BreakEnd = 3,
}

/// <summary>The status of a punch (06 <c>PunchStatus</c>, RN-180). The numbers are the wire format of the events.</summary>
public enum PunchStatusCode
{
    /// <summary>Counts in the calculations.</summary>
    Valid = 0,

    /// <summary>"En revisión": counts provisionally, with an indicator, until someone resolves it (D18).</summary>
    UnderReview = 1,

    /// <summary>A correction invalidated it (RN-164).</summary>
    Invalidated = 2,
}

/// <summary>The channel a punch was captured by (06 ENT-Punch <c>Channel</c>). The numbers are the wire format of the events.</summary>
public enum PunchChannelCode
{
    /// <summary>The app of the worker.</summary>
    App = 0,

    /// <summary>A kiosk of the work site.</summary>
    Kiosk = 1,

    /// <summary>The browser.</summary>
    Web = 2,

    /// <summary>A correction that added the punch (RN-160).</summary>
    Correction = 3,

    /// <summary>A supervisor on behalf of the worker (phase 2).</summary>
    SupervisorAssisted = 4,
}

/// <summary>
/// A punch was recorded (07 §5.2 <c>PunchRecordedV1</c>, 05 §7.1 step 8): Attendance recalculates the workday it falls in, and the asynchronous detectors and
/// the notifications read it. Only ids, enumerations, the instant and a flag (05 §3.5): whoever consumes it reads the punch.
/// </summary>
/// <param name="PunchId">The punch (06 ENT-Punch).</param>
/// <param name="EmployeeId">Its worker.</param>
/// <param name="Type">Its type.</param>
/// <param name="OccurredAt">Its official time (RN-007).</param>
/// <param name="Status">Its initial status (RN-144).</param>
/// <param name="Channel">The channel it was captured by.</param>
/// <param name="Offline">Whether it was captured without connection (RN-001).</param>
public sealed record PunchRecordedV1(
    Guid PunchId, EmployeeId EmployeeId, PunchTypeCode Type, Instant OccurredAt, PunchStatusCode Status, PunchChannelCode Channel, bool Offline);
