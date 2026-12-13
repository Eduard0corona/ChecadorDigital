using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Rotations;

/// <summary>
/// RN-047 on a rotation, with the shifts of its versions: the daily maximum of art. 61 by the type of each shift, the rest of a continuous shift of art. 63,
/// the weekly maximum of art. 59 over every seven days in a row of the cycle (part 3b) and the rest days of art. 69 over the same windows (RN-047: "&gt; 6
/// días programados consecutivos o semana sin <c>RestDay</c>"; RF-TUR-008 CA1; part 3a), across the end of the cycle too, with the values in force.
/// </summary>
public sealed class RotationWarningsTests
{
    private static readonly LocalDate Anchor = new(2027, 1, 4);

    private static readonly LocalDate From = new(2027, 1, 4);

    /// <summary>The shift of each letter of a cycle, each one the Monday of its own version; <c>R</c> rests.</summary>
    private static readonly Dictionary<char, string> Shifts = new()
    {
        // Four hours: no rule but art. 69 (part 3a).
        ['W'] = """{"segments":[{"start":"09:00","end":"13:00"}]}""",
        // Eight hours of day, the maximum of art. 61.
        ['E'] = """{"segments":[{"start":"06:00","end":"14:00"}]}""",
        // A minute over it.
        ['e'] = """{"segments":[{"start":"06:00","end":"14:01"}]}""",
        // Ten hours of day.
        ['T'] = """{"segments":[{"start":"08:00","end":"18:00"}]}""",
        // Five hours of day.
        ['F'] = """{"segments":[{"start":"08:00","end":"13:00"}]}""",
        // Eight hours of night (maximum 7) and eight hours mixed (150 night minutes, maximum 7.5).
        ['N'] = """{"segments":[{"start":"22:00","end":"06:00"}]}""",
        ['M'] = """{"segments":[{"start":"14:30","end":"22:30"}]}""",
        // Continuous shifts of eight hours: without a break, with a rest of 30 minutes and with one of 29.
        ['C'] = """{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true}""",
        ['B'] = """{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true,"breaks":[{"type":"Rest","window":["11:00","11:30"],"expectedMinutes":30,"computable":true}]}""",
        ['b'] = """{"segments":[{"start":"07:00","end":"15:00"}],"continuous":true,"breaks":[{"type":"Rest","window":["11:00","11:29"],"expectedMinutes":29,"computable":true}]}""",
    };

    private static readonly Dictionary<char, Guid> VersionIds = Shifts.Keys.ToDictionary(static letter => letter, static _ => Guid.CreateVersion7());

    private static readonly Dictionary<Guid, ScheduleDefinition> Versions = Shifts.ToDictionary(
        static pair => VersionIds[pair.Key], static pair => Fixtures.Definition("{\"days\":{\"Mon\":" + pair.Value + "}}"));

    [Fact]
    public void RN_047_a_rotation_with_seven_days_in_a_row_warns_that_it_does_not_give_one_rest_day_for_each_six_worked()
    {
        // RF-TUR-008 CA1, the rule ("no cumple 1 día de descanso por cada 6 trabajados"); the warning when the rotation is saved comes with part 3e.
        var warning = ScheduleWarnings.OfRotation(Rotation("WWWWWWWRRRRRRR"), Versions, [Limits(From, restDays: 1)]).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.NoWeeklyRestDay);
        warning.LegalBasis.ShouldBe("LFT 69");
        warning.Day.ShouldBeNull();
        warning.From.ShouldBe(From);
        warning.Message.ShouldBe("Los 7 días seguidos desde el día 1 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).");
    }

    [Theory]
    [InlineData("WWWWWWR")]
    [InlineData("WWWWWWRR")]
    [InlineData("WWWWRRRR")]
    [InlineData("WWWWRR")]
    [InlineData("WWR")]
    [InlineData("RWWWWWWRWWWWWW")]
    public void RN_047_a_rotation_that_never_works_more_than_six_days_in_a_row_does_not_warn(string cycle) =>
        ScheduleWarnings.OfRotation(Rotation(cycle), Versions, [Limits(From, restDays: 1)]).ShouldBeEmpty();

    [Fact]
    public void RN_047_seven_days_in_a_row_across_the_end_of_the_cycle_warn_from_where_they_start()
    {
        // Positions 8, 9 and 10 and then 1 to 4 of the next turn of the cycle: the windows from position 8 fall short, and so does no other.
        ScheduleWarnings.OfRotation(Rotation("WWWWRRRWWW"), Versions, [Limits(From, restDays: 1)]).Select(static warning => warning.Message).ShouldBe(
        [
            "Los 7 días seguidos desde el día 8 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).",
        ]);

        // Ten days in a row from position 20 across the end: a single warning, from where the run starts, not from position 1.
        var longRun = "WWWWWWWW" + new string('R', 11) + "WW";
        ScheduleWarnings.OfRotation(Rotation(longRun), Versions, [Limits(From, restDays: 1)]).ShouldHaveSingleItem().Message.ShouldStartWith(
            "Los 7 días seguidos desde el día 20 del ciclo");
    }

    [Fact]
    public void RN_047_each_run_without_rest_warns_once_and_a_cycle_that_always_works_warns_from_its_first_day()
    {
        ScheduleWarnings.OfRotation(Rotation("WWWWWWWRWWWWWWWR"), Versions, [Limits(From, restDays: 1)]).Select(static warning => warning.Message).ShouldBe(
        [
            "Los 7 días seguidos desde el día 1 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).",
            "Los 7 días seguidos desde el día 9 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).",
        ]);

        ScheduleWarnings.OfRotation(Rotation("WW"), Versions, [Limits(From, restDays: 1)]).ShouldHaveSingleItem().Message.ShouldStartWith(
            "Los 7 días seguidos desde el día 1 del ciclo tienen 0 días");
    }

    [Fact]
    public void RN_047_the_rest_days_of_every_seven_days_are_the_ones_in_force_in_each_set_of_legal_values()
    {
        // A company that improves art. 69 to two rest days (level M) from 1 March 2027: six days on and one off warns only from then.
        var march = new LocalDate(2027, 3, 1);
        var warning = ScheduleWarnings.OfRotation(Rotation("WWWWWWR"), Versions, [Limits(From, restDays: 1), Limits(march, restDays: 2)]).ShouldHaveSingleItem();

        warning.From.ShouldBe(march);
        warning.Message.ShouldBe("Los 7 días seguidos desde el día 1 del ciclo tienen 1 día de descanso: no cumple 2 días de descanso por cada 6 trabajados (art. 69).");

        // The same warning under two sets is kept once, with the first day it applies.
        ScheduleWarnings.OfRotation(Rotation("WWWWWWWR"), Versions, [Limits(From, restDays: 1), Limits(march, restDays: 1)]).ShouldHaveSingleItem().From.ShouldBe(From);
    }

    [Fact]
    public void RN_047_shifts_of_a_rotation_longer_than_the_daily_maximum_of_their_type_warn_by_article_61_with_their_positions()
    {
        // RF-TUR-002 CA2 on a rotation: positions 1 to 3 and 5 work 10 h of day and position 4 works 8 h, the maximum; one warning for the four.
        var warning = ScheduleWarnings.OfRotation(Rotation("TTTETRR"), Versions, [Limits(From, weeklyHours: 48)]).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.DailyMaxExceeded);
        warning.LegalBasis.ShouldBe("LFT 61");
        warning.Day.ShouldBeNull();
        warning.Date.ShouldBeNull();
        warning.From.ShouldBe(From);
        warning.Message.ShouldBe("Los días 1 a 3 y 5 del ciclo programan 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).");

        ScheduleWarnings.OfRotation(Rotation("ETRR"), Versions, [Limits(From)]).ShouldHaveSingleItem().Message
            .ShouldBe("El día 2 del ciclo programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).");
        ScheduleWarnings.OfRotation(Rotation("TTRR"), Versions, [Limits(From)]).ShouldHaveSingleItem().Message
            .ShouldStartWith("Los días 1 y 2 del ciclo programan 10 h");
    }

    [Fact]
    public void RN_047_shifts_of_the_same_hours_and_type_warn_together_and_the_others_apart()
    {
        // RF-TUR-005 on a rotation: eight hours of night (maximum 7) on positions 1 and 3 and eight hours mixed (maximum 7.5) on position 2.
        ScheduleWarnings.OfRotation(Rotation("NMNRRRR"), Versions, [Limits(From)]).Select(static warning => warning.Message).ShouldBe(
        [
            "Los días 1 y 3 del ciclo programan 8 h y el máximo diario de una jornada nocturna es de 7 h (art. 61).",
            "El día 2 del ciclo programa 8 h y el máximo diario de una jornada mixta es de 7.5 h (art. 61).",
        ]);
    }

    [Theory]
    [InlineData("06:00", "14:00", null)]
    [InlineData("06:00", "14:01", "El día 1 del ciclo programa 8.02 h y el máximo diario de una jornada diurna es de 8 h (art. 61).")]
    [InlineData("22:00", "05:00", null)]
    [InlineData("22:00", "05:01", "El día 1 del ciclo programa 7.02 h y el máximo diario de una jornada nocturna es de 7 h (art. 61).")]
    [InlineData("15:00", "22:30", null)]
    [InlineData("15:00", "22:31", "El día 1 del ciclo programa 7.52 h y el máximo diario de una jornada mixta es de 7.5 h (art. 61).")]
    public void RN_047_a_shift_of_a_rotation_exactly_at_the_daily_maximum_of_its_type_does_not_warn_and_one_minute_over_does(string start, string end, string? message)
    {
        var id = Guid.CreateVersion7();
        var versions = new Dictionary<Guid, ScheduleDefinition>
        {
            [id] = Fixtures.Definition("""{"days":{"Mon":{"segments":[{"start":"START","end":"END"}]}}}""".Replace("START", start, StringComparison.Ordinal).Replace("END", end, StringComparison.Ordinal)),
        };
        var rotation = new ShiftRotationCycle(Anchor, [RotationPosition.Of(id, IsoDayOfWeek.Monday), RotationPosition.Rest]);

        ScheduleWarnings.OfRotation(rotation, versions, [Limits(From)]).Select(static warning => warning.Message).ShouldBe(message is null ? [] : [message]);
    }

    [Fact]
    public void RN_047_the_daily_maximum_of_a_rotation_is_the_one_of_the_legal_values()
    {
        // Eight hours of day are within the 8 h of the seed and over a maximum of 7 (a company that improves art. 61, level M).
        ScheduleWarnings.OfRotation(Rotation("ER"), Versions, [Limits(From)]).ShouldBeEmpty();
        ScheduleWarnings.OfRotation(Rotation("ER"), Versions, [Limits(From, dailyDayHours: 7)]).ShouldHaveSingleItem().Message
            .ShouldBe("El día 1 del ciclo programa 8 h y el máximo diario de una jornada diurna es de 7 h (art. 61).");
    }

    [Fact]
    public void RN_047_continuous_shifts_of_a_rotation_without_a_break_of_the_minimum_warn_by_article_63()
    {
        // RF-TUR-006 CA2 on a rotation: no break (position 1) and a rest of 29 minutes (position 3) fall short; 30 minutes (position 2) is the minimum.
        var warning = ScheduleWarnings.OfRotation(Rotation("CBbRRRR"), Versions, [Limits(From)]).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.ContinuousShiftWithoutBreak);
        warning.LegalBasis.ShouldBe("LFT 63");
        warning.Day.ShouldBeNull();
        warning.Message.ShouldBe("Los días 1 y 3 del ciclo son jornadas continuas sin un descanso de al menos 30 minutos (art. 63).");

        // The minimum is the one of the legal values (min_break_continuous_shift_minutes, level M): with 45, the rest of 30 minutes falls short too.
        ScheduleWarnings.OfRotation(Rotation("BR"), Versions, [Limits(From)]).ShouldBeEmpty();
        ScheduleWarnings.OfRotation(Rotation("BR"), Versions, [Limits(From, minBreakMinutes: 45)]).ShouldHaveSingleItem().Message
            .ShouldBe("El día 1 del ciclo es una jornada continua sin un descanso de al menos 45 minutos (art. 63).");
    }

    [Fact]
    [Trait("TST", "TST-016")]
    public void RN_047_six_shifts_of_eight_hours_and_one_rest_in_2027_exceed_the_weekly_maximum_of_46_hours()
    {
        // CP-16 and RF-TUR-002 CA1 on a rotation: every seven days in a row hold 48 h, over the 46 h of 2027 and at the 48 h of 2026.
        var january = new LocalDate(2027, 1, 4);
        var warning = ScheduleWarnings.OfRotation(Rotation("EEEEEER"), Versions, [Limits(january, weeklyHours: 46)]).ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.WeeklyMaxExceeded);
        warning.LegalBasis.ShouldBe("LFT 59");
        warning.Day.ShouldBeNull();
        warning.From.ShouldBe(january);
        warning.Message.ShouldBe("Los 7 días seguidos desde el día 1 del ciclo programan 48 h y exceden el máximo semanal de 46 h vigente en 2027.");

        ScheduleWarnings.OfRotation(Rotation("EEEEEER"), Versions, [Limits(new LocalDate(2026, 6, 1), weeklyHours: 48)]).ShouldBeEmpty("48 h are the maximum of 2026");
        Weekly("EEEEEeR", new LocalDate(2026, 6, 1), weeklyHours: 48).ShouldBe(
            ["Los 7 días seguidos desde el día 1 del ciclo programan 48.02 h y exceden el máximo semanal de 48 h vigente en 2026."]);
    }

    [Fact]
    public void RN_047_the_weekly_maximum_of_a_rotation_is_checked_on_every_seven_days_in_a_row_and_names_the_longest_of_each_run()
    {
        // Seven shifts of 8 h and seven rests: the windows from positions 14, 1 and 2 hold 48, 56 and 48 h; one warning, with the longest.
        Weekly("EEEEEEERRRRRRR", From).ShouldBe(
            ["Los 7 días seguidos desde el día 1 del ciclo programan 56 h y exceden el máximo semanal de 46 h vigente en 2027."]);

        // Across the end of the cycle: positions 8 to 10 and 1 to 4 hold 56 h.
        Weekly("EEEERRREEE", From).ShouldBe(
            ["Los 7 días seguidos desde el día 8 del ciclo programan 56 h y exceden el máximo semanal de 46 h vigente en 2027."]);

        // Two runs over 50 h, one warning each.
        Weekly("EEEEEEEREEEEEEER", From, weeklyHours: 50).ShouldBe(
        [
            "Los 7 días seguidos desde el día 1 del ciclo programan 56 h y exceden el máximo semanal de 50 h vigente en 2027.",
            "Los 7 días seguidos desde el día 9 del ciclo programan 56 h y exceden el máximo semanal de 50 h vigente en 2027.",
        ]);
    }

    [Fact]
    public void RN_047_each_set_of_legal_values_is_evaluated_on_a_rotation_and_a_repeated_warning_is_kept_once()
    {
        // 45 h every seven days: within the 46 h of 2027 and over the 44 h of 2028.
        var december = new LocalDate(2027, 12, 6);
        var newYear = new LocalDate(2028, 1, 1);
        var warning = ScheduleWarnings.OfRotation(Rotation("EEEEEFR"), Versions, [Limits(december, weeklyHours: 46), Limits(newYear, weeklyHours: 44)]).ShouldHaveSingleItem();

        warning.From.ShouldBe(newYear);
        warning.Message.ShouldBe("Los 7 días seguidos desde el día 1 del ciclo programan 45 h y exceden el máximo semanal de 44 h vigente en 2028.");

        // The same daily excess under two sets is one warning, from the first.
        ScheduleWarnings.OfRotation(Rotation("TRR"), Versions, [Limits(december), Limits(newYear, weeklyHours: 44)]).ShouldHaveSingleItem().From.ShouldBe(december);
    }

    [Fact]
    public void RN_047_every_rule_of_a_rotation_comes_at_once_in_the_order_of_its_articles()
    {
        // Ten hours on position 1, a continuous shift without a break on position 2, and seven shifts in a row holding 58 h.
        ScheduleWarnings.OfRotation(Rotation("TCEEEEERRRRRRR"), Versions, [Limits(From)]).Select(static warning => warning.Code).ShouldBe(
        [
            ScheduleWarnings.DailyMaxExceeded,
            ScheduleWarnings.ContinuousShiftWithoutBreak,
            ScheduleWarnings.WeeklyMaxExceeded,
            ScheduleWarnings.NoWeeklyRestDay,
        ]);
    }

    [Fact]
    public void A_shift_whose_version_is_not_given_or_does_not_work_that_day_is_refused()
    {
        // Part 3e checks against the database that each version exists in the tenant and works the day of its shift; here it is a mistake of the caller.
        Should.Throw<ArgumentException>(() => ScheduleWarnings.OfRotation(Rotation("ER"), new Dictionary<Guid, ScheduleDefinition>(), [Limits(From)]));

        var tuesday = new ShiftRotationCycle(Anchor, [RotationPosition.Of(VersionIds['E'], IsoDayOfWeek.Tuesday), RotationPosition.Rest]);
        Should.Throw<ArgumentException>(() => ScheduleWarnings.OfRotation(tuesday, Versions, [Limits(From)]));
    }

    /// <summary>A cycle written as letters of <see cref="Shifts"/>.</summary>
    private static ShiftRotationCycle Rotation(string cycle) =>
        new(Anchor, [.. cycle.Select(static letter => letter == 'R' ? RotationPosition.Rest : RotationPosition.Of(VersionIds[letter], IsoDayOfWeek.Monday))]);

    /// <summary>The messages of art. 59 of a cycle.</summary>
    private static string[] Weekly(string cycle, LocalDate from, int weeklyHours = 46) =>
        [.. ScheduleWarnings.OfRotation(Rotation(cycle), Versions, [Limits(from, weeklyHours: weeklyHours)])
            .Where(static warning => warning.Code == ScheduleWarnings.WeeklyMaxExceeded)
            .Select(static warning => warning.Message)];

    /// <summary>The values of the seed in force from <paramref name="from"/>, with the weekly maximum of 2027 unless another is given.</summary>
    private static ScheduleLimits Limits(LocalDate from, int restDays = 1, int weeklyHours = 46, int dailyDayHours = 8, int minBreakMinutes = 30) => new(
        from,
        Fixtures.Night,
        Fixtures.MixedThreshold,
        Duration.FromHours(dailyDayHours),
        Duration.FromHours(7),
        Duration.FromMinutes(450),
        Duration.FromHours(weeklyHours),
        minBreakMinutes,
        restDays);
}
