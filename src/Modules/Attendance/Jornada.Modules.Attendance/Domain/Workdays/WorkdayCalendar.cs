using Jornada.Modules.Scheduling.Contracts;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>A day of the calendar of a worker, as the engine needs it to give each punch its workday (RN-002, RN-004).</summary>
/// <param name="Date">The date.</param>
/// <param name="Zone">The reference zone of the day (RN-002, already resolved by Scheduling: trip, telework location or work site).</param>
/// <param name="Scheduled">The scheduled hours of the day as UTC instants (RN-003); null on a day without them (rest, holiday or "sin horario").</param>
internal sealed record CalendarDay(LocalDate Date, DateTimeZone Zone, ScheduledHours? Scheduled)
{
    /// <summary>The day in its own zone: from its 00:00 to the 00:00 of the next date (RN-003 for a midnight that does not exist).</summary>
    public Interval LocalDay => new(Date.AtStartOfDayInZone(Zone).ToInstant(), Date.PlusDays(1).AtStartOfDayInZone(Zone).ToInstant());
}

/// <summary>
/// The consecutive days of a worker around a set of punches: RN-004 looks at the scheduled hours of the day before, the day and the day after the
/// local date of each punch, so the calendar covers one more day on each side.
/// </summary>
internal sealed class WorkdayCalendar
{
    private readonly CalendarDay[] days;

    private WorkdayCalendar(CalendarDay[] days) => this.days = days;

    /// <summary>The days, in order of date.</summary>
    public IReadOnlyList<CalendarDay> Days => days;

    /// <summary>A calendar of consecutive days.</summary>
    /// <exception cref="ArgumentException">There are no days, the dates are not consecutive, or a day has scheduled hours without segments.</exception>
    public static WorkdayCalendar Of(IEnumerable<CalendarDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var ordered = days.Select(static day => day ?? throw new ArgumentException("A calendar has no empty days.", nameof(days))).OrderBy(static day => day.Date).ToArray();
        if (ordered.Length == 0)
        {
            throw new ArgumentException("A calendar has at least one day.", nameof(days));
        }

        for (var i = 0; i < ordered.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(ordered[i].Zone, nameof(days));
            if (ordered[i].Scheduled is { Segments.Count: 0 })
            {
                throw new ArgumentException("Scheduled hours have at least one segment.", nameof(days));
            }

            if (i > 0 && ordered[i].Date != ordered[i - 1].Date.PlusDays(1))
            {
                throw new ArgumentException("The days of a calendar are consecutive, each once.", nameof(days));
            }
        }

        return new WorkdayCalendar(ordered);
    }

    /// <summary>
    /// The local date of an instant (the <c>d</c> of RN-004): the day whose own 00:00–24:00 contains it, the earliest when a change of zone between two
    /// days makes them overlap, and the previous one when it leaves the instant between them.
    /// </summary>
    /// <exception cref="ArgumentException">The calendar does not have the day before and the day after the local date of the instant.</exception>
    public int DayOf(Instant instant)
    {
        var found = -1;
        for (var i = 0; i < days.Length; i++)
        {
            var localDay = days[i].LocalDay;
            if (localDay.Contains(instant))
            {
                found = i;
                break;
            }

            if (localDay.Start <= instant)
            {
                found = i;
            }
        }

        if (found < 1 || found > days.Length - 2)
        {
            throw new ArgumentException("The calendar covers the day before and the day after the local date of each punch (RN-004).", nameof(instant));
        }

        return found;
    }

    /// <summary>The day at a position.</summary>
    public CalendarDay At(int index) => days[index];

    /// <summary>The day of a date, or null when the calendar does not cover it.</summary>
    public CalendarDay? Find(LocalDate date)
    {
        var index = Period.Between(days[0].Date, date, PeriodUnits.Days).Days;
        return index >= 0 && index < days.Length ? days[index] : null;
    }
}
