namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>
/// The type of a scheduled break (RN-026; the same five types as <c>BreakType</c> of a punch, 06 ENT-Punch). The numbers are the wire format: a new type
/// takes a new number.
/// </summary>
public enum BreakTypeCode
{
    /// <summary>A meal.</summary>
    Meal = 0,

    /// <summary>A rest.</summary>
    Rest = 1,

    /// <summary>A personal break.</summary>
    Personal = 2,

    /// <summary>A break to nurse (art. 170 fr. IV): it always counts as time worked (RN-026).</summary>
    Lactation = 3,

    /// <summary>A trip that does not count.</summary>
    UncountedTravel = 4,
}
