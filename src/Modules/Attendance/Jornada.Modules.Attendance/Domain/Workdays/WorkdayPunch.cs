using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// A punch of the set in force of a workday (RN-020), as the engine reads it: with its value in force (RN-162: the original with the
/// <c>Accepted</c> and <c>EmployerResolved</c> corrections applied, in their order of resolution) and its status in force. Whoever builds the set
/// (BLK-F1-017) resolves the corrections: the engine is pure and never reads a punch, a correction or a clock.
/// </summary>
/// <param name="PunchId">The punch (06 ENT-Punch). A punch added by a correction has its own id (channel <c>Correction</c>).</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force: the official time (RN-007) or the corrected one (RN-162).</param>
/// <param name="ServerReceivedAt">When the server received it: the third key of the order (RN-021).</param>
/// <param name="Status">Its status in force (RN-180): <c>Invalidated</c> never counts (RN-020) and <c>UnderReview</c> counts provisionally (RN-030).</param>
/// <param name="Corrected">Whether a correction changed its value in force or added it (RN-162, flag <c>Corrected</c>).</param>
/// <param name="Disputed">Whether an <c>EmployerResolved</c> correction affects its value in force (RN-162, flag <c>Disputed</c>).</param>
/// <param name="BreakType">The type of break: on a <c>BreakStart</c> when the worker gave it (the table and the API accept one without it), on the other
/// types never (<c>CK_Punch_BreakType</c>).</param>
/// <param name="AssignedDate">The workday date an accepted <c>ReassignWorkdayDate</c> gave it (RN-004: "la fecha solo cambia por corrección", RN-160);
/// null while RN-004 gives it its date. Its workday takes that date (<see cref="WorkdayGrouping"/>).</param>
internal sealed record WorkdayPunch(
    Guid PunchId,
    PunchTypeCode Type,
    Instant At,
    Instant ServerReceivedAt,
    PunchStatusCode Status,
    bool Corrected = false,
    bool Disputed = false,
    BreakKind? BreakType = null,
    LocalDate? AssignedDate = null)
{
    /// <summary>Whether it counts only provisionally (RN-030): it is "en revisión" until someone resolves it (D18).</summary>
    public bool Provisional => Status == PunchStatusCode.UnderReview;
}
