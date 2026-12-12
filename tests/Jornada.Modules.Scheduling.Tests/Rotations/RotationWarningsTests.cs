using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Rotations;

/// <summary>
/// The warning of art. 69 on a rotation (RN-047: "&gt; 6 días programados consecutivos o semana sin <c>RestDay</c>"; RF-TUR-008 CA1): every seven days in a
/// row of the cycle, across its end too, hold the rest days of <c>weekly_rest_days_per_6_worked</c> in force.
/// </summary>
public sealed class RotationWarningsTests
{
    private static readonly LocalDate Anchor = new(2027, 1, 4);

    private static readonly LocalDate From = new(2027, 1, 4);

    [Fact]
    public void RN_047_a_rotation_with_seven_days_in_a_row_warns_that_it_does_not_give_one_rest_day_for_each_six_worked()
    {
        // RF-TUR-008 CA1, the rule ("no cumple 1 día de descanso por cada 6 trabajados"); the warning when the rotation is saved comes with part 3e.
        var warning = ScheduleWarnings.OfRotation(Rotation("WWWWWWWRRRRRRR"), [Limits(From, restDays: 1)]).ShouldHaveSingleItem();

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
        ScheduleWarnings.OfRotation(Rotation(cycle), [Limits(From, restDays: 1)]).ShouldBeEmpty();

    [Fact]
    public void RN_047_seven_days_in_a_row_across_the_end_of_the_cycle_warn_from_where_they_start()
    {
        // Positions 8, 9 and 10 and then 1 to 4 of the next turn of the cycle: the windows from position 8 fall short, and so does no other.
        ScheduleWarnings.OfRotation(Rotation("WWWWRRRWWW"), [Limits(From, restDays: 1)]).Select(static warning => warning.Message).ShouldBe(
        [
            "Los 7 días seguidos desde el día 8 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).",
        ]);

        // Ten days in a row from position 20 across the end: a single warning, from where the run starts, not from position 1.
        var longRun = "WWWWWWWW" + new string('R', 11) + "WW";
        ScheduleWarnings.OfRotation(Rotation(longRun), [Limits(From, restDays: 1)]).ShouldHaveSingleItem().Message.ShouldStartWith(
            "Los 7 días seguidos desde el día 20 del ciclo");
    }

    [Fact]
    public void RN_047_each_run_without_rest_warns_once_and_a_cycle_that_always_works_warns_from_its_first_day()
    {
        ScheduleWarnings.OfRotation(Rotation("WWWWWWWRWWWWWWWR"), [Limits(From, restDays: 1)]).Select(static warning => warning.Message).ShouldBe(
        [
            "Los 7 días seguidos desde el día 1 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).",
            "Los 7 días seguidos desde el día 9 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).",
        ]);

        ScheduleWarnings.OfRotation(Rotation("WW"), [Limits(From, restDays: 1)]).ShouldHaveSingleItem().Message.ShouldStartWith(
            "Los 7 días seguidos desde el día 1 del ciclo tienen 0 días");
    }

    [Fact]
    public void RN_047_the_rest_days_of_every_seven_days_are_the_ones_in_force_in_each_set_of_legal_values()
    {
        // A company that improves art. 69 to two rest days (level M) from 1 March 2027: six days on and one off warns only from then.
        var march = new LocalDate(2027, 3, 1);
        var warning = ScheduleWarnings.OfRotation(Rotation("WWWWWWR"), [Limits(From, restDays: 1), Limits(march, restDays: 2)]).ShouldHaveSingleItem();

        warning.From.ShouldBe(march);
        warning.Message.ShouldBe("Los 7 días seguidos desde el día 1 del ciclo tienen 1 día de descanso: no cumple 2 días de descanso por cada 6 trabajados (art. 69).");

        // The same warning under two sets is kept once, with the first day it applies.
        ScheduleWarnings.OfRotation(Rotation("WWWWWWWR"), [Limits(From, restDays: 1), Limits(march, restDays: 1)]).ShouldHaveSingleItem().From.ShouldBe(From);
    }

    private static ShiftRotationCycle Rotation(string cycle) => new(Anchor, ShiftRotationCycleTests.Cycle(cycle));

    private static ScheduleLimits Limits(LocalDate from, int restDays) => new(
        from,
        Fixtures.Night,
        Fixtures.MixedThreshold,
        Duration.FromHours(8),
        Duration.FromHours(7),
        Duration.FromMinutes(450),
        Duration.FromHours(46),
        30,
        restDays);
}
