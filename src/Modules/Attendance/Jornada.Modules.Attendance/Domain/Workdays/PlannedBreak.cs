using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// A break of the schedule of the day (RN-026), already placed in instants by Scheduling in the reference zone of the day (RN-003).
/// </summary>
/// <param name="Type">Its type.</param>
/// <param name="Window">Its window as UTC instants (<c>Window</c> of RN-026).</param>
/// <param name="Expected">How long it lasts (<c>ExpectedMinutes</c>).</param>
/// <param name="PunchRequired">Whether it must be punched (<c>PunchRequired</c>): unpunched, it is not deducted and raises <c>BreakNotRecorded</c>.</param>
/// <param name="Computable">
/// Whether it counts as time worked as the schedule says (<c>IsComputable</c>: by policy, or because the worker cannot leave and
/// <c>break_counts_if_cannot_leave</c> applies, art. 64). A break to nurse counts whatever this says (art. 170 fr. IV).
/// </param>
internal sealed record PlannedBreak(BreakKind Type, Interval Window, Duration Expected, bool PunchRequired, bool Computable)
{
    /// <summary>Whether it counts as time worked (RN-026): as the schedule says, or because it is a break to nurse.</summary>
    public bool IsComputable => Computable || Type == BreakKind.Lactation;
}
