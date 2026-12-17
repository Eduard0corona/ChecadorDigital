using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.ShiftOverrides;

/// <summary>
/// A change of shift on a day of a flexible template (RN-040 step 1 over RN-043; BLK-F2-003 parts 3f and 3g): the change replaces the flexible day as it
/// replaces a fixed one, and RN-047 counts the <c>S_d</c> of the flexible days around it (<c>SUPUESTO</c> 75 of the note).
/// </summary>
public sealed class OverrideFlexibleDaysTests
{
    private static readonly DayRules Seed = new(IsoDayOfWeek.Monday, 1, Fixtures.Night, Fixtures.MixedThreshold);

    private static readonly DateTimeZone MexicoCity = Fixtures.Zone("America/Mexico_City");

    /// <summary>A band from 07:00 to 10:00, eight hours a day from Monday to Friday: 40 h a week, Saturday free and Sunday the rest day.</summary>
    private static readonly FlexibleSchedule Daily = Flex("\"targetDailyMinutes\":480");

    private static readonly DaySchedule Assignment = new(
        Guid.Parse("80000000-0000-7000-8000-000000000001"),
        ScheduleAssignmentTarget.Employee,
        Guid.Parse("30000000-0000-7000-8000-000000000001"),
        false,
        Guid.Parse("90000000-0000-7000-8000-000000000001"),
        Guid.Parse("90000000-0000-7000-8000-000000000002"),
        1,
        false,
        "Flexible");

    private static readonly LocalDate Monday = new(2027, 1, 4);

    private static readonly LocalDate Wednesday = new(2027, 1, 6);

    private static readonly LocalDate Saturday = new(2027, 1, 9);

    /// <summary>Seven hours of night, the maximum of art. 61 for a night workday.</summary>
    private static readonly DayDefinition Night = Fixtures.Day("22:00", "05:00");

    [Fact]
    public void RN_040_rest_on_a_day_of_a_flexible_template_leaves_it_free_with_nothing_programmed()
    {
        var monday = Day(Monday);
        monday.Flexible.ShouldNotBeNull("Monday is a day worked of the flexible template");
        monday.IsProgrammed.ShouldBeTrue();
        monday.ProgrammedTime.ShouldBe(Duration.FromHours(8));

        var changed = EffectiveDays.Override(monday, Change(rest: true), null, null);

        changed.Kind.ShouldBe(DayKind.NonWorkingDay, "RN-041: rest on a day that is not the rest day of the week is an additional free day");
        changed.Scheduled.ShouldBeNull();
        changed.Flexible.ShouldBeNull("the change replaces the flexible day: its band and its S_d do not stay");
        changed.Classification.ShouldBeNull();
        changed.IsProgrammed.ShouldBeFalse();
        changed.ProgrammedTime.ShouldBe(Duration.Zero);
        changed.Unscheduled.ShouldBeFalse();
        changed.Schedule.ShouldBe(Assignment, "the assignment the change replaces on that day stays known");
        SchedulingQueries.Hours(changed).ShouldBeNull("the other modules see no hours on a day of rest");
    }

    [Fact]
    public void RN_040_a_shift_on_a_day_of_a_flexible_template_programs_only_its_own_hours()
    {
        var changed = EffectiveDays.Override(Day(Monday), Change(), Night, Seed);

        changed.Kind.ShouldBe(DayKind.Workday);
        changed.Flexible.ShouldBeNull();
        var scheduled = changed.Scheduled.ShouldNotBeNull();
        scheduled.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 5, 4, 0), "22:00 of Monday in Mexico City (UTC−6), not the band from 07:00");
        scheduled.Scheduled.ShouldBe(Duration.FromHours(7));
        changed.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Night, "the classification is the one of the shift, not of the band");
        changed.ProgrammedTime.ShouldBe(Duration.FromHours(7));

        var hours = SchedulingQueries.Hours(changed).ShouldNotBeNull();
        hours.Flexible.ShouldBeNull("no band and no LateRef of the flexible day stay on the shift");
        hours.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 5, 4, 0));
        hours.Scheduled.ShouldBe(Duration.FromHours(7));
    }

    [Fact]
    public void RN_047_a_shift_on_the_free_Saturday_of_a_flexible_week_of_40_hours_exceeds_the_weekly_maximum_of_46_hours_of_2027()
    {
        // 8 h from Monday to Friday of the band and 8 more on Saturday 9-ene-2027: 48 h. Counting the flexible days as nothing, the week would program 8 h.
        var warning = Warnings(Saturday, Fixtures.Day("06:00", "14:00"), Daily).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.WeeklyMaxExceeded);
        warning.Date.ShouldBe(Monday);
        warning.From.ShouldBe(Saturday);
        warning.Message.ShouldBe("La semana del lunes 4-ene-2027 programa 48 h y excede el máximo semanal de 46 h vigente en 2027 (art. 59).");

        // SUPUESTO 75: with a weekly target, S_d = L_d (RN-043), eight hours of day, also when the target of the week is 30 h.
        var weekly = Flex("\"targetWeeklyMinutes\":1800");
        Day(Monday, weekly).ProgrammedTime.ShouldBe(Duration.FromHours(8));
        Warnings(Saturday, Fixtures.Day("06:00", "14:00"), weekly).ShouldHaveSingleItem().Message
            .ShouldBe("La semana del lunes 4-ene-2027 programa 48 h y excede el máximo semanal de 46 h vigente en 2027 (art. 59).");
    }

    [Fact]
    public void RN_047_the_days_of_a_flexible_template_are_programmed_in_the_run_of_article_69()
    {
        // Sunday 3-ene-2027 was already given a shift: Saturday 9 with four hours makes seven programmed days in a row with the five days of the band.
        var days = Base(Saturday, Daily);
        var index = days.FindIndex(static day => day.Date == new LocalDate(2027, 1, 3));
        days[index] = EffectiveDays.Override(days[index], Change(), Fixtures.Day("09:00", "13:00"), Seed);

        var warning = Warnings(Saturday, Fixtures.Day("09:00", "13:00"), Daily, days).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.NoWeeklyRestDay);
        warning.Date.ShouldBe(Saturday);
        warning.Message.ShouldBe("Con el cambio, el sábado 9-ene-2027 hace 7 días programados seguidos: no cumple 1 día de descanso por cada 6 trabajados (art. 69).");

        // A shift on Wednesday, already programmed by the band, adds no day to the run: the same seven days do not warn for it.
        var saturday = days.FindIndex(static day => day.Date == Saturday);
        days[saturday] = EffectiveDays.Override(days[saturday], Change(), Fixtures.Day("09:00", "13:00"), Seed);
        Warnings(Wednesday, Fixtures.Day("06:00", "14:00"), Daily, days).ShouldBeEmpty();
    }

    [Fact]
    public void RN_047_rest_on_a_day_of_a_flexible_template_takes_its_hours_out_of_the_week()
    {
        // With a maximum of 38 h, rest on Monday leaves the flexible week of 40 h with 32 h: six hours on Saturday reach 38 h, and seven exceed them.
        // Were the band of Monday kept, the week would already program 46 h with the six hours.
        var days = Base(Saturday, Daily);
        var monday = days.FindIndex(static day => day.Date == Monday);
        days[monday] = EffectiveDays.Override(days[monday], Change(rest: true), null, null);

        Warnings(Saturday, Fixtures.Day("08:00", "14:00"), Daily, days, Limits(weeklyHours: 38)).ShouldBeEmpty();
        Warnings(Saturday, Fixtures.Day("07:00", "14:00"), Daily, days, Limits(weeklyHours: 38)).ShouldHaveSingleItem().Message
            .ShouldBe("La semana del lunes 4-ene-2027 programa 39 h y excede el máximo semanal de 38 h vigente en 2027 (art. 59).");
    }

    private static IReadOnlyList<ScheduleWarning> Warnings(
        LocalDate date, DayDefinition shift, FlexibleSchedule flexible, List<EffectiveDay>? days = null, ScheduleLimits? limits = null)
    {
        days ??= Base(date, flexible);
        var changed = EffectiveDays.Override(days.Single(day => day.Date == date), Change(), shift, Seed);
        return ScheduleWarnings.OfOverride(changed, days, shift, IsoDayOfWeek.Monday, limits ?? Limits());
    }

    /// <summary>The days of the flexible template from six days before to six days after <paramref name="date"/>.</summary>
    private static List<EffectiveDay> Base(LocalDate date, FlexibleSchedule flexible) =>
        [.. Enumerable.Range(-6, 13).Select(offset => Day(date.PlusDays(offset), flexible))];

    private static EffectiveDay Day(LocalDate date, FlexibleSchedule? flexible = null) =>
        EffectiveDays.Resolve(date, MexicoCity, Assignment, flexible ?? Daily, [], Seed, Limits());

    private static FlexibleSchedule Flex(string target) =>
        Fixtures.Flex("{\"bandStart\":\"07:00\",\"bandEnd\":\"10:00\"," + target + ",\"days\":[\"Mon\",\"Tue\",\"Wed\",\"Thu\",\"Fri\"],\"breaks\":[]}");

    private static DayOverride Change(bool rest = false) => rest
        ? new(Guid.CreateVersion7(), null, null, null, null, false)
        : new(Guid.CreateVersion7(), Guid.Parse("30000000-0000-7000-8000-000000000009"), Guid.Parse("90000000-0000-7000-8000-000000000009"), 1, "Fixed", false);

    /// <summary>The values of the seed in force from Monday 4-ene-2027, with the weekly maximum of its year.</summary>
    private static ScheduleLimits Limits(int weeklyHours = 46) => new(
        Monday, Fixtures.Night, Fixtures.MixedThreshold, Duration.FromHours(8), Duration.FromHours(7), Duration.FromMinutes(450), Duration.FromHours(weeklyHours), 30, 1);
}
