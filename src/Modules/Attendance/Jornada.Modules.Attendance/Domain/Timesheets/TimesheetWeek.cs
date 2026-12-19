using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>
/// The labour week of a weekly summary (RN-006, RN-169; 06 ENT-Timesheet <c>WeekStart</c>): seven dates from <see cref="Start"/>, the day of the week that
/// <c>L.week_start_day</c> gives (Monday by default, 01 NRM-025). A workday belongs to the week of its <c>WorkdayDate</c> (RN-006), so a night shift that
/// starts on the last date is of this week even when it ends after the close.
/// </summary>
internal sealed record TimesheetWeek
{
    /// <summary>The dates of a week (the calendar, not a legal value).</summary>
    public const int DayCount = 7;

    private TimesheetWeek(LocalDate start) => Start = start;

    /// <summary>The first date (<c>WeekStart</c>).</summary>
    public LocalDate Start { get; }

    /// <summary>The last date (<c>WeekStart + 6</c>).</summary>
    public LocalDate End => Start.PlusDays(DayCount - 1);

    /// <summary>The seven dates, in order.</summary>
    public IReadOnlyList<LocalDate> Dates => [.. Enumerable.Range(0, DayCount).Select(Start.PlusDays)];

    /// <summary>
    /// The week of <paramref name="day"/>: <c>WeekStart(d) = d − ((weekday(d) − L.week_start_day) mod 7)</c> (RN-006). A week that crosses a month or a
    /// year keeps its seven dates (28-dic-2026 to 3-ene-2027).
    /// </summary>
    /// <param name="day">A date of the week (a <c>WorkdayDate</c>).</param>
    /// <param name="weekStartDay"><c>L.week_start_day</c> in force (RN-006), from the <c>RegulatoryParameterSet</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="weekStartDay"/> is not a day of the week.</exception>
    public static TimesheetWeek Of(LocalDate day, IsoDayOfWeek weekStartDay)
    {
        CheckDay(weekStartDay);
        var back = ((int)day.DayOfWeek - (int)weekStartDay + DayCount) % DayCount;
        return new TimesheetWeek(day.PlusDays(-back));
    }

    /// <summary>The week that starts on <paramref name="start"/>, as 06 keeps it (<c>WeekStart</c>).</summary>
    /// <param name="start">The first date.</param>
    /// <param name="weekStartDay"><c>L.week_start_day</c> in force (RN-006).</param>
    /// <exception cref="ArgumentException"><paramref name="start"/> is not a <paramref name="weekStartDay"/>.</exception>
    public static TimesheetWeek Starting(LocalDate start, IsoDayOfWeek weekStartDay)
    {
        CheckDay(weekStartDay);
        return start.DayOfWeek == weekStartDay
            ? new TimesheetWeek(start)
            : throw new ArgumentException($"A week of {weekStartDay} starts on a {weekStartDay}, not on a {start.DayOfWeek}.", nameof(start));
    }

    /// <summary>Whether <paramref name="date"/> is one of the seven dates.</summary>
    /// <param name="date">The date.</param>
    public bool Contains(LocalDate date) => date >= Start && date <= End;

    /// <summary>
    /// The close of the week in <paramref name="zone"/> (D37 "cierre de la semana laboral"): the first instant of the date after its last one, so a week
    /// that holds a change of offset lasts 167 or 169 hours and its close is midnight on the wall of the zone.
    /// </summary>
    /// <param name="zone">
    /// The IANA zone of reference of the worker (05 §9.2 <c>IssueTimesheetsJob</c>: "en la zona de referencia de cada trabajador"). <c>SUPUESTO:</c> the
    /// caller gives the zone of reference (RN-002) of the last date of the week; while a trip does not move it (BLK-F2), that is the zone of the work site.
    /// </param>
    public Instant Close(DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return zone.AtStartOfDay(Start.PlusDays(DayCount)).ToInstant();
    }

    private static void CheckDay(IsoDayOfWeek day)
    {
        if (day is < IsoDayOfWeek.Monday or > IsoDayOfWeek.Sunday)
        {
            throw new ArgumentOutOfRangeException(nameof(day), day, "A day of the week, Monday to Sunday.");
        }
    }
}
