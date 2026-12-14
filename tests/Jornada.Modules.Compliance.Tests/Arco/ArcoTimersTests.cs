using Jornada.Modules.Compliance.Domain.Arco;
using NodaTime;
using static Jornada.Modules.Compliance.Tests.Arco.ArcoFixture;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// The deadlines of D56 and PRV-018 over business days (forward, preventive alert, determination, its one extension, execution) across weekends, holidays
/// and the change of year, and what a request needs on each day. The numbers are arguments (<see cref="ArcoFixture.D56"/>), never constants of the core.
/// </summary>
public sealed class ArcoTimersTests
{
    [Fact]
    public void Invariant_7_the_terms_are_arguments_checked_for_sense_not_constants()
    {
        D56.ShouldBe(new ArcoTerms(3, 15, 20, 15));
        Should.Throw<ArgumentOutOfRangeException>(() => new ArcoTerms(0, 15, 20, 15));
        Should.Throw<ArgumentOutOfRangeException>(() => new ArcoTerms(3, 0, 20, 15));
        Should.Throw<ArgumentOutOfRangeException>(() => new ArcoTerms(3, 15, 20, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => new ArcoTerms(3, 20, 20, 15), "an alert on the last day is no longer preventive");
        Should.Throw<ArgumentOutOfRangeException>(() => new ArcoTerms(20, 15, 20, 15), "the forward fits in the term to answer");

        // Another set of terms (a catalogue that changed) moves every deadline with it.
        ArcoTimers.Start(new LocalDate(2027, 1, 4), needsForward: true, new ArcoTerms(2, 10, 15, 10), Calendar)
            .ShouldBe(new ArcoDeadlines(new LocalDate(2027, 1, 4), new LocalDate(2027, 1, 6), new LocalDate(2027, 1, 18), new LocalDate(2027, 1, 25)));
    }

    [Fact]
    public void D56_PRV_018_the_alert_falls_on_business_day_15_and_the_answer_is_due_on_day_20_skipping_the_holiday_in_between()
    {
        ArcoTimers.Start(new LocalDate(2027, 1, 4), needsForward: false, D56, Calendar)
            .ShouldBe(new ArcoDeadlines(new LocalDate(2027, 1, 4), null, new LocalDate(2027, 1, 25), new LocalDate(2027, 2, 2)), "1 February 2027 is a holiday");
    }

    [Fact]
    public void D56_PRV_018_a_request_received_on_a_weekend_counts_from_the_next_business_day()
    {
        ArcoTimers.Start(new LocalDate(2027, 1, 9), needsForward: true, D56, Calendar)
            .ShouldBe(new ArcoDeadlines(new LocalDate(2027, 1, 9), new LocalDate(2027, 1, 13), new LocalDate(2027, 1, 29), new LocalDate(2027, 2, 8)));
    }

    [Fact]
    public void D56_PRV_021_the_forward_to_the_employer_skips_a_holiday_in_the_middle()
    {
        // Received by Jornada on Thursday 11 March 2027; Monday 15 March is a holiday.
        ArcoTimers.Start(new LocalDate(2027, 3, 11), needsForward: true, D56, Calendar).ForwardDue.ShouldBe(new LocalDate(2027, 3, 17));
    }

    [Fact]
    public void D56_PRV_018_the_deadlines_cross_the_year_with_the_holidays_of_both_and_fail_closed_without_the_second()
    {
        var deadlines = ArcoTimers.Start(new LocalDate(2026, 12, 14), needsForward: false, D56, Calendar);

        deadlines.PreventiveAlertOn.ShouldBe(new LocalDate(2027, 1, 6), "25 December 2026 and 1 January 2027 are holidays");
        deadlines.ResponseDue.ShouldBe(new LocalDate(2027, 1, 13));
        ArcoTimers.Extend(deadlines, D56, Calendar).ShouldBe(deadlines with
        {
            PreventiveAlertOn = new LocalDate(2027, 2, 4),
            ResponseDue = new LocalDate(2027, 2, 11),
        });
        Should.Throw<InvalidOperationException>(() => ArcoTimers.Start(new LocalDate(2026, 12, 14), false, D56, new BusinessCalendar([2026], [])));
    }

    [Fact]
    public void D56_the_extension_adds_a_term_as_long_as_the_first_with_its_own_alert_on_its_business_day_15()
    {
        var deadlines = ArcoTimers.Start(new LocalDate(2027, 1, 4), needsForward: false, D56, Calendar);
        var extended = ArcoTimers.Extend(deadlines, D56, Calendar);

        extended.ResponseDue.ShouldBe(new LocalDate(2027, 3, 2));
        extended.ResponseDue.ShouldBe(Calendar.BusinessDayAfter(deadlines.ReceivedOn, 2 * D56.ResponseBusinessDays));
        extended.PreventiveAlertOn.ShouldBe(new LocalDate(2027, 2, 23));
        extended.ReceivedOn.ShouldBe(deadlines.ReceivedOn);
    }

    [Fact]
    public void D56_the_execution_counts_its_15_business_days_from_the_determination()
    {
        var deadlines = ArcoTimers.Start(new LocalDate(2027, 1, 4), needsForward: false, D56, Calendar);

        ArcoTimers.Determine(deadlines, new LocalDate(2027, 2, 2), D56, Calendar).EffectDue.ShouldBe(new LocalDate(2027, 2, 23));
        ArcoTimers.Determine(deadlines, new LocalDate(2027, 3, 2), D56, Calendar).EffectDue.ShouldBe(new LocalDate(2027, 3, 24), "15 March is a holiday");
        ArcoTimers.Determine(deadlines, new LocalDate(2027, 1, 9), D56, Calendar).EffectDue
            .ShouldBe(new LocalDate(2027, 1, 29), "an answer on a Saturday counts from Monday");
    }

    [Fact]
    public void PRV_018_TST_074_U_the_alert_starts_on_day_15_and_the_request_is_overdue_the_day_after_day_20()
    {
        var request = InState(ArcoRequestStatus.InProgress);

        ArcoTimers.AlertsOn(request, new LocalDate(2027, 1, 22)).ShouldBe(ArcoAlerts.None, "business day 14");
        ArcoTimers.AlertsOn(request, new LocalDate(2027, 1, 25)).ShouldBe(ArcoAlerts.PreventiveAlert, "business day 15");
        ArcoTimers.AlertsOn(request, new LocalDate(2027, 2, 1)).ShouldBe(ArcoAlerts.PreventiveAlert, "a holiday keeps the alert");
        ArcoTimers.AlertsOn(request, new LocalDate(2027, 2, 2)).ShouldBe(ArcoAlerts.PreventiveAlert, "the last day to answer");
        ArcoTimers.AlertsOn(request, new LocalDate(2027, 2, 3)).ShouldBe(ArcoAlerts.ResponseOverdue);

        foreach (var closed in new[] { ArcoRequestStatus.Rejected, ArcoRequestStatus.Withdrawn, ArcoRequestStatus.Effected })
        {
            ArcoTimers.AlertsOn(InState(closed), new LocalDate(2027, 12, 31)).ShouldBe(ArcoAlerts.None, closed.ToString());
        }
    }

    [Fact]
    public void D56_an_extended_request_is_alerted_and_overdue_by_its_new_term_and_an_answered_one_by_its_execution()
    {
        var extended = InState(ArcoRequestStatus.Extended);
        ArcoTimers.AlertsOn(extended, new LocalDate(2027, 2, 3)).ShouldBe(ArcoAlerts.None, "the first term ran out, the extension runs");
        ArcoTimers.AlertsOn(extended, new LocalDate(2027, 2, 23)).ShouldBe(ArcoAlerts.PreventiveAlert);
        ArcoTimers.AlertsOn(extended, new LocalDate(2027, 3, 3)).ShouldBe(ArcoAlerts.ResponseOverdue);

        // Answered on Monday 4 January 2027: execution due on 25 January.
        var answered = InState(ArcoRequestStatus.Answered);
        answered.Deadlines.EffectDue.ShouldBe(new LocalDate(2027, 1, 25));
        ArcoTimers.AlertsOn(answered, new LocalDate(2027, 2, 3)).ShouldBe(ArcoAlerts.EffectOverdue, "the term to answer no longer matters");
        ArcoTimers.AlertsOn(answered, new LocalDate(2027, 1, 25)).ShouldBe(ArcoAlerts.None);
    }

    [Fact]
    public void PRV_021_a_forward_not_done_on_its_third_business_day_is_overdue_and_stops_being_once_done()
    {
        var request = Receive(JornadaDraft(), JornadaOperator);

        ArcoTimers.AlertsOn(request, new LocalDate(2027, 1, 7)).ShouldBe(ArcoAlerts.None);
        ArcoTimers.AlertsOn(request, new LocalDate(2027, 1, 8)).ShouldBe(ArcoAlerts.ForwardOverdue);
        ArcoTimers.AlertsOn(request, new LocalDate(2027, 1, 25)).ShouldBe(ArcoAlerts.ForwardOverdue | ArcoAlerts.PreventiveAlert);

        var forwarded = ArcoRequests.Forward(request, JornadaOperator, Instant.FromUtc(2027, 1, 8, 16, 0)).Request;
        ArcoTimers.AlertsOn(forwarded, new LocalDate(2027, 1, 8)).ShouldBe(ArcoAlerts.None, "late, but done; the record of the forward keeps its date");
    }
}
