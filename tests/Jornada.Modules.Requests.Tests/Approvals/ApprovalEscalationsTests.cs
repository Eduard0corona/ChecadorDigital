using Jornada.Modules.Requests.Domain.Approvals;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

public sealed class ApprovalEscalationsTests
{
    private static readonly LocalDate RevolutionDay = new(2026, 11, 16);

    private static EscalationRule Business(int hours, params ApproverKind[] destinations) =>
        new(Duration.FromHours(hours), EscalationClock.Business, [.. destinations.Select(Spec)]);

    private static IEnumerable<Interval> Hours(Instant from) => NineToSix(MexicoCity).From(from);

    [Fact]
    public void RN_203_business_hours_skip_the_weekend_and_a_step_opened_out_of_hours_counts_from_the_next_stretch()
    {
        var rule = Business(4);

        var friday = rule.DueAfter(Local(MexicoCity, 2026, 12, 11, 16), Hours(Local(MexicoCity, 2026, 12, 11, 16)));
        var saturday = rule.DueAfter(Local(MexicoCity, 2026, 12, 12, 10), Hours(Local(MexicoCity, 2026, 12, 12, 10)));
        var natural = new EscalationRule(Duration.FromHours(4), EscalationClock.Natural, []).DueAfter(Local(MexicoCity, 2026, 12, 11, 16), []);

        friday.ShouldBe(Local(MexicoCity, 2026, 12, 14, 11));
        saturday.ShouldBe(Local(MexicoCity, 2026, 12, 14, 13));
        natural.ShouldBe(Local(MexicoCity, 2026, 12, 11, 20));
    }

    [Fact]
    public void RN_203_business_hours_skip_the_holidays_of_the_work_site_of_the_approver()
    {
        var rule = Business(48);
        var opened = Local(MexicoCity, 2026, 11, 13, 11);

        var withHoliday = rule.DueAfter(opened, NineToSix(MexicoCity, RevolutionDay).From(opened));
        var without = rule.DueAfter(opened, NineToSix(MexicoCity).From(opened));

        withHoliday.ShouldBe(Local(MexicoCity, 2026, 11, 23, 14));
        without.ShouldBe(Local(MexicoCity, 2026, 11, 20, 14));
    }

    [Fact]
    public void RN_203_business_hours_follow_the_zone_of_the_approver_across_a_change_of_offset()
    {
        var opened = Local(Tijuana, 2026, 3, 6, 17);

        var due = Business(2).DueAfter(opened, NineToSix(Tijuana).From(opened));

        opened.ShouldBe(Instant.FromUtc(2026, 3, 7, 1, 0), "Friday 17:00 in Tijuana is UTC−8");
        due.ShouldBe(Instant.FromUtc(2026, 3, 9, 17, 0), "Monday 10:00 in Tijuana is UTC−7 after the change of 8 March");
    }

    [Fact]
    public void A_stretch_over_a_change_of_offset_counts_the_real_hours_it_has()
    {
        IReadOnlyList<BusinessHoursRange> night = [new(new LocalTime(0, 0), new LocalTime(4, 0))];
        var sundays = new WeeklyBusinessHours(Tijuana, new Dictionary<IsoDayOfWeek, IReadOnlyList<BusinessHoursRange>> { [IsoDayOfWeek.Sunday] = night }, new HashSet<LocalDate>());

        var spring = sundays.From(Local(Tijuana, 2026, 3, 7, 12)).First();
        var autumn = sundays.From(Local(Tijuana, 2026, 10, 31, 12)).First();

        spring.Duration.ShouldBe(Duration.FromHours(3));
        autumn.Duration.ShouldBe(Duration.FromHours(5));
    }

    [Fact]
    public void RN_203_an_escalation_on_the_business_clock_always_falls_inside_business_hours_and_after_exactly_the_window()
    {
        var holidays = new HashSet<LocalDate> { RevolutionDay };
        var hours = NineToSix(MexicoCity, RevolutionDay);
        var first = Local(MexicoCity, 2026, 11, 6, 0);
        foreach (var window in new[] { 1, 4, 9, 48 })
        {
            for (var opened = first; opened < first + Duration.FromDays(16); opened += Duration.FromMinutes(97))
            {
                var due = Business(window).DueAfter(opened, hours.From(opened));

                due.ShouldBe(CountMinuteByMinute(opened, Duration.FromHours(window), holidays), $"{window} h from {opened}");
                var local = due!.Value.InZone(MexicoCity).LocalDateTime;
                local.DayOfWeek.ShouldNotBeOneOf(IsoDayOfWeek.Saturday, IsoDayOfWeek.Sunday);
                holidays.ShouldNotContain(local.Date);
                local.TimeOfDay.ShouldBeInRange(new LocalTime(9, 1), new LocalTime(18, 0));
            }
        }
    }

    [Fact]
    public void Business_time_without_enough_hours_has_no_instant_and_hours_out_of_order_are_refused()
    {
        var monday = Local(MexicoCity, 2026, 12, 14, 9);
        Interval[] twoHours = [new(monday, monday + Duration.FromHours(2))];
        Interval[] outOfOrder = [new(monday + Duration.FromHours(3), monday + Duration.FromHours(4)), new(monday, monday + Duration.FromHours(1))];

        BusinessTime.Advance(monday, Duration.FromHours(3), twoHours).ShouldBeNull();
        BusinessTime.Advance(monday, Duration.FromHours(2), twoHours).ShouldBe(monday + Duration.FromHours(2));
        Should.Throw<ArgumentException>(() => BusinessTime.Advance(monday, Duration.FromHours(2), outOfOrder));
    }

    [Fact]
    public void RN_203_a_late_permission_escalates_at_the_latest_an_hour_before_its_start_and_again_to_HR_and_never_decides()
    {
        // 07:00: a permission to arrive at 11:00; the route says two hours of natural clock, an hour before the start at the latest, then the manager of
        // the manager and then HR.
        var rule = new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [Spec(ApproverKind.ManagerOfManager), Spec(ApproverKind.HrOfScope)], Duration.FromHours(1));
        var created = Local(MexicoCity, 2026, 12, 14, 7);
        var start = Local(MexicoCity, 2026, 12, 14, 11);
        var clock = new FakeClock(created);
        var dueAt = rule.DueAfter(created, [], start)!.Value;
        var step = new EscalationState(StepStatus.Pending, dueAt, Manager(M), 0, []);

        dueAt.ShouldBe(Local(MexicoCity, 2026, 12, 14, 9));
        clock.Set(dueAt - Duration.FromMinutes(1));
        ApprovalEscalations.Evaluate(step, rule, clock.GetCurrentInstant(), Context(), [], Never, start).Verdict.ShouldBe(EscalationVerdict.NotDue);

        clock.Advance(Duration.FromMinutes(1));
        var first = ApprovalEscalations.Evaluate(step, rule, clock.GetCurrentInstant(), Context(), [], Never, start);
        first.ShouldBe(new EscalationOutcome(EscalationVerdict.Escalate, Manager(G, ApproverKind.ManagerOfManager), 1, Local(MexicoCity, 2026, 12, 14, 10)));

        clock.Set(first.NextDueAt!.Value);
        step = step with { DueAt = first.NextDueAt.Value, EscalationLevel = first.Level, EscalatedTo = [first.To!] };
        var second = ApprovalEscalations.Evaluate(step, rule, clock.GetCurrentInstant(), Context(), [], Never, start);
        second.ShouldBe(new EscalationOutcome(EscalationVerdict.Escalate, Assignment.Hr, 2, null));

        clock.Set(start);
        step = step with { EscalationLevel = second.Level, EscalatedTo = [first.To!, second.To!] };
        ApprovalEscalations.Evaluate(step, rule, clock.GetCurrentInstant(), Context(), [], Never, start).Verdict.ShouldBe(EscalationVerdict.NoDestinationLeft);
        ApprovalChain.Allows(step.Status, StepStatus.Approved, StepActor.System).ShouldBeFalse();
        ApprovalChain.Allows(step.Status, StepStatus.Rejected, StepActor.System).ShouldBeFalse();
    }

    [Fact]
    public void RN_203_a_permission_asked_for_less_than_the_lead_before_its_start_escalates_when_it_is_asked()
    {
        var rule = new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [Spec(ApproverKind.ManagerOfManager)], Duration.FromHours(1));
        var asked = Local(MexicoCity, 2026, 12, 14, 10, 30);

        rule.DueAfter(asked, [], Local(MexicoCity, 2026, 12, 14, 11)).ShouldBe(asked);
        rule.DueAfter(asked, [], Local(MexicoCity, 2026, 12, 15, 11)).ShouldBe(asked + Duration.FromHours(2));
        Should.Throw<ArgumentException>(() => rule.DueAfter(asked, []));
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("Rejected")]
    [InlineData("Skipped")]
    [InlineData("Cancelled")]
    [InlineData("Superseded")]
    public void RN_203_a_step_decided_or_closed_never_escalates(string status)
    {
        var due = Local(MexicoCity, 2026, 12, 14, 9);
        var step = new EscalationState(Enum.Parse<StepStatus>(status), due, Manager(M), 0, []);

        var outcome = ApprovalEscalations.Evaluate(step, Business(4, ApproverKind.ManagerOfManager), due + Duration.FromDays(3), Context(), [], Never);

        outcome.ShouldBe(new EscalationOutcome(EscalationVerdict.NotPending, null, 0, null));
    }

    [Fact]
    public void RN_203_an_escalation_to_someone_the_step_already_waits_for_is_skipped_for_the_next_destination()
    {
        var due = Local(MexicoCity, 2026, 12, 14, 9);
        var toManager = Business(4, ApproverKind.DirectManager, ApproverKind.HrOfScope);
        var withoutManager = Context(Chart((K, M)));

        var skipped = ApprovalEscalations.Evaluate(new EscalationState(StepStatus.Pending, due, Manager(M), 0, []), toManager, due, Context(), [], Never);
        var nobody = ApprovalEscalations.Evaluate(
            new EscalationState(StepStatus.Pending, due, Assignment.Hr, 0, []), Business(4, ApproverKind.ManagerOfManager, ApproverKind.HrOfScope), due, withoutManager, [], Never);

        skipped.ShouldBe(new EscalationOutcome(EscalationVerdict.Escalate, Assignment.Hr, 2, null));
        nobody.ShouldBe(new EscalationOutcome(EscalationVerdict.NoDestinationLeft, null, 0, null));
    }

    [Fact]
    public void RN_201_an_escalation_never_goes_to_the_requester_and_climbs_past_them()
    {
        var due = Local(MexicoCity, 2026, 12, 14, 9);
        var step = new EscalationState(StepStatus.Pending, due, Manager(M), 0, []);

        var outcome = ApprovalEscalations.Evaluate(step, Business(4, ApproverKind.ManagerOfManager), due, Context(requester: Person(G)), [], Never);

        outcome.ShouldBe(new EscalationOutcome(EscalationVerdict.Escalate, Manager(T, ApproverKind.ManagerOfManager), 1, null));
    }

    [Fact]
    public void RN_201_with_distinct_approvers_an_escalation_climbs_past_whoever_decided_an_earlier_level()
    {
        // G approved the first level by escalation; the second level waits for HR and escalates to the manager of the manager.
        var due = Local(MexicoCity, 2026, 12, 14, 9);
        var step = new EscalationState(StepStatus.Pending, due, Assignment.Hr, 0, []);
        var rule = Business(4, ApproverKind.ManagerOfManager);

        var distinct = ApprovalEscalations.Evaluate(step, rule, due, Context(), [Person(G)], Never);
        var relaxed = ApprovalEscalations.Evaluate(step, rule, due, Context(distinct: false), [Person(G)], Never);

        distinct.To.ShouldBe(Manager(T, ApproverKind.ManagerOfManager));
        relaxed.To.ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
    }

    [Fact]
    public void RN_203_the_next_escalation_counts_in_the_business_hours_and_the_zone_of_the_new_destination()
    {
        var due = Local(MexicoCity, 2026, 12, 14, 17);
        var step = new EscalationState(StepStatus.Pending, due, Manager(M), 0, []);
        IEnumerable<Interval> HoursOf(Assignment assignment, Instant from) =>
            (assignment.Approver?.Employee == G ? NineToSix(Tijuana) : NineToSix(MexicoCity)).From(from);

        var outcome = ApprovalEscalations.Evaluate(step, Business(2, ApproverKind.ManagerOfManager, ApproverKind.HrOfScope), due, Context(), [], HoursOf);

        outcome.To.ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
        outcome.NextDueAt.ShouldBe(Local(Tijuana, 2026, 12, 14, 17));
        outcome.NextDueAt.ShouldNotBe(Local(MexicoCity, 2026, 12, 15, 10));
    }

    [Fact]
    public void An_escalation_waits_a_positive_time_and_business_hours_are_a_week_of_stretches_in_order()
    {
        IReadOnlyList<BusinessHoursRange> overlapping = [new(new LocalTime(9, 0), new LocalTime(14, 0)), new(new LocalTime(13, 0), new LocalTime(18, 0))];

        Should.Throw<ArgumentException>(() => new EscalationRule(Duration.Zero, EscalationClock.Business, []));
        Should.Throw<ArgumentException>(() => new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [], Duration.FromHours(-1)));
        Should.Throw<ArgumentException>(() => new WeeklyBusinessHours(MexicoCity, new Dictionary<IsoDayOfWeek, IReadOnlyList<BusinessHoursRange>>(), new HashSet<LocalDate>()));
        Should.Throw<ArgumentException>(() =>
            new WeeklyBusinessHours(MexicoCity, new Dictionary<IsoDayOfWeek, IReadOnlyList<BusinessHoursRange>> { [IsoDayOfWeek.Monday] = overlapping }, new HashSet<LocalDate>()));
    }

    private static IEnumerable<Interval> Never(Assignment assignment, Instant from) => [];

    /// <summary>The oracle: the end of the minute in which <paramref name="window"/> of 09:00–18:00 on weekdays but holidays has passed, counted one by one.</summary>
    private static Instant CountMinuteByMinute(Instant from, Duration window, HashSet<LocalDate> holidays)
    {
        var left = (int)window.TotalMinutes;
        for (var minute = from; ; minute += Duration.FromMinutes(1))
        {
            var local = minute.InZone(MexicoCity).LocalDateTime;
            var counts = local.DayOfWeek <= IsoDayOfWeek.Friday && !holidays.Contains(local.Date) && local.Hour >= 9 && local.Hour < 18;
            if (counts && --left == 0)
            {
                return minute + Duration.FromMinutes(1);
            }
        }
    }
}
