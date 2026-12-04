using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.WorkModes;

/// <summary>RN-140 without trips or exceptions of a day: the mode of a worker on a date, from their base mode and the hybrid calendars in force.</summary>
public sealed class WorkModePrecedenceTests
{
    private static readonly Guid Ana = Guid.Parse("10000000-0000-7000-8000-000000000001");
    private static readonly Guid Bruno = Guid.Parse("10000000-0000-7000-8000-000000000002");
    private static readonly Guid Picking = Guid.Parse("20000000-0000-7000-8000-000000000001");
    private static readonly Guid Packing = Guid.Parse("20000000-0000-7000-8000-000000000002");
    private static readonly Guid Sales = Guid.Parse("20000000-0000-7000-8000-000000000003");

    // Monday 1-feb-2027 and the days of its week.
    private static readonly LocalDate Monday = new(2027, 2, 1);
    private static readonly LocalDate Tuesday = Monday.PlusDays(1);
    private static readonly LocalDate Friday = Monday.PlusDays(4);

    private static readonly WeekPattern MondayAndFriday = Read("""{"Mon":"Remote","Fri":"Remote"}""");
    private static readonly WeekPattern TuesdayOnly = Read("""{"Tue":"Remote"}""");
    private static readonly WeekPattern FridayOnly = Read("""{"Fri":"Remote"}""");

    [Fact]
    public void Without_a_base_mode_in_force_the_day_is_on_site()
    {
        // Her first mode starts the next day.
        var day = WorkModePrecedence.Resolve(Monday, Ana, [Picking], [Mode(1, "Remote", validFrom: Tuesday)], [Pattern(1, "Employee", Ana, MondayAndFriday)]);

        day.ShouldBe(new EffectiveWorkMode(Monday, DayMode.OnSite, DayModeSource.NoAssignment, null, null, null, false));
    }

    [Theory]
    [InlineData("OnSite")]
    [InlineData("Remote")]
    [InlineData("Field")]
    public void A_base_mode_that_is_not_hybrid_is_the_mode_of_every_day_and_no_calendar_changes_it(string mode)
    {
        // A calendar applies only to a hybrid mode: that of the worker or of their team does not turn a worker on site remote (art. 330-B), nor the reverse.
        List<PatternCandidate> patterns = [Pattern(1, "Employee", Ana, TuesdayOnly), Pattern(2, "Team", Picking, MondayAndFriday)];
        var expected = Enum.Parse<DayMode>(mode);

        foreach (var date in new[] { Monday, Tuesday, Friday })
        {
            WorkModePrecedence.Resolve(date, Ana, [Picking], [Mode(1, mode)], patterns)
                .ShouldBe(new EffectiveWorkMode(date, expected, DayModeSource.Assignment, Id(1), mode, null, false), date.ToString());
        }
    }

    [Fact]
    public void RF_MOD_002_CA1_a_hybrid_worker_with_monday_and_friday_remote_is_remote_on_monday_and_friday_and_on_site_on_tuesday()
    {
        var hybrid = Mode(1, "Hybrid", pattern: 1);
        List<PatternCandidate> patterns = [Pattern(1, "Employee", Ana, MondayAndFriday)];

        WorkModePrecedence.Resolve(Monday, Ana, [], [hybrid], patterns).ShouldBe(new EffectiveWorkMode(Monday, DayMode.Remote, DayModeSource.EmployeePattern, Id(1), "Hybrid", Id(1), false));
        WorkModePrecedence.Resolve(Tuesday, Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.OnSite);
        WorkModePrecedence.Resolve(Friday, Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.Remote);
    }

    [Fact]
    public void RF_MOD_002_CA2_the_calendar_of_the_worker_wins_over_that_of_their_team_and_over_the_one_their_mode_names()
    {
        var hybrid = Mode(1, "Hybrid", pattern: 3);
        List<PatternCandidate> patterns = [Pattern(1, "Employee", Ana, TuesdayOnly), Pattern(2, "Team", Picking, MondayAndFriday), Pattern(3, "Team", Sales, FridayOnly)];

        var tuesday = WorkModePrecedence.Resolve(Tuesday, Ana, [Picking], [hybrid], patterns);
        (tuesday.Mode, tuesday.Source, tuesday.HybridPatternId).ShouldBe((DayMode.Remote, DayModeSource.EmployeePattern, Id(1)));
        WorkModePrecedence.Resolve(Monday, Ana, [Picking], [hybrid], patterns).Mode.ShouldBe(DayMode.OnSite, "the team says remote on Monday, the worker does not");
    }

    [Fact]
    public void Without_a_calendar_of_their_own_a_hybrid_worker_takes_that_of_a_team_they_are_in_that_day_and_then_the_one_their_mode_names()
    {
        var hybrid = Mode(1, "Hybrid", pattern: 3);
        List<PatternCandidate> patterns = [Pattern(1, "Employee", Bruno, TuesdayOnly), Pattern(2, "Team", Picking, MondayAndFriday), Pattern(3, "Team", Sales, TuesdayOnly)];

        var inPicking = WorkModePrecedence.Resolve(Monday, Ana, [Picking], [hybrid], patterns);
        (inPicking.Mode, inPicking.Source, inPicking.HybridPatternId, inPicking.AmbiguousTeams).ShouldBe((DayMode.Remote, DayModeSource.TeamPattern, Id(2), false));

        // Out of Picking that day: the calendar the mode names (of a team she is not in), never that of another worker.
        var named = WorkModePrecedence.Resolve(Tuesday, Ana, [], [hybrid], patterns);
        (named.Mode, named.Source, named.HybridPatternId).ShouldBe((DayMode.Remote, DayModeSource.AssignedPattern, Id(3)));
        WorkModePrecedence.Resolve(Monday, Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.OnSite);
    }

    [Fact]
    public void Among_the_calendars_of_several_teams_the_one_that_started_last_wins_then_the_lowest_id_and_the_day_is_flagged()
    {
        var hybrid = Mode(1, "Hybrid", pattern: 1);
        List<PatternCandidate> patterns =
        [
            Pattern(1, "Team", Picking, MondayAndFriday, Monday.PlusWeeks(-4)),
            Pattern(2, "Team", Packing, TuesdayOnly, Monday.PlusWeeks(-1)),
        ];

        var latest = WorkModePrecedence.Resolve(Tuesday, Ana, [Picking, Packing], [hybrid], patterns);
        (latest.Mode, latest.HybridPatternId, latest.AmbiguousTeams).ShouldBe((DayMode.Remote, Id(2), true));

        // Started the same day: the lowest id.
        List<PatternCandidate> sameDay = [Pattern(4, "Team", Picking, MondayAndFriday), Pattern(3, "Team", Packing, TuesdayOnly)];
        var lowest = WorkModePrecedence.Resolve(Tuesday, Ana, [Picking, Packing], [hybrid], sameDay);
        (lowest.HybridPatternId, lowest.AmbiguousTeams).ShouldBe((Id(3), true));

        // One team in force that day: no tie.
        WorkModePrecedence.Resolve(Tuesday, Ana, [Picking], [hybrid], patterns).AmbiguousTeams.ShouldBeFalse();
    }

    [Fact]
    public void A_hybrid_worker_without_any_calendar_in_force_that_day_is_on_site_and_flagged()
    {
        // The calendar the mode names ended before the day (a PUT may shorten it after the first day of the mode).
        var hybrid = Mode(1, "Hybrid", pattern: 1);
        List<PatternCandidate> patterns = [Pattern(1, "Team", Sales, MondayAndFriday, Monday.PlusWeeks(-4), Monday)];

        WorkModePrecedence.Resolve(Monday, Ana, [], [hybrid], patterns)
            .ShouldBe(new EffectiveWorkMode(Monday, DayMode.OnSite, DayModeSource.NoPatternInForce, Id(1), "Hybrid", null, false));
        WorkModePrecedence.Resolve(Monday.PlusDays(-3), Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.Remote, "the friday before, still in force");
    }

    [Fact]
    public void The_day_a_new_mode_starts_is_already_its_own_and_the_day_before_is_the_previous_one()
    {
        List<WorkModeCandidate> modes = [Mode(1, "OnSite", Monday.PlusWeeks(-4), Monday), Mode(2, "Remote", Monday)];

        WorkModePrecedence.Resolve(Monday.PlusDays(-1), Ana, [], modes, []).WorkModeAssignmentId.ShouldBe(Id(1));
        WorkModePrecedence.Resolve(Monday, Ana, [], modes, []).WorkModeAssignmentId.ShouldBe(Id(2));
    }

    [Fact]
    public void A_cycle_of_two_weeks_counts_its_weeks_from_the_first_day_of_its_calendar()
    {
        var cycle = Read("""{"weeks":[{"Mon":"Remote"},{"Tue":"Remote"}]}""");
        var hybrid = Mode(1, "Hybrid", pattern: 1);
        List<PatternCandidate> patterns = [Pattern(1, "Employee", Ana, cycle, Monday.PlusWeeks(-1))];

        WorkModePrecedence.Resolve(Monday, Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.OnSite, "week B: its Monday is on site");
        WorkModePrecedence.Resolve(Tuesday, Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.Remote, "week B: its Tuesday is remote");
        WorkModePrecedence.Resolve(Monday.PlusWeeks(1), Ana, [], [hybrid], patterns).Mode.ShouldBe(DayMode.Remote, "week A again");
    }

    [Fact]
    public void Two_base_modes_in_force_on_one_day_break_a_rule_of_the_module_and_are_never_resolved()
    {
        List<WorkModeCandidate> modes = [Mode(1, "OnSite"), Mode(2, "Remote")];

        Should.Throw<InvalidOperationException>(() => WorkModePrecedence.Resolve(Monday, Ana, [], modes, [])).Message.ShouldContain(Id(2).ToString());
    }

    private static Guid Id(int number) => Guid.Parse($"90000000-0000-7000-8000-{number:D12}");

    private static WorkModeCandidate Mode(int id, string mode, LocalDate? validFrom = null, LocalDate? validTo = null, int? pattern = null) =>
        new(Id(id), mode, pattern is { } value ? Id(value) : null, validFrom ?? Monday.PlusWeeks(-8), validTo);

    private static PatternCandidate Pattern(int id, string ownerType, Guid ownerId, WeekPattern pattern, LocalDate? validFrom = null, LocalDate? validTo = null) =>
        new(Id(id), ownerType, ownerId, pattern, validFrom ?? Monday.PlusWeeks(-8), validTo);

    private static WeekPattern Read(string json) => WeekPatternJson.Parse(json).Pattern.ShouldNotBeNull();
}
