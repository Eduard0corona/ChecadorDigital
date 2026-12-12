using Jornada.Modules.TimeTracking.Domain.Corrections;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// RN-163: the worker answers within <c>employee_response_days</c> natural days, to the end of the last one in their zone; the proposal becomes
/// <c>NoResponse</c> the millisecond after, and the reminders of <c>reminders_days_before</c> come at the start of the days before the last one.
/// </summary>
public sealed class CorrectionDeadlineTests
{
    private static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    [Fact]
    public void A_proposal_delivered_on_the_15th_may_be_answered_until_the_end_of_the_20th_as_the_example_of_07()
    {
        // 2027-01-15 18:10 in Mexico City.
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 16, 0, 10), MexicoCity, 5).ShouldBe(Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999));
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 15, 6, 0), MexicoCity, 5)
            .ShouldBe(Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999), "the first minute of the 15th gives the same day");
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 15, 5, 59), MexicoCity, 5)
            .ShouldBe(Instant.FromUtc(2027, 1, 20, 5, 59, 59) + Duration.FromMilliseconds(999), "the last minute of the 14th counts from the 14th");
    }

    [Fact]
    public void The_days_are_natural_days_in_the_zone_of_the_worker_also_across_a_change_of_hour()
    {
        var tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

        // 2027-03-12 10:00 in Tijuana (UTC-8); the clocks move forward on 2027-03-14, so the 15th ends at 07:00 UTC.
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 3, 12, 18, 0), tijuana, 3).ShouldBe(Instant.FromUtc(2027, 3, 16, 6, 59, 59) + Duration.FromMilliseconds(999));
        CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 16, 0, 10), MexicoCity, 1).ShouldBe(Instant.FromUtc(2027, 1, 17, 5, 59, 59) + Duration.FromMilliseconds(999), "the policy, not a constant");
    }

    [Fact]
    public void A_number_of_days_that_is_not_positive_is_a_mistake_of_the_caller()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => CorrectionDeadline.ResponseDue(Instant.FromUtc(2027, 1, 16, 0, 10), MexicoCity, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => CorrectionDeadline.ReminderAt(Due, -1));
    }

    [Fact]
    public void The_time_ends_the_millisecond_after_the_last_instant_the_worker_may_answer()
    {
        CorrectionDeadline.ExpiresAt(Due).ShouldBe(Instant.FromUtc(2027, 1, 21, 6, 0));
    }

    [Fact]
    public void The_reminders_come_at_the_start_of_the_days_before_the_last_one_earliest_first()
    {
        // Proposed on the 15th at 20:00 in Mexico City; the last day is the 20th: the 17th and the 19th at 00:00, and the last day itself for 0.
        var proposed = Instant.FromUtc(2027, 1, 16, 2, 0);
        CorrectionDeadline.Reminders(proposed, Due, [1, 3]).ShouldBe(
            [new CorrectionReminder(3, Instant.FromUtc(2027, 1, 17, 6, 0)), new CorrectionReminder(1, Instant.FromUtc(2027, 1, 19, 6, 0))]);
        CorrectionDeadline.ReminderAt(Due, 0).ShouldBe(Instant.FromUtc(2027, 1, 20, 6, 0));
        CorrectionDeadline.Reminders(proposed, Due, []).ShouldBeEmpty("the policy may ask for none");
        CorrectionDeadline.Reminders(proposed, Due, [3, 3]).ShouldHaveSingleItem().DaysBefore.ShouldBe(3);
    }

    [Fact]
    public void A_reminder_that_would_come_before_the_proposal_or_at_its_instant_is_left_out()
    {
        // Proposed on the 17th at 00:00 in Mexico City with the time of the 15th: the reminder of 3 days would be at that very instant, and the one of 5
        // before it.
        var proposed = Instant.FromUtc(2027, 1, 17, 6, 0);
        CorrectionDeadline.Reminders(proposed, Due, [5, 3, 1]).ShouldBe([new CorrectionReminder(1, Instant.FromUtc(2027, 1, 19, 6, 0))]);
        CorrectionDeadline.Reminders(proposed - Duration.FromMilliseconds(1), Due, [3]).ShouldHaveSingleItem().DaysBefore.ShouldBe(3);
    }

    [Fact]
    public void Across_a_change_of_hour_the_reminders_count_whole_days_back_from_the_deadline_so_they_come_an_hour_off_midnight()
    {
        var tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

        // Proposed on 2027-03-10 at 10:00 in Tijuana (UTC-8) with 5 days: the last day is the 15th, which ends at 07:00 UTC (UTC-7 since the 14th).
        var proposed = Instant.FromUtc(2027, 3, 10, 18, 0);
        var due = CorrectionDeadline.ResponseDue(proposed, tijuana, 5);
        due.ShouldBe(Instant.FromUtc(2027, 3, 16, 6, 59, 59) + Duration.FromMilliseconds(999));

        // The last day itself starts at its midnight; the days before the change of hour are whole days of 24 hours back (the SUPUESTO of ReminderAt), so
        // the reminder of 1 day comes at 23:00 of the 13th and the one of 3 days at 23:00 of the 11th, in Tijuana.
        CorrectionDeadline.ReminderAt(due, 0).ShouldBe(Instant.FromUtc(2027, 3, 15, 7, 0));
        CorrectionDeadline.ReminderAt(due, 0).InZone(tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 3, 15, 0, 0));
        CorrectionDeadline.Reminders(proposed, due, [1, 3]).ShouldBe(
            [new CorrectionReminder(3, Instant.FromUtc(2027, 3, 12, 7, 0)), new CorrectionReminder(1, Instant.FromUtc(2027, 3, 14, 7, 0))]);
        CorrectionDeadline.ReminderAt(due, 3).InZone(tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 3, 11, 23, 0));
        CorrectionDeadline.ReminderAt(due, 1).InZone(tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 3, 13, 23, 0));
    }

    // The deadline of a proposal of the 15th in Mexico City: the end of the 20th.
    private static Instant Due => Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999);
}
