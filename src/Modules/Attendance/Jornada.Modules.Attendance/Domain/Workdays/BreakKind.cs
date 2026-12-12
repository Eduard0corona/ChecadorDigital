namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// The type of a break (RN-026; 06 ENT-Punch <c>BreakType</c>, only on a <c>BreakStart</c>; the same five types as the breaks of a schedule).
/// </summary>
internal enum BreakKind
{
    /// <summary>A meal.</summary>
    Meal,

    /// <summary>A rest.</summary>
    Rest,

    /// <summary>A personal break.</summary>
    Personal,

    /// <summary>A break to nurse (art. 170 fr. IV): it always counts as time worked (RN-026).</summary>
    Lactation,

    /// <summary>A trip that does not count.</summary>
    UncountedTravel,
}
