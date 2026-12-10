using Jornada.Modules.Reporting.Domain.Dashboards;
using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Dashboards;

/// <summary>The board of today (MET-005, UX-050): the state of each person, the order by urgency and the counters, with null for what has no source.</summary>
public sealed class PresenceClassifierTests
{
    private static readonly Instant NightShift = At(2027, 3, 10, 22);

    private static readonly Duration Tolerance = Duration.FromMinutes(10);

    [Fact]
    public void The_shift_of_22_00_with_40_scheduled_at_22_15_has_35_present_and_5_without_registering_first_in_the_list()
    {
        // RF-REP-001 CA1 adapted (DD-3): the 2 "con aviso pendiente" of 04 need the notices of BLK-F2-005, so here they did not register either.
        var people = Enumerable.Range(0, 40).Select(index => index switch
        {
            < 30 => Person(index, LiveWorkState.Working, firstClockIn: NightShift - Duration.FromMinutes(5)),
            < 35 => Person(index, LiveWorkState.OnBreak, firstClockIn: NightShift),
            _ => Person(index, LiveWorkState.Off),
        }).ToList();
        var now = NightShift + Duration.FromMinutes(15);

        var counters = PresenceClassifier.Count(people, now, shiftChosen: true);
        var list = PresenceClassifier.Order(people, now);

        counters.Scheduled.ShouldBe(40);
        counters.Present.ShouldBe(35);
        counters.Working.ShouldBe(30);
        counters.OnBreak.ShouldBe(5);
        counters.NotRegistered.ShouldBe(5);
        counters.PresenceRate.Value.ShouldBe(0.875m);
        list.Take(5).ShouldAllBe(static entry => entry.State == PresenceState.NotRegistered);
        list.Skip(5).ShouldAllBe(static entry => entry.State != PresenceState.NotRegistered);
    }

    [Fact]
    public void The_counters_without_a_source_are_null_never_zero()
    {
        var counters = PresenceClassifier.Count([Person(0, LiveWorkState.Working, firstClockIn: NightShift)], NightShift, shiftChosen: true);

        counters.Late.ShouldBeNull();
        counters.LateNoticePending.ShouldBeNull();
        counters.JustifiedAbsent.ShouldBeNull();
        counters.OnTrip.ShouldBeNull();
        counters.Alerts.ShouldBeNull();
        counters.Remote.ShouldBe(0);
        counters.UnderReview.ShouldBe(0);
    }

    [Fact]
    public void Without_a_ClockIn_a_person_is_pending_up_to_the_start_plus_the_tolerance_and_without_registering_after_it_never_absent()
    {
        var person = Person(0, LiveWorkState.Off);

        PresenceClassifier.Classify(person, NightShift + Tolerance).ShouldBe(PresenceState.Pending);
        PresenceClassifier.Classify(person, NightShift + Tolerance + Duration.FromSeconds(1)).ShouldBe(PresenceState.NotRegistered);
        PresenceClassifier.Classify(person, NightShift + Duration.FromHours(8)).ShouldBe(PresenceState.NotRegistered);
        PresenceClassifier.Classify(person with { ExpectedStart = null }, NightShift + Duration.FromHours(8)).ShouldBe(PresenceState.Pending);
        // "Sin registro", never "Falta" (S3): the board has no state of absence at all.
        Enum.GetNames<PresenceState>().ShouldNotContain(static name => name.Contains("Absen", StringComparison.Ordinal));
    }

    [Fact]
    public void Who_left_finished_and_who_is_not_scheduled_and_not_in_is_not_scheduled()
    {
        PresenceClassifier.Classify(Person(0, LiveWorkState.Off, firstClockIn: NightShift), NightShift + Duration.FromHours(9))
            .ShouldBe(PresenceState.Finished);
        PresenceClassifier.Classify(Person(0, LiveWorkState.Off) with { Scheduled = false }, NightShift + Duration.FromHours(1))
            .ShouldBe(PresenceState.NotScheduled);
        PresenceClassifier.Classify(Person(0, LiveWorkState.Working) with { Scheduled = false }, NightShift).ShouldBe(PresenceState.Working);
    }

    [Fact]
    public void Someone_working_without_a_schedule_is_present_but_outside_the_rate_and_without_a_chosen_shift_only_the_starts_that_came_count()
    {
        var people = new[]
        {
            Person(0, LiveWorkState.Working, firstClockIn: NightShift),
            Person(1, LiveWorkState.Working, firstClockIn: NightShift) with { Scheduled = false, ExpectedStart = null },
            Person(2, LiveWorkState.Off) with { ExpectedStart = NightShift + Duration.FromHours(2) },
        };

        var counters = PresenceClassifier.Count(people, NightShift + Duration.FromMinutes(30), shiftChosen: false);
        var whole = PresenceClassifier.Count(people, NightShift + Duration.FromMinutes(30), shiftChosen: true);

        counters.Scheduled.ShouldBe(1);
        counters.Present.ShouldBe(2);
        counters.PresenceRate.Numerator.ShouldBe(1);
        counters.PresenceRate.Denominator.ShouldBe(1);
        whole.Scheduled.ShouldBe(2);
        whole.PresenceRate.Denominator.ShouldBe(2);
    }

    [Fact]
    public void Remote_counts_the_scheduled_and_present_in_telework_and_under_review_counts_people_and_both_are_null_without_their_source()
    {
        var people = new[]
        {
            Person(0, LiveWorkState.Working, firstClockIn: NightShift) with { WorkMode = WorkMode.Remote, PunchesUnderReview = 2 },
            Person(1, LiveWorkState.Off) with { WorkMode = WorkMode.Remote },
            Person(2, LiveWorkState.Off) with { Scheduled = false, WorkMode = WorkMode.Remote },
        };

        var counters = PresenceClassifier.Count(people, NightShift + Duration.FromMinutes(30), shiftChosen: true);
        var withoutSources = PresenceClassifier.Count(
            [Person(0, LiveWorkState.Working) with { WorkMode = null, PunchesUnderReview = null }], NightShift, shiftChosen: true);

        counters.Remote.ShouldBe(2);
        counters.UnderReview.ShouldBe(1);
        withoutSources.Remote.ShouldBeNull();
        withoutSources.UnderReview.ShouldBeNull();
    }

    [Fact]
    public void The_order_does_not_depend_on_the_order_of_the_input()
    {
        // Workers 2, 5 and 6 share the state and the expected start (22:00), as the people of a shift do: only the tie by person tells them apart, and the
        // input has them out of that order both ways (MINOR of the review of #316).
        var people = new[]
        {
            Person(6, LiveWorkState.Off),
            Person(3, LiveWorkState.Off, firstClockIn: NightShift),
            Person(1, LiveWorkState.Working, firstClockIn: NightShift),
            Person(0, LiveWorkState.Off) with { ExpectedStart = NightShift - Duration.FromHours(1) },
            Person(2, LiveWorkState.Off),
            Person(4, LiveWorkState.Off) with { Scheduled = false },
            Person(5, LiveWorkState.Off),
        };
        var now = NightShift + Duration.FromMinutes(30);

        var forward = PresenceClassifier.Order(people, now);
        var backward = PresenceClassifier.Order(people.Reverse(), now);

        forward.Select(static entry => entry.State).ShouldBe(
        [
            PresenceState.NotRegistered, PresenceState.NotRegistered, PresenceState.NotRegistered, PresenceState.NotRegistered, PresenceState.Working,
            PresenceState.Finished, PresenceState.NotScheduled,
        ]);
        forward.Select(static entry => entry.Person.Employee).ShouldBe([Worker(0), Worker(2), Worker(5), Worker(6), Worker(1), Worker(3), Worker(4)]);
        backward.Select(static entry => entry.Person.Employee).ShouldBe([Worker(0), Worker(2), Worker(5), Worker(6), Worker(1), Worker(3), Worker(4)]);
        backward.ShouldBe(forward);
    }

    private static PresenceInput Person(int index, LiveWorkState state, Instant? firstClockIn = null) =>
        new(Worker(index), Scheduled: true, NightShift, Tolerance, state, firstClockIn, WorkMode.OnSite, PunchesUnderReview: 0);
}
