namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The kinds of break (RN-026; the same values as <c>BreakType</c> of a punch, 06 ENT-Punch).</summary>
internal enum BreakType
{
    /// <summary>A meal.</summary>
    Meal,

    /// <summary>A rest.</summary>
    Rest,

    /// <summary>A personal break.</summary>
    Personal,

    /// <summary>A break to nurse (art. 170 fr. IV): it always counts as time worked.</summary>
    Lactation,

    /// <summary>A trip that does not count.</summary>
    UncountedTravel,
}
