using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.ShiftOverrides;

/// <summary>
/// The effective day with a change of shift (RN-040 step 1, RN-042: "las sobrescrituras por fecha prevalecen"; BLK-F2-003 part 3f): over the day of a
/// template and over the position of a rotation, the kinds of RN-041 it leaves, and the designation of a holiday to be worked (art. 75).
/// </summary>
public sealed class OverrideDaysTests
{
    private const string FiveByTwo = """
        {"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"computable":false}]},
        "Tue":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"computable":false}]},
        "Wed":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"computable":false}]},
        "Thu":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"computable":false}]},
        "Fri":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"computable":false}]}}}
        """;

    private static readonly DayRules Seed = new(IsoDayOfWeek.Monday, 1, Fixtures.Night, Fixtures.MixedThreshold);

    private static readonly DateTimeZone MexicoCity = Fixtures.Zone("America/Mexico_City");

    private static readonly DayHoliday NewYear = new("National", "Statutory", "holiday.new_year", null);

    private static readonly ScheduleDefinition Template = Fixtures.Definition(FiveByTwo);

    private static readonly DaySchedule Assignment = new(
        Guid.Parse("80000000-0000-7000-8000-000000000001"),
        ScheduleAssignmentTarget.WorkSite,
        Guid.Parse("30000000-0000-7000-8000-000000000001"),
        false,
        Guid.Parse("90000000-0000-7000-8000-000000000001"),
        Guid.Parse("90000000-0000-7000-8000-000000000002"),
        1,
        false,
        "Fixed");

    /// <summary>Seven hours of night, the maximum of art. 61 for a night workday.</summary>
    private static readonly DayDefinition Night = Fixtures.Day("22:00", "05:00");

    private static readonly Guid MorningVersion = Guid.Parse("0193c2a4-1111-7000-8000-000000000001");

    [Fact]
    public void RN_040_a_change_of_shift_wins_over_the_day_of_the_template_assigned()
    {
        // Monday 4-ene-2027 of a 5x2 of 09:00 to 18:00: the change gives it the night shift of another version, 22:00 to 05:00.
        var monday = Day(new LocalDate(2027, 1, 4));
        var change = Shift();

        var changed = EffectiveDays.Override(monday, change, Night, Seed);

        changed.Kind.ShouldBe(DayKind.Workday);
        changed.Override.ShouldBe(change);
        changed.Schedule.ShouldBe(Assignment, "the assignment the change replaces on that day stays known");
        var scheduled = changed.Scheduled.ShouldNotBeNull();
        scheduled.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 5, 4, 0), "22:00 of Monday in Mexico City (UTC−6), not the 09:00 of the template");
        scheduled.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 5, 11, 0));
        scheduled.Scheduled.ShouldBe(Duration.FromHours(7));
        changed.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);
        changed.Unscheduled.ShouldBeFalse();
        changed.DesignatedToWork.ShouldBeFalse();

        monday.Override.ShouldBeNull("the day without the change is not touched");
        monday.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 4, 15, 0));
    }

    [Fact]
    public void RN_040_a_change_of_shift_wins_over_the_position_of_a_rotation()
    {
        // Five mornings and two rests anchored on Monday 4-ene-2027: Wednesday 6 is a morning and the change gives it rest; Sunday 10 is the rest day of
        // the week and the change gives it the night shift.
        var cycle = new ShiftRotationCycle(
            new LocalDate(2027, 1, 4),
            [.. Enumerable.Repeat(RotationPosition.Of(MorningVersion, IsoDayOfWeek.Monday), 5), RotationPosition.Rest, RotationPosition.Rest]);
        var versions = new Dictionary<Guid, ScheduleDefinition>
        {
            [MorningVersion] = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"06:00","end":"14:00"}]}}}"""),
        };

        var wednesday = Rotation(new LocalDate(2027, 1, 6), cycle, versions);
        wednesday.Kind.ShouldBe(DayKind.Workday);

        var rest = EffectiveDays.Override(wednesday, Rest(), null, null);
        rest.Kind.ShouldBe(DayKind.NonWorkingDay, "rest on a shift of the rotation is an additional free day: the rest day of the week stays where it was");
        rest.Scheduled.ShouldBeNull();
        rest.Classification.ShouldBeNull();
        rest.Unscheduled.ShouldBeFalse();
        rest.Schedule.ShouldNotBeNull().ShiftRotationId.ShouldNotBeNull();

        var sunday = Rotation(new LocalDate(2027, 1, 10), cycle, versions);
        sunday.Kind.ShouldBe(DayKind.RestDay);
        var night = EffectiveDays.Override(sunday, Shift(), Night, Seed);
        night.Kind.ShouldBe(DayKind.RestDay, "the rest day of the week worked by the change stays a rest day (RN-049 RestDayWorkMinutes)");
        night.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 11, 4, 0));
    }

    [Theory]
    [InlineData(4, DayKind.Workday, DayKind.NonWorkingDay)]
    [InlineData(9, DayKind.NonWorkingDay, DayKind.NonWorkingDay)]
    [InlineData(10, DayKind.RestDay, DayKind.RestDay)]
    public void RN_041_rest_leaves_the_rest_day_of_the_week_where_it_is_and_makes_any_other_day_a_free_day(int day, DayKind before, DayKind after)
    {
        var unchanged = Day(new LocalDate(2027, 1, day));
        unchanged.Kind.ShouldBe(before);

        var changed = EffectiveDays.Override(unchanged, Rest(), null, null);

        changed.Kind.ShouldBe(after);
        changed.Scheduled.ShouldBeNull();
        changed.Classification.ShouldBeNull();
        changed.DesignatedToWork.ShouldBeFalse();
        changed.Unscheduled.ShouldBeFalse("a day given rest by a change is not a day without schedule (RN-044)");
    }

    [Fact]
    public void RN_041_rest_on_a_holiday_leaves_it_a_holiday()
    {
        var changed = EffectiveDays.Override(Day(new LocalDate(2027, 1, 1), [NewYear]), Rest(), null, null);

        changed.Kind.ShouldBe(DayKind.Holiday);
        changed.IsHoliday.ShouldBeTrue();
        changed.Holidays.ShouldBe([NewYear]);
        changed.Scheduled.ShouldBeNull();
    }

    [Fact]
    public void RN_041_a_shift_on_a_free_day_makes_it_a_workday_and_on_the_rest_day_keeps_it_a_rest_day_with_the_shift()
    {
        var saturday = EffectiveDays.Override(Day(new LocalDate(2027, 1, 9)), Shift(), Night, Seed);
        saturday.Kind.ShouldBe(DayKind.Workday);
        saturday.Scheduled.ShouldNotBeNull();

        var sunday = EffectiveDays.Override(Day(new LocalDate(2027, 1, 10)), Shift(), Night, Seed);
        sunday.Kind.ShouldBe(DayKind.RestDay);
        sunday.Scheduled.ShouldNotBeNull().Scheduled.ShouldBe(Duration.FromHours(7));
        sunday.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void RN_041_a_change_that_designates_a_holiday_to_be_worked_schedules_it_and_marks_it_DesignatedToWork()
    {
        // Art. 75: Friday 1-ene-2027 is a holiday; the change gives it the morning shift and designates it.
        var newYear = Day(new LocalDate(2027, 1, 1), [NewYear]);
        newYear.Scheduled.ShouldBeNull();

        var changed = EffectiveDays.Override(newYear, Shift(designated: true), Fixtures.Day("06:00", "14:00"), Seed);

        changed.Kind.ShouldBe(DayKind.Holiday);
        changed.IsHoliday.ShouldBeTrue();
        changed.DesignatedToWork.ShouldBeTrue();
        var scheduled = changed.Scheduled.ShouldNotBeNull("a designated holiday is evaluated as a programmed day (RN-041)");
        scheduled.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 1, 12, 0));
        changed.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Day);
    }

    [Fact]
    public void RN_041_a_shift_on_a_holiday_without_designation_schedules_nothing()
    {
        // A holiday of a calendar published after the change: the shift stays, but without the designation nothing is programmed, as with a template.
        var changed = EffectiveDays.Override(Day(new LocalDate(2027, 1, 1), [NewYear]), Shift(), Night, Seed);

        changed.Kind.ShouldBe(DayKind.Holiday);
        changed.DesignatedToWork.ShouldBeFalse();
        changed.Scheduled.ShouldBeNull();
        changed.Classification.ShouldBeNull();
        changed.Override.ShouldNotBeNull();
    }

    [Fact]
    public void RN_041_the_designation_of_a_holiday_on_the_rest_day_keeps_it_a_rest_day()
    {
        // Sunday 10-ene-2027 with a holiday of the calendar: RN-041 keeps it a rest day with IsHoliday, also when the change designates it to be worked.
        var holiday = new DayHoliday("Calendar", "Company", null, Guid.Parse("70000000-0000-7000-8000-000000000001"));
        var changed = EffectiveDays.Override(Day(new LocalDate(2027, 1, 10), [holiday]), Shift(designated: true), Night, Seed);

        changed.Kind.ShouldBe(DayKind.RestDay);
        changed.IsHoliday.ShouldBeTrue();
        changed.DesignatedToWork.ShouldBeTrue();
        changed.Scheduled.ShouldNotBeNull();
    }

    [Fact]
    public void RN_044_a_change_of_shift_programs_a_day_of_a_worker_without_schedule()
    {
        var unscheduled = EffectiveDays.Resolve(new LocalDate(2027, 1, 4), MexicoCity, null, null, [], Seed);
        unscheduled.Unscheduled.ShouldBeTrue();

        var changed = EffectiveDays.Override(unscheduled, Shift(), Night, Seed);

        changed.Unscheduled.ShouldBeFalse();
        changed.Kind.ShouldBe(DayKind.Workday);
        changed.Scheduled.ShouldNotBeNull();
        changed.Schedule.ShouldBeNull();

        EffectiveDays.Override(unscheduled, Rest(), null, null).Kind.ShouldBe(DayKind.NonWorkingDay);
    }

    [Fact]
    public void A_day_takes_one_change_with_the_shift_it_names()
    {
        var monday = Day(new LocalDate(2027, 1, 4));

        Should.Throw<ArgumentException>(() => EffectiveDays.Override(EffectiveDays.Override(monday, Rest(), null, null), Rest(), null, null));
        Should.Throw<ArgumentException>(() => EffectiveDays.Override(monday, Rest(), Night, Seed));
        Should.Throw<ArgumentException>(() => EffectiveDays.Override(monday, Shift(), null, Seed));
        Should.Throw<ArgumentNullException>(() => EffectiveDays.Override(monday, Shift(), Night, null));
    }

    private static EffectiveDay Day(LocalDate date, IReadOnlyList<DayHoliday>? holidays = null) =>
        EffectiveDays.Resolve(date, MexicoCity, Assignment, Template, holidays ?? [], Seed);

    private static EffectiveDay Rotation(LocalDate date, ShiftRotationCycle cycle, Dictionary<Guid, ScheduleDefinition> versions)
    {
        var schedule = new DaySchedule(Guid.CreateVersion7(), ScheduleAssignmentTarget.Employee, Guid.CreateVersion7(), false, null, null, null, false, null)
        {
            ShiftRotationId = Guid.CreateVersion7(),
            CrewCode = "A",
            RotationPosition = cycle.PositionOn(date, 0),
        };
        return EffectiveDays.Resolve(date, MexicoCity, schedule, cycle, 0, versions, [], Seed);
    }

    private static DayOverride Shift(bool designated = false) =>
        new(Guid.CreateVersion7(), Guid.Parse("30000000-0000-7000-8000-000000000009"), Guid.Parse("90000000-0000-7000-8000-000000000009"), 1, "Fixed", designated);

    private static DayOverride Rest() => new(Guid.CreateVersion7(), null, null, null, null, false);
}
