using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Rotations;

/// <summary>
/// The effective day of a worker who follows a rotation (RN-040 step 2 with an assignment of a rotation, RN-042; BLK-F2-003 part 3e): the position of the
/// day for the offset of the crew, its kind (RN-041) with the holidays on top, and the shift it names resolved in the reference zone of the date.
/// </summary>
public sealed class RotationDaysTests
{
    private static readonly Guid MorningVersion = Guid.Parse("0193c2a4-1111-7000-8000-000000000001");

    private static readonly Guid AfternoonVersion = Guid.Parse("0193c2a4-2222-7000-8000-000000000002");

    private static readonly Guid NightVersion = Guid.Parse("0193c2a4-3333-7000-8000-000000000003");

    /// <summary>Each shift is the Monday of its own version: the shift of a position is that day of that version whatever the day of the date.</summary>
    private static readonly Dictionary<Guid, ScheduleDefinition> Versions = new()
    {
        [MorningVersion] = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"06:00","end":"14:00"}]}}}"""),
        [AfternoonVersion] = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"14:00","end":"21:30"}]}}}"""),
        [NightVersion] = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"22:00","end":"05:00"}]}}}"""),
    };

    /// <summary>
    /// A cycle of 21 days anchored on Friday 1-ene-2027 (RF-TUR-003 CA1): five mornings, two rests, five afternoons, two rests, five nights, two rests.
    /// </summary>
    private static readonly ShiftRotationCycle ThreeCrews = new(
        new LocalDate(2027, 1, 1),
        [
            .. Week(MorningVersion),
            .. Week(AfternoonVersion),
            .. Week(NightVersion),
        ]);

    private static readonly DayRules Seed = new(IsoDayOfWeek.Monday, 1, Fixtures.Night, Fixtures.MixedThreshold);

    private static readonly DateTimeZone MexicoCity = Fixtures.Zone("America/Mexico_City");

    private static readonly Guid RotationId = Guid.Parse("0193c2a4-9999-7000-8000-000000000009");

    [Fact]
    public void RN_042_example_crew_B_with_an_offset_of_7_on_8_jan_2027_is_on_index_14_the_first_night_of_the_cycle()
    {
        // pos(d) = ((d − Anchor) + Offset) mod N = (7 + 7) mod 21 = 14: position 15 of the cycle counted from 1.
        ThreeCrews.PositionOn(new LocalDate(2027, 1, 8), 7).ShouldBe(14);

        var day = Resolve(new LocalDate(2027, 1, 8), "B", 7);

        day.Kind.ShouldBe(DayKind.Workday);
        var scheduled = day.Scheduled.ShouldNotBeNull();
        scheduled.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 9, 4, 0), "22:00 of Friday 8-ene in Mexico City (UTC−6): the Monday of the version names the shift, not the day");
        scheduled.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 9, 11, 0));
        day.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);
        day.Unscheduled.ShouldBeFalse();
    }

    [Fact]
    public void RN_042_each_crew_follows_the_same_cycle_from_its_own_offset()
    {
        var friday = new LocalDate(2027, 1, 8);

        // Crew A (offset 0): index 7, the first afternoon; crew C (offset 14): index 0, the first morning.
        Resolve(friday, "A", 0).Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 8, 20, 0));
        Resolve(friday, "C", 14).Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 8, 12, 0));

        // Before the anchor the cycle goes on backwards: 31-dec-2026 is index 20 for crew A, a rest.
        ThreeCrews.PositionOn(new LocalDate(2026, 12, 31), 0).ShouldBe(20);
        Resolve(new LocalDate(2026, 12, 31), "A", 0).Scheduled.ShouldBeNull();
    }

    [Fact]
    public void RN_041_of_the_rest_positions_of_a_calendar_week_the_first_is_the_rest_day_and_the_other_a_free_day_with_the_values_in_force()
    {
        // Crew B in the week of Monday 18-ene-2027: indexes 3 and 4 (mornings), 5 and 6 (rest, Wednesday 20 and Thursday 21), then 7 to 9 (afternoons).
        var wednesday = Resolve(new LocalDate(2027, 1, 20), "B", 7);
        wednesday.Kind.ShouldBe(DayKind.RestDay);
        wednesday.Scheduled.ShouldBeNull();
        wednesday.Classification.ShouldBeNull();
        wednesday.Schedule.ShouldNotBeNull().RotationPosition.ShouldBe(5);

        Resolve(new LocalDate(2027, 1, 21), "B", 7).Kind.ShouldBe(DayKind.NonWorkingDay);
        Resolve(new LocalDate(2027, 1, 21), "B", 7, rules: Seed with { RestDaysPerWeek = 2 }).Kind.ShouldBe(DayKind.RestDay, "weekly_rest_days_per_6_worked, not a constant");
    }

    [Fact]
    public void A_holiday_on_a_shift_or_a_free_day_makes_it_a_holiday_and_one_on_the_rest_day_leaves_it_a_rest_day()
    {
        var holiday = new DayHoliday("Calendar", "Company", null, Guid.Parse("70000000-0000-7000-8000-000000000001"));

        var shift = Resolve(new LocalDate(2027, 1, 8), "B", 7, [holiday]);
        shift.Kind.ShouldBe(DayKind.Holiday);
        shift.IsHoliday.ShouldBeTrue();
        shift.Scheduled.ShouldBeNull("a holiday without designation is not a programmed day (art. 75 comes with the overrides)");

        Resolve(new LocalDate(2027, 1, 21), "B", 7, [holiday]).Kind.ShouldBe(DayKind.Holiday);

        var rest = Resolve(new LocalDate(2027, 1, 20), "B", 7, [holiday]);
        rest.Kind.ShouldBe(DayKind.RestDay, "RN-041: on a RestDay the day stays a RestDay");
        rest.IsHoliday.ShouldBeTrue();
    }

    [Fact]
    public void A_day_of_a_rotation_needs_an_assignment_of_a_rotation_and_the_version_of_its_shift()
    {
        var template = new DaySchedule(Guid.CreateVersion7(), ScheduleAssignmentTarget.Team, Guid.CreateVersion7(), false, Guid.CreateVersion7(), Guid.CreateVersion7(), 1, false, "Fixed");
        Should.Throw<ArgumentException>(() => EffectiveDays.Resolve(new LocalDate(2027, 1, 8), MexicoCity, template, ThreeCrews, 7, Versions, [], Seed));

        var withoutNight = Versions.Where(static pair => pair.Key != NightVersion).ToDictionary();
        Should.Throw<ArgumentException>(() => EffectiveDays.Resolve(new LocalDate(2027, 1, 8), MexicoCity, Schedule("B", 14), ThreeCrews, 7, withoutNight, [], Seed));
    }

    private static RotationPosition[] Week(Guid version) =>
        [.. Enumerable.Repeat(RotationPosition.Of(version, IsoDayOfWeek.Monday), 5), RotationPosition.Rest, RotationPosition.Rest];

    private static EffectiveDay Resolve(LocalDate date, string crew, int offset, IReadOnlyList<DayHoliday>? holidays = null, DayRules? rules = null) =>
        EffectiveDays.Resolve(date, MexicoCity, Schedule(crew, ThreeCrews.PositionOn(date, offset)), ThreeCrews, offset, Versions, holidays ?? [], rules ?? Seed);

    private static DaySchedule Schedule(string crew, int position) =>
        new(Guid.CreateVersion7(), ScheduleAssignmentTarget.Employee, Guid.CreateVersion7(), false, null, null, null, false, null)
        {
            ShiftRotationId = RotationId,
            CrewCode = crew,
            RotationPosition = position,
        };
}
