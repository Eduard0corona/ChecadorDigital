using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The counts of the punches of a date and the live presence (BLK-F1-032 part 32b-2; 04 §2.2, MET-005, MET-041): what <see cref="PunchTallying"/> makes of the
/// rows the queries read. The reads themselves, over SQL and RLS, live in tests/Jornada.IntegrationTests (PunchCountsAndPresenceTests).
/// </summary>
public sealed class PunchTallyingTests
{
    private static readonly LocalDate Fifteenth = new(2027, 1, 15);

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("00000000-0000-0000-0000-00000000000a"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("00000000-0000-0000-0000-00000000000b"));

    private static readonly EmployeeId Caro = EmployeeId.From(Guid.Parse("00000000-0000-0000-0000-00000000000c"));

    [Fact]
    public void The_counts_go_by_the_status_in_force_and_add_the_initial_review_and_the_punches_of_a_correction_on_top()
    {
        var counts = PunchTallying.Count(
        [
            Counted(PunchStatus.Valid, PunchStatus.Valid),
            Counted(PunchStatus.Valid, PunchStatus.UnderReview),
            Counted(PunchStatus.UnderReview, PunchStatus.UnderReview),
            Counted(PunchStatus.Invalidated, PunchStatus.Valid),
            Counted(PunchStatus.Valid, PunchStatus.Valid, byCorrection: true),
        ]);

        counts.ShouldBe(new PunchCounts(Total: 5, Valid: 3, UnderReview: 1, InitialUnderReview: 2, Invalidated: 1, ByCorrection: 1));
        (counts.Valid + counts.UnderReview + counts.Invalidated).ShouldBe(counts.Total, "every punch has exactly one status in force");
    }

    [Fact]
    public void A_date_without_punches_counts_real_zeros_and_a_status_06_does_not_have_is_not_counted_as_any()
    {
        PunchTallying.Count([]).ShouldBe(PunchCounts.None);
        PunchCounts.None.ShouldBe(new PunchCounts(0, 0, 0, 0, 0, 0));

        Should.Throw<InvalidOperationException>(() => PunchTallying.Count([Counted((PunchStatus)99, PunchStatus.Valid)]));
    }

    [Fact]
    public void Every_date_asked_comes_back_with_the_punches_found_among_its_ids_each_once_and_an_id_not_found_counts_nowhere()
    {
        var valid = Counted(PunchStatus.Valid, PunchStatus.Valid);
        var review = Counted(PunchStatus.UnderReview, PunchStatus.UnderReview);
        var invalidated = Counted(PunchStatus.Invalidated, PunchStatus.Valid);
        var foreign = Guid.NewGuid();
        var found = new[] { valid, review, invalidated }.ToDictionary(static punch => punch.PunchId);

        var counts = PunchTallying.ByDate(
            new Dictionary<LocalDate, IReadOnlyCollection<Guid>>
            {
                [Fifteenth] = [valid.PunchId, review.PunchId, valid.PunchId, foreign],
                [Fifteenth.PlusDays(1)] = [invalidated.PunchId],
                [Fifteenth.PlusDays(2)] = [],
                [Fifteenth.PlusDays(3)] = [foreign],
            },
            found);

        counts.Keys.Order().ShouldBe([Fifteenth, Fifteenth.PlusDays(1), Fifteenth.PlusDays(2), Fifteenth.PlusDays(3)]);
        counts[Fifteenth].ShouldBe(new PunchCounts(2, 1, 1, 1, 0, 0), "the repeated id once; the id of another worker or tenant nowhere");
        counts[Fifteenth.PlusDays(1)].ShouldBe(new PunchCounts(1, 0, 0, 0, 1, 0));
        counts[Fifteenth.PlusDays(2)].ShouldBe(PunchCounts.None);
        counts[Fifteenth.PlusDays(3)].ShouldBe(PunchCounts.None, "an id that is not a punch of the worker in the tenant tells nothing");
        PunchTallying.ByDate(new Dictionary<LocalDate, IReadOnlyCollection<Guid>>(), found).ShouldBeEmpty();
    }

    [Fact]
    public void The_window_of_a_date_holds_every_instant_of_that_date_in_every_zone_and_nothing_a_day_beyond()
    {
        var window = PunchTallying.Window(Fifteenth);

        window.Start.ShouldBe(Instant.FromUtc(2027, 1, 14, 10, 0), "the start of the date at UTC+14");
        window.End.ShouldBe(Instant.FromUtc(2027, 1, 16, 12, 0), "the start of the next date at UTC−12");
        foreach (var id in JornadaTzdb.Provider.Ids)
        {
            var zone = JornadaTzdb.Provider[id];
            window.Contains(Fifteenth.AtStartOfDayInZone(zone).ToInstant()).ShouldBeTrue(id);
            window.Contains(Fifteenth.PlusDays(1).AtStartOfDayInZone(zone).ToInstant() - Duration.Epsilon).ShouldBeTrue(id);
        }
    }

    [Fact]
    public void The_live_state_is_the_stored_one_until_the_open_workday_closes_without_its_exit_and_off_for_a_worker_without_one()
    {
        var asOf = Instant.FromUtc(2027, 1, 15, 20, 0);

        var presence = PunchTallying.Presence(
            [Ana, Beto, Caro, Beto],
            [
                new StoredWorkState(Ana, WorkState.Working, asOf + Duration.FromHours(1)),
                new StoredWorkState(Beto, WorkState.OnBreak, asOf),
            ],
            [],
            Fifteenth,
            asOf);

        presence.Select(static row => row.Employee).ShouldBe([Ana, Beto, Caro], "each worker once, in the order of their ids");
        presence[0].State.ShouldBe(LiveWorkStateCode.Working);
        presence[1].State.ShouldBe(LiveWorkStateCode.Off, "RN-005: from the instant the open workday closes, the next punch arrives off any workday");
        presence[2].ShouldBe(new EmployeePresence(Caro, LiveWorkStateCode.Off, null, 0), "an id without a state: never punched, unknown or of another tenant");

        PunchTallying.Presence([Beto], [new StoredWorkState(Beto, WorkState.OnBreak, asOf + Duration.FromMinutes(1))], [], Fifteenth, asOf)
            .Single().State.ShouldBe(LiveWorkStateCode.OnBreak);
        Should.Throw<ArgumentOutOfRangeException>(() => PunchTallying.Presence([Ana], [new StoredWorkState(Ana, (WorkState)99, null)], [], Fifteenth, asOf));
    }

    [Fact]
    public void The_first_entry_is_the_earliest_clock_in_not_invalidated_and_the_punches_in_review_are_those_of_the_date_of_any_type()
    {
        var asOf = Instant.FromUtc(2027, 1, 16, 2, 0);
        const string Cdmx = "America/Mexico_City";

        var presence = PunchTallying.Presence(
            [Ana, Beto],
            [],
            [
                new DayPunch(Ana, PunchType.ClockIn, Local(Fifteenth, 7), PunchStatus.Invalidated, Cdmx),
                new DayPunch(Ana, PunchType.ClockIn, Local(Fifteenth, 9), PunchStatus.UnderReview, Cdmx),
                new DayPunch(Ana, PunchType.BreakStart, Local(Fifteenth, 8), PunchStatus.UnderReview, Cdmx),
                new DayPunch(Ana, PunchType.ClockIn, Local(Fifteenth, 10), PunchStatus.Valid, Cdmx),
                new DayPunch(Ana, PunchType.ClockOut, Local(Fifteenth, 18), PunchStatus.Valid, Cdmx),
                new DayPunch(Ana, PunchType.ClockIn, Local(Fifteenth.PlusDays(-1), 9), PunchStatus.UnderReview, Cdmx),
                new DayPunch(Beto, PunchType.ClockOut, Local(Fifteenth, 6), PunchStatus.UnderReview, Cdmx),
            ],
            Fifteenth,
            asOf);

        presence[0].ShouldBe(new EmployeePresence(Ana, LiveWorkStateCode.Off, Local(Fifteenth, 9), 2), "a punch in review is real (D18); an invalidated one is not");
        presence[1].ShouldBe(new EmployeePresence(Beto, LiveWorkStateCode.Off, null, 1), "an exit alone is no entry; the punches of Ana are not his");
    }

    [Fact]
    public void A_punch_falls_on_the_date_of_its_reference_zone_not_on_the_date_in_utc_nor_in_another_zone()
    {
        // 07:00 UTC of the 15th: 01:00 of the 15th in Mexico City, 23:00 of the 14th in Tijuana. 05:30 UTC of the 16th: 23:30 and 21:30 of the 15th.
        var early = Instant.FromUtc(2027, 1, 15, 7, 0);
        var late = Instant.FromUtc(2027, 1, 16, 5, 30);

        var presence = PunchTallying.Presence(
            [Ana, Beto],
            [],
            [
                new DayPunch(Ana, PunchType.ClockIn, early, PunchStatus.Valid, "America/Mexico_City"),
                new DayPunch(Beto, PunchType.ClockIn, early, PunchStatus.UnderReview, "America/Tijuana"),
                new DayPunch(Beto, PunchType.ClockIn, late, PunchStatus.Valid, "America/Tijuana"),
                new DayPunch(Ana, PunchType.ClockOut, late, PunchStatus.UnderReview, "America/Mexico_City"),
            ],
            Fifteenth,
            late);

        presence[0].ShouldBe(new EmployeePresence(Ana, LiveWorkStateCode.Off, early, 1));
        presence[1].ShouldBe(new EmployeePresence(Beto, LiveWorkStateCode.Off, late, 0), "his punch of 07:00 UTC is of the 14th in Tijuana");
    }

    private static CountedPunch Counted(PunchStatus status, PunchStatus initial, bool byCorrection = false) => new(Guid.NewGuid(), status, initial, byCorrection);

    private static Instant Local(LocalDate date, int hour) =>
        date.At(new LocalTime(hour, 0)).InZoneStrictly(JornadaTzdb.Provider["America/Mexico_City"]).ToInstant();
}
