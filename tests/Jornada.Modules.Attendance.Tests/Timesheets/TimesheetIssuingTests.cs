using Jornada.Modules.Attendance.Domain.Timesheets;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>When the summary of a week is issued and for whom (RN-169, RN-241, D21, D37): the wait after the close, the keys of the company and the exempt.</summary>
public sealed class TimesheetIssuingTests
{
    private static readonly TimesheetWeek January = Week("2027-01-11");

    [Fact]
    public void The_summary_waits_the_hours_of_the_key_after_the_close_and_is_issued_at_their_last_instant()
    {
        // The week of 11 to 17 January 2027 closes on Monday 18 at 00:00 in Mexico City (06:00Z); with 24 hours it is due on Tuesday 19 at 06:00Z.
        var clock = new FakeClock(Utc("2027-01-17T12:00:00Z"));
        var verdicts = new List<TimesheetIssueVerdict>();
        foreach (var at in new[] { "2027-01-18T05:59:59.999Z", "2027-01-18T06:00:00Z", "2027-01-19T05:59:59.999Z", "2027-01-19T06:00:00Z", "2027-01-25T00:00:00Z" })
        {
            clock.Set(Utc(at));
            verdicts.Add(TimesheetIssuing.Decide(January, MexicoCity, Defaults, Subject(January), clock.GetCurrentInstant()));
        }

        verdicts.ShouldBe(
        [
            TimesheetIssueVerdict.NotYet,
            TimesheetIssueVerdict.NotYet,
            TimesheetIssueVerdict.NotYet,
            TimesheetIssueVerdict.Issue,
            TimesheetIssueVerdict.Issue,
        ]);
        TimesheetIssuing.IssueAt(January, MexicoCity, Defaults.DelayHours).ShouldBe(Utc("2027-01-19T06:00:00Z"));
    }

    [Theory]
    [InlineData(0, "2027-01-18T06:00:00Z")]
    [InlineData(6, "2027-01-18T12:00:00Z")]
    [InlineData(24, "2027-01-19T06:00:00Z")]
    public void The_wait_is_the_value_of_the_key_never_a_constant(int delayHours, string due)
    {
        var settings = new TimesheetSettings(enabled: true, delayHours, responseDays: 5);

        TimesheetIssuing.IssueAt(January, MexicoCity, delayHours).ShouldBe(Utc(due));
        TimesheetIssuing.Decide(January, MexicoCity, settings, Subject(January), Utc(due) - Duration.FromMilliseconds(1)).ShouldBe(TimesheetIssueVerdict.NotYet);
        TimesheetIssuing.Decide(January, MexicoCity, settings, Subject(January), Utc(due)).ShouldBe(TimesheetIssueVerdict.Issue);
    }

    [Fact]
    public void The_same_instant_issues_the_week_of_one_zone_and_not_yet_that_of_another()
    {
        var now = Utc("2027-01-19T06:00:00Z");

        TimesheetIssuing.Decide(January, Cancun, Defaults, Subject(January), now).ShouldBe(TimesheetIssueVerdict.Issue);
        TimesheetIssuing.Decide(January, MexicoCity, Defaults, Subject(January), now).ShouldBe(TimesheetIssueVerdict.Issue);
        TimesheetIssuing.Decide(January, Tijuana, Defaults, Subject(January), now).ShouldBe(TimesheetIssueVerdict.NotYet);
        TimesheetIssuing.IssueAt(January, Tijuana, Defaults.DelayHours).ShouldBe(Utc("2027-01-19T08:00:00Z"));
    }

    [Fact]
    public void The_wait_counts_elapsed_hours_when_the_offset_changes_after_a_week_that_starts_on_sunday()
    {
        // With L.week_start_day = Sunday the week of 31 October to 6 November 2027 closes on Sunday 7 at 00:00 in Tijuana (PDT, 07:00Z), and that night
        // Tijuana goes back to PST: 24 hours later is Sunday 23:00 local, not Monday 00:00.
        var week = TimesheetWeek.Starting(Date("2027-10-31"), IsoDayOfWeek.Sunday);

        week.Close(Tijuana).ShouldBe(Utc("2027-11-07T07:00:00Z"));
        var due = TimesheetIssuing.IssueAt(week, Tijuana, Defaults.DelayHours);
        due.ShouldBe(Utc("2027-11-08T07:00:00Z"));
        due.InZone(Tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 11, 7, 23, 0));
    }

    [Fact]
    public void A_company_that_turned_the_summary_off_issues_none_whatever_the_week()
    {
        var off = new TimesheetSettings(enabled: false, delayHours: 24, responseDays: 5);

        TimesheetIssuing.Decide(January, MexicoCity, off, Subject(January), Utc("2027-02-01T00:00:00Z")).ShouldBe(TimesheetIssueVerdict.Disabled);
        TimesheetIssuing.Decide(January, MexicoCity, off, Subject(January, static _ => (false, false)), Utc("2027-02-01T00:00:00Z"))
            .ShouldBe(TimesheetIssueVerdict.Disabled);
    }

    [Fact]
    public void A_week_without_any_date_of_labour_relation_has_no_summary()
    {
        TimesheetIssuing.Decide(January, MexicoCity, Defaults, Subject(January, static _ => (false, false)), Utc("2027-02-01T00:00:00Z"))
            .ShouldBe(TimesheetIssueVerdict.NoEmployment);

        // A date exempt without a labour relation is not a date of labour relation.
        TimesheetIssuing.Decide(January, MexicoCity, Defaults, Subject(January, static _ => (false, true)), Utc("2027-02-01T00:00:00Z"))
            .ShouldBe(TimesheetIssueVerdict.NoEmployment);
    }

    [Fact]
    public void A_worker_exempt_on_every_date_of_labour_relation_receives_no_summary_even_after_the_wait()
    {
        // Employed from Wednesday, and exempt on every date employed.
        var subject = Subject(January, date => (date >= Date("2027-01-13"), date >= Date("2027-01-13")));

        TimesheetIssuing.Decide(January, MexicoCity, Defaults, subject, Utc("2027-02-01T00:00:00Z")).ShouldBe(TimesheetIssueVerdict.Exempt);
        TimesheetIssuing.Decide(January, MexicoCity, Defaults, Subject(January, static _ => (true, true)), Utc("2027-02-01T00:00:00Z"))
            .ShouldBe(TimesheetIssueVerdict.Exempt);
    }

    [Fact]
    public void A_week_with_one_date_employed_and_not_exempt_is_summarized()
    {
        // Exempt until Saturday: Sunday alone is enough.
        var exemptUntilSaturday = Subject(January, date => (true, date < Date("2027-01-17")));
        // Hired on Sunday.
        var hiredOnSunday = Subject(January, date => (date == Date("2027-01-17"), false));
        // Left on Monday.
        var leftOnMonday = Subject(January, date => (date == Date("2027-01-11"), false));

        foreach (var subject in new[] { exemptUntilSaturday, hiredOnSunday, leftOnMonday })
        {
            TimesheetIssuing.Decide(January, MexicoCity, Defaults, subject, Utc("2027-01-19T06:00:00Z")).ShouldBe(TimesheetIssueVerdict.Issue);
            TimesheetIssuing.Decide(January, MexicoCity, Defaults, subject, Utc("2027-01-19T05:59:59.999Z")).ShouldBe(TimesheetIssueVerdict.NotYet);
        }
    }

    [Fact]
    public void The_issuing_reads_the_seven_dates_of_the_week_each_once()
    {
        var six = Subject(January).Take(6).ToList();
        var repeated = Subject(January).Take(6).Append(new TimesheetSubjectDay(Date("2027-01-11"), true, false)).ToList();
        var another = Subject(Week("2027-01-18"));

        foreach (var days in new[] { six, repeated, another })
        {
            Should.Throw<ArgumentException>(() => TimesheetIssuing.Decide(January, MexicoCity, Defaults, days, Utc("2027-02-01T00:00:00Z")));
        }
    }

    [Fact]
    public void The_keys_refuse_a_negative_wait_and_a_term_without_days()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new TimesheetSettings(enabled: true, delayHours: -1, responseDays: 5));
        Should.Throw<ArgumentOutOfRangeException>(() => new TimesheetSettings(enabled: true, delayHours: 24, responseDays: 0));
        Should.Throw<ArgumentOutOfRangeException>(() => TimesheetIssuing.IssueAt(January, MexicoCity, -1));
    }

    [Theory]
    [InlineData("2027-01-18T05:59:59.999Z", false)]
    [InlineData("2027-01-18T06:00:00Z", true)]
    [InlineData("2027-01-18T18:00:00Z", true)]
    [InlineData("2027-01-19T06:00:00Z", true)]
    [InlineData("2027-01-19T06:00:00.001Z", false)]
    [InlineData("2027-01-25T06:00:00Z", false)]
    public void A_summary_generated_within_the_window_after_the_close_is_in_time_and_one_outside_it_is_not(string generatedAt, bool inTime)
    {
        TimesheetIssuing.GeneratedInTime(January, MexicoCity, Utc(generatedAt), windowHours: 24).ShouldBe(inTime);
    }

    [Fact]
    public void The_window_is_an_argument_and_follows_the_zone_of_the_worker()
    {
        TimesheetIssuing.GeneratedInTime(January, MexicoCity, Utc("2027-01-18T18:00:00Z"), windowHours: 12).ShouldBeTrue();
        TimesheetIssuing.GeneratedInTime(January, MexicoCity, Utc("2027-01-18T18:00:00.001Z"), windowHours: 12).ShouldBeFalse();

        // 06:30Z is half an hour after the close in Mexico City and before the close in Tijuana.
        TimesheetIssuing.GeneratedInTime(January, MexicoCity, Utc("2027-01-18T06:30:00Z"), windowHours: 24).ShouldBeTrue();
        TimesheetIssuing.GeneratedInTime(January, Tijuana, Utc("2027-01-18T06:30:00Z"), windowHours: 24).ShouldBeFalse();
        Should.Throw<ArgumentOutOfRangeException>(() => TimesheetIssuing.GeneratedInTime(January, MexicoCity, Utc("2027-01-18T06:30:00Z"), -1));
    }
}
