namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>
/// The type of a punch (06 ENT-Punch <c>PunchType</c>, 07 <c>PunchType</c>). The value of each member is its rank in the order of RN-021
/// (<c>ClockIn=0 &lt; BreakEnd=1 &lt; BreakStart=2 &lt; ClockOut=3</c>): two punches at the same time put an entry before the end of a break, the end of
/// a break before the start of another, and every one of them before an exit.
/// </summary>
internal enum PunchType
{
    /// <summary>The start of a workday or of a segment of work.</summary>
    ClockIn = 0,

    /// <summary>The end of a break.</summary>
    BreakEnd = 1,

    /// <summary>The start of a break.</summary>
    BreakStart = 2,

    /// <summary>The end of a workday or of a segment of work.</summary>
    ClockOut = 3,
}
