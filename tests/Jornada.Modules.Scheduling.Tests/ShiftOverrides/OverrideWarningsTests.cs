using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.ShiftOverrides;

/// <summary>
/// RN-047 on a change of shift (BLK-F2-003 part 3f): the daily maximum of art. 61 and the rest of a continuous shift of art. 63 on the day, and the weekly
/// maximum of art. 59 and the rest days of art. 69 on its calendar week and on the run of programmed days through it, only for what the change adds.
/// </summary>
public sealed class OverrideWarningsTests
{
    private const string Segment = """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"computable":false}]}""";

    /// <summary>Monday to Friday, eight hours a day: 40 h a week, Saturday free and Sunday the rest day.</summary>
    private static readonly ScheduleDefinition FiveByTwo = Fixtures.Definition(
        "{\"days\":{" + string.Join(",", new[] { "Mon", "Tue", "Wed", "Thu", "Fri" }.Select(static day => $"\"{day}\":{Segment}")) + "}}");

    private static readonly DayRules Seed = new(IsoDayOfWeek.Monday, 1, Fixtures.Night, Fixtures.MixedThreshold);

    private static readonly DateTimeZone MexicoCity = Fixtures.Zone("America/Mexico_City");

    private static readonly DaySchedule Assignment = new(
        Guid.Parse("80000000-0000-7000-8000-000000000001"),
        ScheduleAssignmentTarget.Employee,
        Guid.Parse("30000000-0000-7000-8000-000000000001"),
        false,
        Guid.Parse("90000000-0000-7000-8000-000000000001"),
        Guid.Parse("90000000-0000-7000-8000-000000000002"),
        1,
        false,
        "Fixed");

    private static readonly LocalDate Monday = new(2027, 1, 4);

    private static readonly LocalDate Saturday = new(2027, 1, 9);

    private static readonly LocalDate Sunday = new(2027, 1, 10);

    [Fact]
    public void RN_047_a_change_to_a_shift_longer_than_the_daily_maximum_of_its_type_warns_by_article_61_on_its_date()
    {
        var warning = Warnings(Monday, Fixtures.Day("08:00", "18:00")).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.DailyMaxExceeded);
        warning.LegalBasis.ShouldBe("LFT 61");
        warning.Day.ShouldBe("Mon");
        warning.Date.ShouldBe(Monday);
        warning.From.ShouldBe(Monday);
        warning.Message.ShouldBe("El lunes 4-ene-2027 programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).");

        // The maximum is the one of the legal values in force: eight hours of night (maximum 7) warn, and eight of day do not until a maximum of 7.
        Warnings(Monday, Fixtures.Day("22:00", "06:00")).ShouldHaveSingleItem().Message
            .ShouldBe("El lunes 4-ene-2027 programa 8 h y el máximo diario de una jornada nocturna es de 7 h (art. 61).");
        Warnings(Monday, Fixtures.Day("06:00", "14:00")).ShouldBeEmpty();
        Warnings(Monday, Fixtures.Day("06:00", "14:00"), Limits(Monday, dailyDayHours: 7)).ShouldHaveSingleItem().Code.ShouldBe(ScheduleWarnings.DailyMaxExceeded);
    }

    [Fact]
    public void RN_047_a_change_to_a_continuous_shift_without_its_rest_warns_by_article_63()
    {
        var warning = Warnings(Monday, Fixtures.Day("07:00", "15:00", continuous: true)).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.ContinuousShiftWithoutBreak);
        warning.LegalBasis.ShouldBe("LFT 63");
        warning.Day.ShouldBe("Mon");
        warning.Date.ShouldBe(Monday);
        warning.Message.ShouldBe("El lunes 4-ene-2027 es una jornada continua sin un descanso de al menos 30 minutos (art. 63).");

        Warnings(
            Monday,
            Fixtures.Day("07:00", "15:00", """{"type":"Rest","window":["11:00","11:30"],"expectedMinutes":30,"computable":true}""", continuous: true))
            .ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-016")]
    public void RN_047_a_shift_on_the_free_Saturday_of_a_week_of_40_hours_exceeds_the_weekly_maximum_of_46_hours_of_2027()
    {
        // 40 h from Monday to Friday and 8 more on Saturday 9-ene-2027: 48 h, over the 46 h of 2027 and at the 48 h of 2026.
        var warning = Warnings(Saturday, Fixtures.Day("06:00", "14:00")).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.WeeklyMaxExceeded);
        warning.LegalBasis.ShouldBe("LFT 59");
        warning.Day.ShouldBeNull();
        warning.Date.ShouldBe(Monday, "the week is told by its first day");
        warning.From.ShouldBe(Saturday, "it applies from the day of the change");
        warning.Message.ShouldBe("La semana del lunes 4-ene-2027 programa 48 h y excede el máximo semanal de 46 h vigente en 2027 (art. 59).");

        Warnings(Saturday, Fixtures.Day("06:00", "14:00"), Limits(Monday, weeklyHours: 48)).ShouldBeEmpty();
    }

    [Fact]
    public void RN_047_a_change_answers_only_for_the_hours_it_adds_to_a_week_already_over_the_maximum()
    {
        // With a maximum of 38 h (a company that improves art. 59) the week of 40 h is already over: the same eight hours, or fewer, do not warn again.
        var limits = Limits(Monday, weeklyHours: 38);
        Warnings(Monday, Fixtures.Day("06:00", "14:00"), limits).ShouldBeEmpty();
        Warnings(Monday, Fixtures.Day("09:00", "13:00"), limits).ShouldBeEmpty();
        Warnings(Monday, null, limits).ShouldBeEmpty();

        Warnings(Saturday, Fixtures.Day("09:00", "13:00"), limits).ShouldHaveSingleItem().Message
            .ShouldBe("La semana del lunes 4-ene-2027 programa 44 h y excede el máximo semanal de 38 h vigente en 2027 (art. 59).");
    }

    [Fact]
    public void RN_047_a_shift_on_the_only_rest_day_of_the_week_warns_by_article_69()
    {
        // RF-TUR-008 on a change: Sunday 10-ene-2027 is the rest day of the week; four hours on it leave the week without one (and within 46 h).
        var warning = Warnings(Sunday, Fixtures.Day("09:00", "13:00")).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.NoWeeklyRestDay);
        warning.LegalBasis.ShouldBe("LFT 69");
        warning.Day.ShouldBeNull();
        warning.Date.ShouldBe(Monday);
        warning.Message.ShouldBe("La semana del lunes 4-ene-2027 queda con 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).");
    }

    [Fact]
    public void RN_047_a_change_that_makes_seven_programmed_days_in_a_row_across_two_weeks_warns_by_article_69_on_its_date()
    {
        // Sunday 3-ene-2027 was already given a shift: Saturday 9 with one makes seven programmed days in a row, from Sunday 3 to Saturday 9, while the
        // week of Monday 4 keeps its rest day on Sunday 10.
        var days = Base(Saturday);
        var index = days.FindIndex(static day => day.Date == new LocalDate(2027, 1, 3));
        days[index] = EffectiveDays.Override(days[index], Change(), Fixtures.Day("09:00", "13:00"), Seed);

        var warning = Warnings(Saturday, Fixtures.Day("09:00", "13:00"), days: days).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.NoWeeklyRestDay);
        warning.Day.ShouldBe("Sat");
        warning.Date.ShouldBe(Saturday);
        warning.Message.ShouldBe("Con el cambio, el sábado 9-ene-2027 hace 7 días programados seguidos: no cumple 1 día de descanso por cada 6 trabajados (art. 69).");

        // Without the shift of Sunday 3, Monday to Saturday are six days in a row: no warning.
        Warnings(Saturday, Fixtures.Day("09:00", "13:00")).ShouldBeEmpty();
    }

    [Fact]
    public void RN_047_the_rest_days_of_the_week_and_the_run_are_the_ones_of_the_legal_values_in_force()
    {
        // A company that gives two rest days for each six worked (level M): Saturday with four hours makes six programmed days in a row, more than five.
        Warnings(Saturday, Fixtures.Day("09:00", "13:00"), Limits(Monday, restDays: 2)).ShouldHaveSingleItem().Message
            .ShouldBe("Con el cambio, el sábado 9-ene-2027 hace 6 días programados seguidos: no cumple 2 días de descanso por cada 6 trabajados (art. 69).");
    }

    [Fact]
    public void RN_047_a_change_to_rest_or_to_a_shift_within_the_limits_does_not_warn()
    {
        Warnings(Monday, null).ShouldBeEmpty();
        Warnings(Sunday, null).ShouldBeEmpty();
        Warnings(Monday, Fixtures.Day("22:00", "05:00")).ShouldBeEmpty();
    }

    [Fact]
    public void RN_047_a_change_on_a_worker_without_schedule_warns_only_for_its_own_day()
    {
        // RN-044: a worker without schedule has no rest day nor programmed days; one shift of eight hours adds neither a week without rest nor a run.
        var days = Enumerable.Range(-6, 13).Select(offset => EffectiveDays.Resolve(Monday.PlusDays(offset), MexicoCity, null, null, [], Seed)).ToList();

        Warnings(Monday, Fixtures.Day("06:00", "14:00"), days: days).ShouldBeEmpty();
        Warnings(Monday, Fixtures.Day("06:00", "16:00"), days: days).ShouldHaveSingleItem().Code.ShouldBe(ScheduleWarnings.DailyMaxExceeded);
    }

    [Fact]
    public void RN_047_a_designated_holiday_is_evaluated_as_a_programmed_day()
    {
        // Friday 8-ene-2027 with a holiday of the calendar, designated to be worked with ten hours: art. 61 on it, and 42 h in the week.
        var holiday = new DayHoliday("Calendar", "Company", null, Guid.Parse("70000000-0000-7000-8000-000000000001"));
        var friday = new LocalDate(2027, 1, 8);
        var days = Base(friday);
        var index = days.FindIndex(day => day.Date == friday);
        days[index] = EffectiveDays.Resolve(friday, MexicoCity, Assignment, FiveByTwo, [holiday], Seed);
        var shift = Fixtures.Day("08:00", "18:00");
        var changed = EffectiveDays.Override(days[index], Change(designated: true), shift, Seed);

        changed.DesignatedToWork.ShouldBeTrue();
        ScheduleWarnings.OfOverride(changed, days, shift, IsoDayOfWeek.Monday, Limits(Monday)).ShouldHaveSingleItem().Message
            .ShouldBe("El viernes 8-ene-2027 programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).");
    }

    [Fact]
    public void RN_047_the_days_around_a_change_hold_its_own()
    {
        var days = Base(Monday).Where(static day => day.Date != Monday).ToList();
        var changed = EffectiveDays.Override(EffectiveDays.Resolve(Monday, MexicoCity, Assignment, FiveByTwo, [], Seed), Change(rest: true), null, null);

        Should.Throw<ArgumentException>(() => ScheduleWarnings.OfOverride(changed, days, null, IsoDayOfWeek.Monday, Limits(Monday)));
    }

    private static IReadOnlyList<ScheduleWarning> Warnings(LocalDate date, DayDefinition? shift, ScheduleLimits? limits = null, List<EffectiveDay>? days = null)
    {
        days ??= Base(date);
        var unchanged = days.Single(day => day.Date == date);
        var changed = EffectiveDays.Override(unchanged, Change(rest: shift is null), shift, shift is null ? null : Seed);
        return ScheduleWarnings.OfOverride(changed, days, shift, IsoDayOfWeek.Monday, limits ?? Limits(Monday));
    }

    /// <summary>The days of the 5x2 from six days before to six days after <paramref name="date"/>.</summary>
    private static List<EffectiveDay> Base(LocalDate date) =>
        [.. Enumerable.Range(-6, 13).Select(offset => EffectiveDays.Resolve(date.PlusDays(offset), MexicoCity, Assignment, FiveByTwo, [], Seed))];

    private static DayOverride Change(bool rest = false, bool designated = false) => rest
        ? new(Guid.CreateVersion7(), null, null, null, null, false)
        : new(Guid.CreateVersion7(), Guid.Parse("30000000-0000-7000-8000-000000000009"), Guid.Parse("90000000-0000-7000-8000-000000000009"), 1, "Fixed", designated);

    private static ScheduleLimits Limits(LocalDate from, int restDays = 1, int weeklyHours = 46, int dailyDayHours = 8) => new(
        from,
        Fixtures.Night,
        Fixtures.MixedThreshold,
        Duration.FromHours(dailyDayHours),
        Duration.FromHours(7),
        Duration.FromMinutes(450),
        Duration.FromHours(weeklyHours),
        30,
        restDays);
}
