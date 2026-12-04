using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>
/// The warnings of RN-047 on a version (RF-TUR-002, RF-TUR-005, RF-TUR-006 CA2): the daily maximum of art. 61 by the type of each day, the weekly maximum of
/// art. 59 in force, the rest of a continuous workday of art. 63 and the rest day of art. 69, with the values of the seed <c>LFT-2026-05</c>.
/// </summary>
public sealed class ScheduleWarningsTests
{
    private static readonly string[] SixDays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    private static readonly string[] Week = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    private static readonly string[] WorkDays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    [Fact]
    public void RF_TUR_002_CA1_six_days_of_eight_hours_in_2027_exceed_the_weekly_maximum_of_46_hours()
    {
        var warning = ScheduleWarnings.Of(Same(SixDays, "08:00", "16:00"), [Limits(new LocalDate(2027, 1, 4), weeklyHours: 46)]).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.WeeklyMaxExceeded);
        warning.LegalBasis.ShouldBe("LFT 59");
        warning.Day.ShouldBeNull();
        warning.From.ShouldBe(new LocalDate(2027, 1, 4));
        warning.Message.ShouldBe("48 h programadas exceden el máximo semanal de 46 h vigente en 2027.");

        ScheduleWarnings.Of(Same(SixDays, "08:00", "16:00"), [Limits(new LocalDate(2026, 6, 1), weeklyHours: 48)]).ShouldBeEmpty("48 h are the maximum of 2026");
    }

    [Fact]
    public void RF_TUR_002_CA2_a_day_of_ten_hours_in_a_day_workday_exceeds_the_daily_maximum_of_article_61()
    {
        var definition = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"08:00","end":"18:00"}]},"Tue":{"segments":[{"start":"08:00","end":"16:00"}]}}}
            """);

        var warning = ScheduleWarnings.Of(definition, [Limits(new LocalDate(2027, 1, 4))]).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.DailyMaxExceeded);
        warning.LegalBasis.ShouldBe("LFT 61");
        warning.Day.ShouldBe("Mon");
        warning.Message.ShouldBe("El lunes programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).");
    }

    [Theory]
    // RF-TUR-005: the maximum is the one of the type of the day (CA1, 18:00 to 01:00 is night; CA2, 15:00 to 22:30 is mixed).
    [InlineData("18:00", "01:00", null)]
    [InlineData("18:00", "01:30", "El lunes programa 7.5 h y el máximo diario de una jornada nocturna es de 7 h (art. 61).")]
    [InlineData("15:00", "22:30", null)]
    [InlineData("14:30", "22:30", "El lunes programa 8 h y el máximo diario de una jornada mixta es de 7.5 h (art. 61).")]
    [InlineData("06:00", "14:00", null)]
    public void RF_TUR_005_the_daily_maximum_is_the_one_of_the_type_of_each_day(string start, string end, string? message)
    {
        var definition = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":""" + $"\"{start}\",\"end\":\"{end}\"}}]}}}}}}");

        ScheduleWarnings.Of(definition, [Limits(new LocalDate(2027, 1, 4))]).Select(static warning => warning.Message).ShouldBe(message is null ? [] : [message]);
    }

    [Fact]
    public void RF_TUR_006_CA2_a_continuous_workday_of_eight_hours_without_a_break_is_warned_and_one_with_half_an_hour_is_not()
    {
        var without = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true}}}""");
        var warning = ScheduleWarnings.Of(without, [Limits(new LocalDate(2027, 1, 4))]).ShouldHaveSingleItem();
        warning.Code.ShouldBe(ScheduleWarnings.ContinuousShiftWithoutBreak);
        warning.LegalBasis.ShouldBe("LFT 63");
        warning.Message.ShouldBe("El lunes es una jornada continua sin un descanso de al menos 30 minutos (art. 63).");

        var withBreak = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true,"breaks":[{"type":"Rest","window":["11:00","11:30"],"expectedMinutes":30,"computable":true}]}}}
            """);
        ScheduleWarnings.Of(withBreak, [Limits(new LocalDate(2027, 1, 4))]).ShouldBeEmpty();

        var shortBreak = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true,"breaks":[{"type":"Rest","window":["11:00","11:20"],"expectedMinutes":20,"computable":true}]}}}
            """);
        ScheduleWarnings.Of(shortBreak, [Limits(new LocalDate(2027, 1, 4))]).Select(static warning => warning.Code).ShouldBe([ScheduleWarnings.ContinuousShiftWithoutBreak]);

        var split = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"07:00","end":"15:00"}]}}}""");
        ScheduleWarnings.Of(split, [Limits(new LocalDate(2027, 1, 4))]).ShouldBeEmpty("a day not marked continuous is not one (SUPUESTO)");
    }

    [Theory]
    [InlineData("12:00", "13:00", 60, false)]
    [InlineData("16:45", "17:45", 60, true)]
    [InlineData("16:15", "17:15", 60, false)]
    [InlineData("08:45", "09:20", 35, true)]
    [InlineData("08:30", "09:30", 45, false)]
    public void The_rest_of_article_63_is_the_part_of_the_break_inside_the_workday(string from, string to, int expected, bool warned)
    {
        // MAJOR of #126: a window may overlap the workday by a few minutes; what counts is min(expectedMinutes, |segments ∩ window|), as RN-026 deducts.
        var definition = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}],"continuous":true,"breaks":[{"type":"Meal","window":["FROM","TO"],"expectedMinutes":MINUTES,"computable":true}]}}}
            """.Replace("FROM", from, StringComparison.Ordinal).Replace("TO", to, StringComparison.Ordinal).Replace("MINUTES", expected.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

        ScheduleWarnings.Of(definition, [Limits(new LocalDate(2027, 1, 4))]).Select(static warning => warning.Code)
            .ShouldBe(warned ? [ScheduleWarnings.ContinuousShiftWithoutBreak] : []);
    }

    [Theory]
    [InlineData("Meal", false)]
    [InlineData("Rest", false)]
    [InlineData("Lactation", true)]
    [InlineData("UncountedTravel", true)]
    [InlineData("Personal", true)]
    public void Only_a_meal_or_a_rest_is_the_rest_of_a_continuous_workday(string type, bool warned)
    {
        // SUPUESTO (MINOR of #126): a nursing break is another right (art. 170 fr. IV), a trip is no rest and a personal break is not one granted.
        var definition = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}],"continuous":true,"breaks":[{"type":"TYPE","window":["12:00","12:30"],"expectedMinutes":30,"computable":true}]}}}
            """.Replace("TYPE", type, StringComparison.Ordinal));

        ScheduleWarnings.Of(definition, [Limits(new LocalDate(2027, 1, 4))]).Select(static warning => warning.Code)
            .ShouldBe(warned ? [ScheduleWarnings.ContinuousShiftWithoutBreak] : []);
    }

    [Fact]
    public void A_week_without_a_rest_day_is_warned_by_article_69()
    {
        var warnings = ScheduleWarnings.Of(Same(Week, "09:00", "13:00"), [Limits(new LocalDate(2027, 1, 4))]);

        var warning = warnings.ShouldHaveSingleItem();
        warning.Code.ShouldBe(ScheduleWarnings.NoWeeklyRestDay);
        warning.LegalBasis.ShouldBe("LFT 69");
        warning.Message.ShouldBe("La semana programa 7 días y deja sin el descanso semanal del art. 69.");
        ScheduleWarnings.Of(Same(SixDays, "09:00", "13:00"), [Limits(new LocalDate(2027, 1, 4))]).ShouldBeEmpty();
    }

    [Fact]
    public void Each_set_of_legal_values_is_evaluated_from_its_first_day_and_a_repeated_warning_is_kept_once()
    {
        // 45 h a week, no day over 8 h: within the 46 h of 2027 and over the 44 h of 2028.
        var definition = Fixtures.Definition("{\"days\":{" + string.Join(',', WorkDays.Select(static day => $$"""
            "{{day}}":{"segments":[{"start":"08:00","end":"16:00"}]}
            """)) + ""","Sat":{"segments":[{"start":"08:00","end":"13:00"}]}}}""");

        var warnings = ScheduleWarnings.Of(definition, [Limits(new LocalDate(2027, 12, 6), weeklyHours: 46), Limits(new LocalDate(2028, 1, 1), weeklyHours: 44)]);

        var warning = warnings.ShouldHaveSingleItem();
        warning.From.ShouldBe(new LocalDate(2028, 1, 1));
        warning.Message.ShouldBe("45 h programadas exceden el máximo semanal de 44 h vigente en 2028.");

        // The same daily excess under two sets is one warning, from the first.
        var tenHours = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"08:00","end":"18:00"}]}}}""");
        ScheduleWarnings.Of(tenHours, [Limits(new LocalDate(2027, 12, 6)), Limits(new LocalDate(2028, 1, 1), weeklyHours: 44)])
            .ShouldHaveSingleItem().From.ShouldBe(new LocalDate(2027, 12, 6));
    }

    [Fact]
    public void Every_rule_comes_at_once_in_the_order_of_the_days()
    {
        var definition = Fixtures.Definition("""
            {"days":{
              "Mon":{"segments":[{"start":"06:00","end":"16:00"}],"continuous":true},
              "Tue":{"segments":[{"start":"06:00","end":"16:00"}]},
              "Wed":{"segments":[{"start":"06:00","end":"14:00"}]},
              "Thu":{"segments":[{"start":"06:00","end":"14:00"}]},
              "Fri":{"segments":[{"start":"06:00","end":"14:00"}]},
              "Sat":{"segments":[{"start":"06:00","end":"14:00"}]},
              "Sun":{"segments":[{"start":"06:00","end":"10:00"}]}}}
            """);

        ScheduleWarnings.Of(definition, [Limits(new LocalDate(2027, 1, 4))]).Select(static warning => (warning.Code, warning.Day)).ShouldBe(
        [
            (ScheduleWarnings.DailyMaxExceeded, "Mon"),
            (ScheduleWarnings.ContinuousShiftWithoutBreak, "Mon"),
            (ScheduleWarnings.DailyMaxExceeded, "Tue"),
            (ScheduleWarnings.WeeklyMaxExceeded, null),
            (ScheduleWarnings.NoWeeklyRestDay, null),
        ]);
    }

    /// <summary>The same hours on each of <paramref name="days"/>.</summary>
    private static ScheduleDefinition Same(string[] days, string start, string end) =>
        Fixtures.Definition("{\"days\":{" + string.Join(',', days.Select(day => $$"""
            "{{day}}":{"segments":[{"start":"{{start}}","end":"{{end}}"}]}
            """)) + "}}");

    /// <summary>The values of the seed in force from <paramref name="from"/>, with the weekly maximum of its year.</summary>
    private static ScheduleLimits Limits(LocalDate from, int weeklyHours = 46) => new(
        from,
        Fixtures.Night,
        Fixtures.MixedThreshold,
        Duration.FromHours(8),
        Duration.FromHours(7),
        Duration.FromMinutes(450),
        Duration.FromHours(weeklyHours),
        30,
        1);
}
