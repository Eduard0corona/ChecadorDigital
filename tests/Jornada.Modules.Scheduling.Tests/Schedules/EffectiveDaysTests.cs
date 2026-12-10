using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>The effective day once its schedule is chosen (RN-040 outputs), with the kinds of RN-041 and the days without schedule of RN-044.</summary>
public sealed class EffectiveDaysTests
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
    private static readonly DaySchedule Fixed = Schedule(unscheduled: false);
    private static readonly DayHoliday NewYear = new("National", "Statutory", "holiday.new_year", null);

    [Fact]
    public void RN_041_example_in_a_5x2_Sunday_10_jan_2027_is_rest_Saturday_9_a_free_day_and_Friday_1_jan_a_holiday()
    {
        var definition = Fixtures.Definition(FiveByTwo);

        var sunday = EffectiveDays.Resolve(new LocalDate(2027, 1, 10), MexicoCity, Fixed, definition, [], Seed);
        sunday.Kind.ShouldBe(DayKind.RestDay);
        sunday.Scheduled.ShouldBeNull();
        sunday.Classification.ShouldBeNull();

        var saturday = EffectiveDays.Resolve(new LocalDate(2027, 1, 9), MexicoCity, Fixed, definition, [], Seed);
        saturday.Kind.ShouldBe(DayKind.NonWorkingDay);
        saturday.Scheduled.ShouldBeNull();

        var newYear = EffectiveDays.Resolve(new LocalDate(2027, 1, 1), MexicoCity, Fixed, definition, [NewYear], Seed);
        newYear.Kind.ShouldBe(DayKind.Holiday);
        newYear.IsHoliday.ShouldBeTrue();
        newYear.DesignatedToWork.ShouldBeFalse("no override designates a holiday to work yet (art. 75)");
        newYear.Scheduled.ShouldBeNull("a holiday without designation is not a programmed day");
        newYear.Holidays.ShouldBe([NewYear]);
        newYear.Unscheduled.ShouldBeFalse();
    }

    [Fact]
    public void RN_040_example_a_workday_09_18_with_a_meal_that_does_not_count_schedules_480_minutes_in_the_reference_zone()
    {
        var monday = EffectiveDays.Resolve(new LocalDate(2027, 1, 4), MexicoCity, Fixed, Fixtures.Definition(FiveByTwo), [], Seed);
        monday.Kind.ShouldBe(DayKind.Workday);
        monday.IsHoliday.ShouldBeFalse();
        var scheduled = monday.Scheduled.ShouldNotBeNull();
        scheduled.Scheduled.ShouldBe(Duration.FromMinutes(480));
        scheduled.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 4, 15, 0), "09:00 in Mexico City (UTC−6)");
        scheduled.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 5, 0, 0));
        scheduled.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 4, 20, 0), Instant.FromUtc(2027, 1, 4, 21, 0))]);
        monday.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Day);
        monday.Schedule.ShouldBe(Fixed);

        // The same day in Tijuana (UTC−8): the same wall clock, two hours later in UTC (RN-003).
        var tijuana = EffectiveDays.Resolve(new LocalDate(2027, 1, 4), Fixtures.Zone("America/Tijuana"), Fixed, Fixtures.Definition(FiveByTwo), [], Seed);
        tijuana.Scheduled.ShouldNotBeNull().ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 4, 17, 0));
    }

    [Fact]
    public void A_holiday_on_the_weekly_rest_leaves_it_a_rest_day_and_one_on_a_free_day_makes_it_a_holiday()
    {
        var definition = Fixtures.Definition(FiveByTwo);
        var christmas = new DayHoliday("National", "Statutory", "holiday.christmas", null);

        // 25-dec-2027 is a Saturday (a free day of the 5×2); 26-dec-2027, a Sunday (its weekly rest).
        var saturday = EffectiveDays.Resolve(new LocalDate(2027, 12, 25), MexicoCity, Fixed, definition, [christmas], Seed);
        saturday.Kind.ShouldBe(DayKind.Holiday);
        saturday.IsHoliday.ShouldBeTrue();

        var local = new DayHoliday("Calendar", "Company", null, Guid.Parse("70000000-0000-7000-8000-000000000001"));
        var sunday = EffectiveDays.Resolve(new LocalDate(2027, 12, 26), MexicoCity, Fixed, definition, [local], Seed);
        sunday.Kind.ShouldBe(DayKind.RestDay, "RN-041: on a RestDay the day stays a RestDay");
        sunday.IsHoliday.ShouldBeTrue("with the attribute IsHoliday");
        sunday.Scheduled.ShouldBeNull();
    }

    [Fact]
    public void The_weekly_rest_and_the_classification_come_from_the_values_in_force_not_from_constants()
    {
        // Worked Sunday to Tuesday, Thursday and Friday; Wednesday and Saturday free.
        var definition = Fixtures.Definition("""
            {"days":{"Sun":{"segments":[{"start":"09:00","end":"17:00"}]},"Mon":{"segments":[{"start":"09:00","end":"17:00"}]},
            "Tue":{"segments":[{"start":"09:00","end":"17:00"}]},"Thu":{"segments":[{"start":"15:00","end":"22:30"}]},"Fri":{"segments":[{"start":"09:00","end":"17:00"}]}}}
            """);
        var wednesday = new LocalDate(2027, 1, 6);
        var saturday = new LocalDate(2027, 1, 9);
        EffectiveDays.Resolve(wednesday, MexicoCity, Fixed, definition, [], Seed).Kind.ShouldBe(DayKind.RestDay, "the first free day of a week from Monday");
        EffectiveDays.Resolve(saturday, MexicoCity, Fixed, definition, [], Seed).Kind.ShouldBe(DayKind.NonWorkingDay);

        var fromThursday = Seed with { WeekStart = IsoDayOfWeek.Thursday };
        EffectiveDays.Resolve(wednesday, MexicoCity, Fixed, definition, [], fromThursday).Kind.ShouldBe(DayKind.NonWorkingDay);
        EffectiveDays.Resolve(saturday, MexicoCity, Fixed, definition, [], fromThursday).Kind.ShouldBe(DayKind.RestDay, "the first free day of a week from Thursday");

        var twoRestDays = Seed with { RestDaysPerWeek = 2 };
        EffectiveDays.Resolve(saturday, MexicoCity, Fixed, definition, [], twoRestDays).Kind.ShouldBe(DayKind.RestDay);

        // Thursday 15:00–22:30 has 2.5 night hours: mixed with the seed (3.5 h), night with a threshold of 2 h.
        var thursday = new LocalDate(2027, 1, 7);
        EffectiveDays.Resolve(thursday, MexicoCity, Fixed, definition, [], Seed).Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Mixed);
        EffectiveDays.Resolve(thursday, MexicoCity, Fixed, definition, [], Seed with { MixedNightThreshold = Duration.FromHours(2) })
            .Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void RN_003_a_night_shift_across_the_change_of_hour_of_Ciudad_Juarez_lasts_7_real_hours_and_is_a_night_workday()
    {
        var definition = Fixtures.Definition("""{"days":{"Sat":{"segments":[{"start":"22:00","end":"06:00"}]}}}""");
        var day = EffectiveDays.Resolve(new LocalDate(2027, 3, 13), Fixtures.Zone("America/Ciudad_Juarez"), Fixed, definition, [], Seed);
        var scheduled = day.Scheduled.ShouldNotBeNull();
        scheduled.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 3, 14, 5, 0));
        scheduled.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 3, 14, 12, 0));
        scheduled.Scheduled.ShouldBe(Duration.FromHours(7));
        day.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void RN_044_a_day_without_an_assignment_or_with_an_unscheduled_template_has_nothing_scheduled_and_no_rest_day()
    {
        var sunday = new LocalDate(2027, 1, 10);
        var none = EffectiveDays.Resolve(sunday, MexicoCity, null, null, [], null);
        none.Unscheduled.ShouldBeTrue();
        none.Schedule.ShouldBeNull();
        none.Kind.ShouldBe(DayKind.Workday, "SUPUESTO: no rest day is declared for a worker without schedule yet");
        none.Scheduled.ShouldBeNull();
        none.Classification.ShouldBeNull();

        var unscheduled = Schedule(unscheduled: true);
        var template = EffectiveDays.Resolve(sunday, MexicoCity, unscheduled, null, [], null);
        template.Unscheduled.ShouldBeTrue();
        template.Schedule.ShouldBe(unscheduled);
        template.Kind.ShouldBe(DayKind.Workday);

        var newYear = EffectiveDays.Resolve(new LocalDate(2027, 1, 1), MexicoCity, null, null, [NewYear], null);
        newYear.Kind.ShouldBe(DayKind.Holiday, "RN-049 counts the work of a worker without schedule on a holiday");
        newYear.IsHoliday.ShouldBeTrue();
    }

    [Fact]
    public void A_definition_goes_with_a_fixed_or_weekly_schedule_only_and_needs_the_values_in_force()
    {
        var definition = Fixtures.Definition(FiveByTwo);
        var monday = new LocalDate(2027, 1, 4);
        Should.Throw<ArgumentException>(() => EffectiveDays.Resolve(monday, MexicoCity, null, definition, [], Seed));
        Should.Throw<ArgumentException>(() => EffectiveDays.Resolve(monday, MexicoCity, Schedule(unscheduled: true), definition, [], Seed));
        Should.Throw<ArgumentException>(() => EffectiveDays.Resolve(monday, MexicoCity, Fixed, null, [], Seed));
        Should.Throw<ArgumentNullException>(() => EffectiveDays.Resolve(monday, MexicoCity, Fixed, definition, [], null));
    }

    private static DaySchedule Schedule(bool unscheduled) => new(
        Guid.Parse("80000000-0000-7000-8000-000000000001"),
        ScheduleAssignmentTarget.WorkSite,
        Guid.Parse("30000000-0000-7000-8000-000000000001"),
        false,
        Guid.Parse("90000000-0000-7000-8000-000000000001"),
        Guid.Parse("90000000-0000-7000-8000-000000000002"),
        1,
        unscheduled,
        unscheduled ? "Unscheduled" : "Fixed");
}
