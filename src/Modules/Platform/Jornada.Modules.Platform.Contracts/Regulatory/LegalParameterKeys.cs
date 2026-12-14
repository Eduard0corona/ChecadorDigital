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

    /// <summary>Days of vacation by year of seniority (art. 76). Level M, higher is better; a table, not a number (<c>{"1":12,…,"thereafter":{…}}</c>).</summary>
    public const string VacationDaysBySeniority = "vacation_days_by_seniority";

    /// <summary>The reference of the general provisions of the STPS (DOF, date); null while they do not exist (01 §5.3, RN-240). Level S.</summary>
    public const string StpsRulesVersion = "stps_rules_version";

    /// <summary>The date from which registration is enforceable by default (2027-01-01, SUPUESTO of 01 §5.3; RN-240). Level S.</summary>
    public const string RegistrationMandatoryFrom = "registration_mandatory_from";

    /// <summary>The size bands of the instrument and the enforceable date of each (RN-240); null while the instrument does not exist. Level S.</summary>
    public const string RegistrationSizeBandSchedule = "registration_size_band_schedule";

    /// <summary>The exemptions of the instrument, each with its legal basis (RN-241); null while it does not exist. Level S.</summary>
    public const string RegistrationExemptions = "registration_exemptions";

    /// <summary>The concepts a record must have (RN-242; <c>["start","end"]</c> by default). Level S.</summary>
    public const string RegistrationMinFields = "registration_min_fields";

    /// <summary>The days of grace after the enforceable date (RN-243); null without grace. Level S.</summary>
    public const string RegistrationGracePeriodDays = "registration_grace_period_days";

    /// <summary>
    /// The official template of the export for the authority (RN-242, RF-AUT-006): <c>null</c> for the own format, or the code of a template as a string
    /// (<c>"STPS-2027"</c>). Level S.
    /// </summary>
    public const string AuthorityExportFormat = "authority_export_format";

    /// <summary>The night window of art. 60 (<c>{"from":"20:00","to":"06:00"}</c>; RN-045). Level F.</summary>
    public const string ShiftWindowNight = "shift_window.night";

    /// <summary>The night hours from which a workday is night instead of mixed (art. 60; 3.5; RN-045). Level F.</summary>
    public const string MixedNightThresholdHours = "mixed_night_threshold_hours";

    /// <summary>The longest daily workday of a day workday (art. 61; 8 h; RN-047). Level M, lower is better.</summary>
    public const string DailyMaxHoursDay = "daily_max_hours.day";

    /// <summary>The longest daily workday of a night workday (art. 61; 7 h; RN-047). Level M, lower is better.</summary>
    public const string DailyMaxHoursNight = "daily_max_hours.night";

    /// <summary>The longest daily workday of a mixed workday (art. 61; 7.5 h; RN-047). Level M, lower is better.</summary>
    public const string DailyMaxHoursMixed = "daily_max_hours.mixed";

    /// <summary>The longest daily workday of a worker under 16 (art. 177; 6 h; RN-046). Level F.</summary>
    public const string MinorsUnder16DailyMaxHours = "minors_u16_daily_max_hours";

    /// <summary>The longest period of work of a worker under 16 (art. 177; 3 h; RN-051). Level F.</summary>
    public const string MinorsUnder16MaxPeriodHours = "minors_u16_max_period_hours";

    /// <summary>The shortest rest between two periods of work of a worker under 16 (art. 177; 1 h; RN-051). Level F.</summary>
    public const string MinorsUnder16MinRestHours = "minors_u16_min_rest_hours";

    /// <summary>Whether a worker under 18 may work overtime (art. 5 fr. IV and 178; false; RN-051). Level F.</summary>
    public const string MinorsOvertimeAllowed = "minors_overtime_allowed";

    /// <summary>Whether a worker under 18 may work on Sundays and on days of mandatory rest (art. 178; false; RN-051). Level F.</summary>
    public const string MinorsSundayHolidayWorkAllowed = "minors_sunday_holiday_work_allowed";

    /// <summary>The shortest rest of a continuous workday, in minutes (art. 63; 30; RN-047). Level M, higher is better.</summary>
    public const string MinBreakContinuousShiftMinutes = "min_break_continuous_shift_minutes";

    /// <summary>The designated rest days of each week (art. 69; 1; RN-041, RN-047). Level M, higher is better.</summary>
    public const string WeeklyRestDaysPer6Worked = "weekly_rest_days_per_6_worked";

    /// <summary>The prefix of the rules of the days of mandatory rest of art. 74 (<c>holiday.new_year</c>…, 01 §5.4).</summary>
    public const string HolidayPrefix = "holiday.";
}
