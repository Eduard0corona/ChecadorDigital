using System.Globalization;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>Calendars and shifts written as local dates and times, for the tests of the grouping in workdays (RN-004, RN-005).</summary>
internal static class Calendars
{
    private static readonly LocalDatePattern Date = LocalDatePattern.Iso;
    private static readonly LocalDateTimePattern Local = LocalDateTimePattern.Create("uuuu-MM-dd'T'HH':'mm", CultureInfo.InvariantCulture);

    /// <summary>The values of the catalogue (03 §12.3): 240 min, 6 h, 4 h, 16 h and 60 s. In production they come from the policy in force.</summary>
    public static readonly WorkdayGroupingRules Rules =
        new(Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Punches.DuplicateWindow);

    public static LocalDate Day(string date) => Date.Parse(date).Value;

    /// <summary>A local time of a zone as an instant, resolved as RN-003 says.</summary>
    public static Instant At(string local, DateTimeZone zone) => ReferenceTime.InZone(Local.Parse(local).Value, zone).ToInstant();

    /// <summary>Scheduled hours with the segments given as local times of Mexico City (<c>("2027-01-18T22:00", "2027-01-19T06:00")</c>).</summary>
    public static ScheduledHours Shift(params (string Start, string End)[] segments) => Shift(Punches.MexicoCity, segments);

    /// <summary>Scheduled hours with the segments given as local times of a zone.</summary>
    public static ScheduledHours Shift(DateTimeZone zone, params (string Start, string End)[] segments)
    {
        var intervals = segments.Select(segment => new Interval(At(segment.Start, zone), At(segment.End, zone))).ToArray();
        var scheduled = intervals.Aggregate(Duration.Zero, static (total, interval) => total + interval.Duration);
        return new ScheduledHours(intervals, [], intervals, scheduled, Continuous: false);
    }

    /// <summary>The days of Mexico City from the day before <paramref name="first"/> to the day after <paramref name="last"/>, with the shifts given.</summary>
    public static WorkdayCalendar Around(string first, string last, params (string Date, ScheduledHours Shift)[] shifts) =>
        Around(Punches.MexicoCity, first, last, shifts);

    /// <summary>The days of a zone from the day before <paramref name="first"/> to the day after <paramref name="last"/>, with the shifts given.</summary>
    public static WorkdayCalendar Around(DateTimeZone zone, string first, string last, params (string Date, ScheduledHours Shift)[] shifts)
    {
        var byDate = shifts.ToDictionary(static shift => Day(shift.Date), static shift => shift.Shift);
        var days = new List<CalendarDay>();
        for (var date = Day(first).PlusDays(-1); date <= Day(last).PlusDays(1); date = date.PlusDays(1))
        {
            days.Add(new CalendarDay(date, zone, byDate.GetValueOrDefault(date)));
        }

        return WorkdayCalendar.Of(days);
    }
}
