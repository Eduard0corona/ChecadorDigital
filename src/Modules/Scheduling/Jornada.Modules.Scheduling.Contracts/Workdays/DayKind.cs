namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>The kind of a day for a worker (RN-041, 03 S-03).</summary>
public enum DayKind
{
    /// <summary>A day of the schedule, with its segments.</summary>
    Workday,

    /// <summary>An additional free day of the agreed distribution (the Saturday of a 5×2): working on it is overtime, not rest worked (SUPUESTO of RN-041).</summary>
    NonWorkingDay,

    /// <summary>The designated weekly rest (art. 69): Sunday when it is free (art. 71), else the first free day of the week.</summary>
    RestDay,

    /// <summary>A mandatory rest day (RN-048) on a <see cref="Workday"/> or a <see cref="NonWorkingDay"/>; on a <see cref="RestDay"/> the day stays a rest day.</summary>
    Holiday,
}
