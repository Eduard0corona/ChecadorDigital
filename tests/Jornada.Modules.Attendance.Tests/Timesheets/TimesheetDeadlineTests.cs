using Jornada.Modules.Attendance.Domain.Timesheets;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The term to answer a version (RN-169, D37): natural days from the delivery, to the end of the last one in the zone of the worker.</summary>
public sealed class TimesheetDeadlineTests
{
    [Theory]
    [InlineData("2026-11-09T00:00")]
    [InlineData("2026-11-09T09:00")]
    [InlineData("2026-11-09T23:59")]
    public void A_summary_delivered_on_monday_may_be_answered_until_the_end_of_saturday_whatever_the_hour(string delivered)
    {
        // 09 N-24 and UX-024: the week of 2 to 8 November, delivered on Monday the 9th: "Tienes hasta el sáb 14/11".
        var due = TimesheetDeadline.ResponseDue(At(delivered, MexicoCity), MexicoCity, 5);

        due.ShouldBe(At("2026-11-14T23:59:59.999", MexicoCity));
        due.InZone(MexicoCity).DayOfWeek.ShouldBe(IsoDayOfWeek.Saturday);
    }

    [Fact]
    public void The_natural_day_of_the_delivery_is_that_of_the_zone_of_the_worker_not_that_of_utc()
    {
        // 03:00Z on Tuesday is still Monday at 21:00 in Mexico City.
        var delivered = Utc("2027-01-19T03:00:00Z");

        TimesheetDeadline.ResponseDue(delivered, MexicoCity, 5).ShouldBe(At("2027-01-23T23:59:59.999", MexicoCity));
        TimesheetDeadline.ResponseDue(delivered, DateTimeZone.Utc, 5).ShouldBe(Utc("2027-01-24T23:59:59.999Z"));
    }

    [Fact]
    public void A_term_that_crosses_the_end_of_summer_time_ends_at_the_local_midnight_of_its_last_day()
    {
        // Tijuana goes back to PST on Sunday 7 November 2027 at 02:00: the term of a delivery on Tuesday 2 ends on Sunday 7 at 23:59:59.999 PST.
        var due = TimesheetDeadline.ResponseDue(At("2027-11-02T10:00", Tijuana), Tijuana, 5);

        due.ShouldBe(Utc("2027-11-08T07:59:59.999Z"));
        due.InZone(Tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 11, 7, 23, 59, 59, 999));
    }

    [Fact]
    public void A_term_that_crosses_the_start_of_summer_time_ends_at_the_local_midnight_of_its_last_day()
    {
        // Tijuana moves to PDT on Sunday 14 March 2027 at 02:00.
        var due = TimesheetDeadline.ResponseDue(At("2027-03-09T08:00", Tijuana), Tijuana, 5);

        due.ShouldBe(Utc("2027-03-15T06:59:59.999Z"));
        due.InZone(Tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 3, 14, 23, 59, 59, 999));
    }

    [Theory]
    [InlineData(1, "2027-01-19T23:59:59.999")]
    [InlineData(5, "2027-01-23T23:59:59.999")]
    [InlineData(7, "2027-01-25T23:59:59.999")]
    [InlineData(15, "2027-02-02T23:59:59.999")]
    public void The_days_are_the_value_of_the_key_never_a_constant(int responseDays, string due)
    {
        TimesheetDeadline.ResponseDue(At("2027-01-18T09:00", Cancun), Cancun, responseDays).ShouldBe(At(due, Cancun));
    }

    [Fact]
    public void The_term_is_open_up_to_its_last_millisecond_and_expires_at_the_next_one()
    {
        var due = TimesheetDeadline.ResponseDue(At("2027-01-18T09:00", MexicoCity), MexicoCity, 5);
        var clock = new FakeClock(At("2027-01-18T09:00", MexicoCity));
        var open = new List<bool>();
        foreach (var step in new[] { Duration.Zero, Duration.FromDays(5), due - clock.GetCurrentInstant() - Duration.FromDays(5), Duration.FromMilliseconds(1) })
        {
            clock.Advance(step);
            open.Add(TimesheetDeadline.IsOpen(due, clock.GetCurrentInstant()));
        }

        open.ShouldBe([true, true, true, false]);
        clock.GetCurrentInstant().ShouldBe(TimesheetDeadline.ExpiresAt(due));
        TimesheetDeadline.ExpiresAt(due).ShouldBe(At("2027-01-24T00:00", MexicoCity));
    }

    [Fact]
    public void A_term_without_days_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => TimesheetDeadline.ResponseDue(Utc("2027-01-18T15:00:00Z"), MexicoCity, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => TimesheetDeadline.ResponseDue(Utc("2027-01-18T15:00:00Z"), MexicoCity, -5));
    }
}
