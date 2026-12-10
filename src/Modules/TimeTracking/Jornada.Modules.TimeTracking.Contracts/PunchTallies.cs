using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts;

/// <summary>
/// The punches of a date of a worker by their status (04 §2.2 <c>PunchCount</c>, <c>PunchValidCount</c>, <c>PunchUnderReviewCount</c>,
/// <c>PunchInitialUnderReviewCount</c>, <c>PunchInvalidatedCount</c>, <c>PunchByCorrectionCount</c>; MET-041; BLK-F1-032 part 32b-2). Numbers only.
/// </summary>
/// <param name="Total">The punches of the date in any status, those an accepted correction added included (MET-041 <c>NM</c>).</param>
/// <param name="Valid">Of them, the ones whose status in force is <c>Valid</c> (RN-180).</param>
/// <param name="UnderReview">Of them, the ones whose status in force is <c>UnderReview</c> (RN-030).</param>
/// <param name="InitialUnderReview">Of them, the ones that entered as <c>UnderReview</c> (06 ENT-Punch <c>InitialStatus</c>, RN-144), whatever they are now.</param>
/// <param name="Invalidated">Of them, the ones whose status in force is <c>Invalidated</c> (RN-170).</param>
/// <param name="ByCorrection">Of them, the ones an accepted <c>AddPunch</c> created (06 ENT-Punch <c>CorrectionId</c>, RN-160).</param>
public sealed record PunchCounts(int Total, int Valid, int UnderReview, int InitialUnderReview, int Invalidated, int ByCorrection)
{
    /// <summary>A date without punches.</summary>
    public static PunchCounts None { get; } = new(0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Where a worker stands in the sequence of their punches (RN-022), as the punch path keeps it (06 ENT-EmployeePunchState). The numbers are the wire
/// format.
/// </summary>
public enum LiveWorkStateCode
{
    /// <summary>Out of any workday: not in yet, already out, or their open workday closed without its exit (RN-005).</summary>
    Off = 0,

    /// <summary>In a segment of work.</summary>
    Working = 1,

    /// <summary>In a break of a segment.</summary>
    OnBreak = 2,
}

/// <summary>
/// The presence of a worker on a date, live (<see cref="ITimeTrackingQueries.GetPresenceAsync"/>; 04 MET-005, UX-050; BLK-F1-032 part 32b-2): their state
/// of work, their first entry of the date and their punches of the date "en revisión". An identifier, a state, an instant and a number: no place, no name.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="State">Their state of work at the moment asked.</param>
/// <param name="FirstClockIn">The time in force of their first <c>ClockIn</c> of the date that is not invalidated (RN-020); null without one.</param>
/// <param name="PunchesUnderReview">How many of their punches of the date are <c>UnderReview</c> now (RN-030).</param>
public sealed record EmployeePresence(EmployeeId Employee, LiveWorkStateCode State, Instant? FirstClockIn, int PunchesUnderReview);
