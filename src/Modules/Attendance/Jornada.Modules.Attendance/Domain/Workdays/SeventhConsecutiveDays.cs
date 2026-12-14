using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>What RN-050 reads of a workday: its date (RN-004), its <c>W_d</c> and its <c>RestDayWorkMinutes</c> (RN-049), in whole minutes.</summary>
/// <param name="WorkdayDate">The date of the workday.</param>
/// <param name="EffectiveMinutes"><c>W_d</c>.</param>
/// <param name="RestDayWorkMinutes"><c>RestDayWorkMinutes</c> (<see cref="WorkdayResult.RestDayWorkMinutes"/>).</param>
internal readonly record struct WorkedDay(LocalDate WorkdayDate, int EffectiveMinutes, int RestDayWorkMinutes)
{
    /// <summary>What RN-050 reads of a workday the engine calculated.</summary>
    public static WorkedDay Of(WorkdayResult workday)
    {
        ArgumentNullException.ThrowIfNull(workday);
        return new WorkedDay(workday.WorkdayDate, workday.Time.EffectiveMinutes, workday.RestDayWorkMinutes);
    }
}

/// <summary>A seventh consecutive day of RN-050: the alert <c>SeventhConsecutiveDay</c> on its date, and whether it carries <c>WorkedWithoutWeeklyRest</c>.</summary>
/// <param name="Date">The date (a <c>WorkdayDate</c>).</param>
/// <param name="WorkedWithoutWeeklyRest">
/// The flag of RN-050 (input of the payment of art. 73): false when a workday of that date already has <c>RestDayWorkMinutes</c>, which pays it.
/// </param>
internal sealed record SeventhConsecutiveDay(LocalDate Date, bool WorkedWithoutWeeklyRest);

/// <summary>
/// The seventh consecutive day of RN-050 (BLK-F2-003 part 3j; TST-019, the parts that are not alerts; NRM-033): pure, without I/O or clock.
/// <c>SUPUESTO</c> 102 and 103 of the note: it is calculated, not stored. The alert <c>SeventhConsecutiveDay</c> goes to <c>att.ComplianceAlert</c> and the
/// flag <c>WorkedWithoutWeeklyRest</c> has no column in 06 <c>att.WorkdayRecord</c>, so the recalculation does not call it yet; BLK-F2-011 does, with the
/// workdays of the run back to its first date.
/// </summary>
internal static class SeventhConsecutiveDays
{
    /// <summary>The days of a week (the calendar, not a legal value).</summary>
    public const int DaysPerWeek = 7;

    /// <summary>
    /// Every seventh date of each run of consecutive dates with <c>W_d &gt; 0</c> (any <c>DayKind</c>), in order. <c>SUPUESTO</c> 102: the run may last
    /// <c>7 − weekly_rest_days_per_6_worked</c> dates, as RN-047 counts it when a schedule is changed (BLK-F2-003 part 3f, "&gt; 6 días programados
    /// consecutivos"); with the value of the catalogue (1), the 7th date is RN-050's ("≥ 7 <c>WorkdayDate</c> consecutivas … en el 7º día"). The date
    /// after it starts a new count, so a run of 14 dates has two: the 7th and the 14th (<c>PREGUNTA ABIERTA</c> <c>PA-F2-003-28</c>). A date with two
    /// workdays (<c>DoubleShift</c>) counts once, worked when one of them has <c>W_d &gt; 0</c>.
    /// </summary>
    /// <param name="workdays">
    /// The workdays of a worker, in any order: every one of the run, back to a date without work, or the count starts at the first date given. A date not
    /// given is a date without work.
    /// </param>
    /// <param name="restDaysPerWeek"><c>L.weekly_rest_days_per_6_worked</c> in force (RN-041), from 1 to 6.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="restDaysPerWeek"/> is not between 1 and 6.</exception>
    public static IReadOnlyList<SeventhConsecutiveDay> Of(IEnumerable<WorkedDay> workdays, int restDaysPerWeek)
    {
        ArgumentNullException.ThrowIfNull(workdays);
        ArgumentOutOfRangeException.ThrowIfLessThan(restDaysPerWeek, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(restDaysPerWeek, DaysPerWeek - 1);
        var longestRun = DaysPerWeek - restDaysPerWeek;
        var worked = new SortedDictionary<LocalDate, bool>();
        foreach (var workday in workdays)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(workday.EffectiveMinutes, nameof(workdays));
            ArgumentOutOfRangeException.ThrowIfNegative(workday.RestDayWorkMinutes, nameof(workdays));
            if (workday.EffectiveMinutes > 0)
            {
                worked[workday.WorkdayDate] = worked.GetValueOrDefault(workday.WorkdayDate) || workday.RestDayWorkMinutes > 0;
            }
        }

        List<SeventhConsecutiveDay> sevenths = [];
        var run = 0;
        LocalDate? previous = null;
        foreach (var (date, restDayWork) in worked)
        {
            run = previous is { } before && before.PlusDays(1) == date ? run + 1 : 1;
            previous = date;
            if (run > longestRun)
            {
                sevenths.Add(new SeventhConsecutiveDay(date, WorkedWithoutWeeklyRest: !restDayWork));
                run = 0;
            }
        }

        return sevenths;
    }
}
