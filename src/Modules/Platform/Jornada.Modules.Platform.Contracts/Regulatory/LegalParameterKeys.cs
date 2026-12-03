namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>The keys of 01 §5 that the code names. Only the names: their values always come from the catalogue (<see cref="ILegalParameters"/>).</summary>
public static class LegalParameterKeys
{
    /// <summary>Ordinary hours of a week (art. 59 LFT; 48 in 2026 down to 40 in 2030). Level M, lower is better.</summary>
    public const string WeeklyMaxOrdinaryHours = "weekly_max_ordinary_hours";

    /// <summary>Weekly cap of overtime paid double (art. 66). Level F.</summary>
    public const string OvertimeDoubleWeeklyCapHours = "overtime_double_weekly_cap_hours";

    /// <summary>Weekly cap of overtime paid triple (art. 68). Level F; null before 2026-05-01.</summary>
    public const string OvertimeTripleWeeklyCapHours = "overtime_triple_weekly_cap_hours";

    /// <summary>The first day of the week (RN-006). Level M, Monday by default.</summary>
    public const string WeekStartDay = "week_start_day";

    /// <summary>The rule of a week that crosses a change of version (RN-006). Level M, <c>most_favorable</c> by default.</summary>
    public const string WeekCrossingRule = "week_crossing_rule";

    /// <summary>The prefix of the rules of the days of mandatory rest of art. 74 (<c>holiday.new_year</c>…, 01 §5.4).</summary>
    public const string HolidayPrefix = "holiday.";
}
