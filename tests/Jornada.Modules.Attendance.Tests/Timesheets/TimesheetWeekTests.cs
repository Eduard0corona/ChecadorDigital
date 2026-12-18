using Jornada.Modules.Attendance.Domain.Timesheets;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The labour week of the summary (RN-006) and its close in the zone of the worker (D37), over the zones of TST-084 and their changes of offset.</summary>
public sealed class TimesheetWeekTests
{
    [Theory]
    [InlineData("2027-01-11", "2027-01-11")]
    [InlineData("2027-01-13", "2027-01-11")]
    [InlineData("2027-01-17", "2027-01-11")]
    [InlineData("2027-01-18", "2027-01-18")]
    public void A_week_from_monday_holds_a_date_from_its_monday_to_its_sunday(string day, string start)
    {
        var week = TimesheetWeek.Of(Date(day), IsoDayOfWeek.Monday);

        week.Start.ShouldBe(Date(start));
        week.End.ShouldBe(Date(start).PlusDays(6));
        week.End.DayOfWeek.ShouldBe(IsoDayOfWeek.Sunday);
        week.Dates.Count.ShouldBe(7);
        week.Contains(Date(day)).ShouldBeTrue();
    }

    [Fact]
    public void The_day_the_week_starts_on_comes_from_the_legal_parameter_not_from_the_calendar()
    {
        var week = TimesheetWeek.Of(Date("2027-01-13"), IsoDayOfWeek.Sunday);

        week.Start.ShouldBe(Date("2027-01-10"));
        week.End.ShouldBe(Date("2027-01-16"));
        week.Contains(Date("2027-01-17")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("2027-01-01", "2026-12-28", "2027-01-03")]
    [InlineData("2026-12-31", "2026-12-28", "2027-01-03")]
    [InlineData("2027-04-02", "2027-03-29", "2027-04-04")]
    public void A_week_that_crosses_a_month_or_a_year_keeps_its_seven_dates(string day, string start, string end)
    {
        var week = TimesheetWeek.Of(Date(day), IsoDayOfWeek.Monday);

        week.Start.ShouldBe(Date(start));
        week.End.ShouldBe(Date(end));
        week.Dates.ShouldBe(Enumerable.Range(0, 7).Select(Date(start).PlusDays));
    }

    [Fact]
    public void A_week_kept_by_its_start_must_start_on_the_day_of_the_parameter()
    {
        TimesheetWeek.Starting(Date("2027-01-11"), IsoDayOfWeek.Monday).Start.ShouldBe(Date("2027-01-11"));

        Should.Throw<ArgumentException>(() => TimesheetWeek.Starting(Date("2027-01-12"), IsoDayOfWeek.Monday));
        Should.Throw<ArgumentOutOfRangeException>(() => TimesheetWeek.Of(Date("2027-01-12"), IsoDayOfWeek.None));
    }

    [Fact]
    public void The_week_closes_at_midnight_after_its_sunday_on_the_wall_of_the_zone_of_the_worker()
    {
        var week = Week("2027-01-11");

        week.Close(Tijuana).ShouldBe(Utc("2027-01-18T08:00:00Z"));
        week.Close(MexicoCity).ShouldBe(Utc("2027-01-18T06:00:00Z"));
        week.Close(Cancun).ShouldBe(Utc("2027-01-18T05:00:00Z"));
    }

    [Theory]
    [InlineData("2027-03-08", "2027-03-15T07:00:00Z", 167)]
    [InlineData("2027-11-01", "2027-11-08T08:00:00Z", 169)]
    [InlineData("2027-01-11", "2027-01-18T08:00:00Z", 168)]
    public void A_week_of_the_border_that_changes_its_offset_lasts_one_hour_less_or_more_and_still_closes_at_midnight(string start, string close, int hours)
    {
        var week = Week(start);

        week.Close(Tijuana).ShouldBe(Utc(close));
        (week.Close(Tijuana) - Tijuana.AtStartOfDay(week.Start).ToInstant()).ShouldBe(Duration.FromHours(hours));
        week.Close(Tijuana).InZone(Tijuana).LocalDateTime.ShouldBe(week.End.PlusDays(1).AtMidnight());
    }

    [Fact]
    public void A_week_of_mexico_city_lasts_168_hours_all_year_because_the_zone_no_longer_changes_its_offset()
    {
        foreach (var start in new[] { "2027-03-08", "2027-03-29", "2027-10-25", "2027-11-01" })
        {
            var week = Week(start);
            (week.Close(MexicoCity) - MexicoCity.AtStartOfDay(week.Start).ToInstant()).ShouldBe(Duration.FromHours(168), start);
        }
    }
}
