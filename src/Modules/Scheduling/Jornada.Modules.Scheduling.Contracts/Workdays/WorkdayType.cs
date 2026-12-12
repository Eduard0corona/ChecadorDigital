namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>
/// The kind of a workday by art. 60 LFT (RN-045). Its daily maximum comes from <c>daily_max_hours.day</c>, <c>.night</c> and <c>.mixed</c> of the
/// catalog in force (RN-046), never from a constant.
/// </summary>
public enum WorkdayType
{
    /// <summary>No minute in the night window.</summary>
    Day,

    /// <summary>Every minute in the night window, or at least the threshold of a mixed workday (<c>mixed_night_threshold_hours</c>) of them.</summary>
    Night,

    /// <summary>Some minutes in the night window, fewer than the threshold of a mixed workday.</summary>
    Mixed,
}
