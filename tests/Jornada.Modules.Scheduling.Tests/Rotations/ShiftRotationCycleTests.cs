using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Rotations;

/// <summary>
/// The cycle of a rotation (06 ENT-ShiftRotation, RN-042, RF-TUR-003): the position of each date for a crew, before and after the anchor, and the kinds of
/// its days by calendar week (RN-041), as the effective schedule will read them (part 3e).
/// </summary>
public sealed class ShiftRotationCycleTests
{
    private static readonly Guid Morning = new("0193c2a4-1111-7000-8000-000000000001");

    private static readonly Guid Night = new("0193c2a4-2222-7000-8000-000000000002");

    /// <summary>Monday 6 September 2027, the first day of CP-19 (c).</summary>
    private static readonly LocalDate Monday = new(2027, 9, 6);

    [Fact]
    public void RN_042_a_cycle_of_21_days_anchored_on_1_January_gives_crew_B_with_offset_7_position_15_on_8_January()
    {
        // The example of RN-042 and RF-TUR-003: (7 + 7) mod 21 = 14, position 15 of the cycle counted from 1.
        var positions = Enumerable.Range(0, 21).Select(static index => RotationPosition.Of(index < 14 ? Morning : Night, IsoDayOfWeek.Monday)).ToArray();
        positions[14] = RotationPosition.Of(Night, IsoDayOfWeek.Friday);
        var rotation = new ShiftRotationCycle(new LocalDate(2027, 1, 1), positions);
        var eighth = new LocalDate(2027, 1, 8);

        rotation.Length.ShouldBe(21);
        rotation.PositionOn(eighth, 7).ShouldBe(14);
        rotation.On(eighth, 7).ShouldBe(RotationPosition.Of(Night, IsoDayOfWeek.Friday));
        rotation.PositionOn(eighth, 0).ShouldBe(7, "crew A, without offset");
        rotation.PositionOn(eighth, 14).ShouldBe(0, "crew C: (7 + 14) mod 21");
        rotation.PositionOn(new LocalDate(2027, 1, 1), 7).ShouldBe(7, "the anchor is position 0 only for offset 0");
    }

    [Fact]
    public void RN_042_the_cycle_goes_on_backwards_before_its_anchor()
    {
        var rotation = new ShiftRotationCycle(new LocalDate(2027, 1, 1), Cycle("WWWWWWWRRRRRRRWWWWWWW"));

        rotation.PositionOn(new LocalDate(2026, 12, 31), 0).ShouldBe(20);
        rotation.PositionOn(new LocalDate(2026, 12, 31), 7).ShouldBe(6);
        rotation.PositionOn(new LocalDate(2026, 12, 11), 0).ShouldBe(0, "a whole cycle before the anchor");
        rotation.PositionOn(new LocalDate(2026, 12, 10), 0).ShouldBe(20);
        rotation.PositionOn(new LocalDate(2026, 12, 25), 0).ShouldBe(14);
        rotation.On(new LocalDate(2026, 12, 25), 0).IsRest.ShouldBeFalse("7 days before the anchor is position 14, the first shift after the rest");
        rotation.On(new LocalDate(2026, 12, 24), 0).IsRest.ShouldBeTrue("position 13, the last day of the rest");
    }

    [Fact]
    public void RN_042_the_position_of_any_date_is_the_one_reached_by_walking_the_cycle_day_by_day()
    {
        // Property with a fixed seed (SUPUESTO of BLK-F1-004 4a: no new package for properties). The oracle walks from the anchor one day at a time.
        var random = new Random(20_270_101);
        for (var test = 0; test < 1_000; test++)
        {
            var length = random.Next(ShiftRotationCycle.MinLength, ShiftRotationCycle.MaxLength + 1);
            var anchor = new LocalDate(2020, 1, 1).PlusDays(random.Next(0, 5_844));
            var rotation = new ShiftRotationCycle(anchor, Enumerable.Range(0, length).Select(index => RotationPosition.Of(Morning, IsoDayOfWeek.Monday)).ToArray());
            var offset = random.Next(0, length);
            var days = random.Next(-1_500, 1_501);

            var expected = offset;
            for (var step = 0; step != days; step += Math.Sign(days))
            {
                expected = days > 0 ? (expected + 1) % length : (expected + length - 1) % length;
            }

            rotation.PositionOn(anchor.PlusDays(days), offset).ShouldBe(expected, $"N = {length}, anchor {anchor}, offset {offset}, {days} days");
        }
    }

    [Fact]
    public void A_cycle_of_the_wrong_length_or_without_shifts_and_an_offset_outside_the_cycle_are_refused()
    {
        var anchor = new LocalDate(2027, 1, 1);
        Should.Throw<ArgumentOutOfRangeException>(() => new ShiftRotationCycle(anchor, Cycle("W")));
        Should.Throw<ArgumentOutOfRangeException>(() => new ShiftRotationCycle(anchor, Cycle(new string('W', ShiftRotationCycle.MaxLength + 1))));
        Should.Throw<ArgumentException>(() => new ShiftRotationCycle(anchor, Cycle("RRRRRRR")));
        new ShiftRotationCycle(anchor, Cycle(new string('W', ShiftRotationCycle.MaxLength))).Length.ShouldBe(366);

        var rotation = new ShiftRotationCycle(anchor, Cycle("WWRR"));
        Should.Throw<ArgumentOutOfRangeException>(() => rotation.PositionOn(anchor, -1));
        Should.Throw<ArgumentOutOfRangeException>(() => rotation.PositionOn(anchor, 4));
        Should.Throw<ArgumentOutOfRangeException>(() => rotation.KindOf(anchor, 0, IsoDayOfWeek.None, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => rotation.KindOf(anchor, 0, IsoDayOfWeek.Monday, 0));
        rotation.PositionOn(anchor, 3).ShouldBe(3);
    }

    [Fact]
    public void The_weekly_windows_of_a_cycle_add_the_scheduled_time_of_seven_positions_in_a_row_across_its_end()
    {
        // 8 h, 8 h and rest: the seven days from positions 1, 2 and 3 hold 40, 40 and 32 h; over 39 h, one run, named by its first longest window.
        var rotation = new ShiftRotationCycle(Monday, Cycle("WWR"));
        Duration[] scheduled = [Duration.FromHours(8), Duration.FromHours(8), Duration.Zero];

        rotation.WindowsOverWeeklyMax(scheduled, Duration.FromHours(39)).ShouldBe([(0, Duration.FromHours(40))]);
        rotation.WindowsOverWeeklyMax(scheduled, Duration.FromHours(40)).ShouldBeEmpty("40 h are the maximum, not over it");
        rotation.WindowsOverWeeklyMax(scheduled, Duration.FromHours(31)).ShouldBe([(0, Duration.FromHours(40))], "every window over it: one run from position 1");
        Should.Throw<ArgumentException>(() => rotation.WindowsOverWeeklyMax([Duration.FromHours(8)], Duration.FromHours(46)));
    }

    [Fact]
    [Trait("TST", "TST-019")]
    public void RN_041_a_sunday_worked_in_a_rotation_is_a_workday_and_the_rest_of_its_week_is_its_first_free_day()
    {
        // CP-19 (b), the part of the schedule: a Sunday programmed by a rotation is a Workday, not the weekly rest, so its work is SundayWork without
        // RestDayWorkMinutes (RN-049, part 3j). Four days on and two off from Monday 6 September 2027.
        var rotation = new ShiftRotationCycle(Monday, Cycle("WWWWRR"));

        Week(rotation, Monday, IsoDayOfWeek.Monday, 1).ShouldBe(
        [
            DayKind.Workday, DayKind.Workday, DayKind.Workday, DayKind.Workday, DayKind.RestDay, DayKind.NonWorkingDay, DayKind.Workday,
        ]);
        rotation.RestDays(Monday.PlusDays(6), 0, IsoDayOfWeek.Monday, 1).ShouldBe([new LocalDate(2027, 9, 10)]);
    }

    [Fact]
    [Trait("TST", "TST-019")]
    public void RN_041_a_free_sunday_of_a_rotation_is_its_weekly_rest_and_its_other_free_days_are_not()
    {
        // The same rotation four weeks later: Monday 4 and Tuesday 5 October are free, and so is Sunday 10 (art. 71).
        var rotation = new ShiftRotationCycle(Monday, Cycle("WWWWRR"));
        var fourth = new LocalDate(2027, 10, 4);

        Week(rotation, fourth, IsoDayOfWeek.Monday, 1).ShouldBe(
        [
            DayKind.NonWorkingDay, DayKind.NonWorkingDay, DayKind.Workday, DayKind.Workday, DayKind.Workday, DayKind.Workday, DayKind.RestDay,
        ]);
        rotation.RestDays(fourth, 0, IsoDayOfWeek.Monday, 2).ShouldBe([new LocalDate(2027, 10, 10), fourth], "two rest days: Sunday, then the first free day");
        rotation.KindOf(fourth, 0, IsoDayOfWeek.Monday, 2).ShouldBe(DayKind.RestDay);

        rotation.RestDays(fourth, 2, IsoDayOfWeek.Monday, 1).ShouldBe([new LocalDate(2027, 10, 8)], "another crew rests on Friday 8 and Saturday 9");
    }

    [Fact]
    public void A_week_of_a_rotation_without_free_days_has_no_rest_day()
    {
        // Seven days on and one off: the week of Monday 6 September has no free day (RN-047 warns of the cycle, RotationWarningsTests).
        var rotation = new ShiftRotationCycle(Monday, Cycle("WWWWWWWR"));

        rotation.RestDays(Monday, 0, IsoDayOfWeek.Monday, 1).ShouldBeEmpty();
        Week(rotation, Monday, IsoDayOfWeek.Monday, 1).ShouldAllBe(static kind => kind == DayKind.Workday);
        rotation.KindOf(Monday.PlusDays(7), 0, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.RestDay, "the next week has its free day");
    }

    [Fact]
    public void RN_041_a_rotation_of_seven_days_anchored_on_a_monday_has_the_kinds_of_the_weekly_template_with_the_same_days()
    {
        // Every pattern of seven days (127, at least one worked), every first day of the week and one to three rest days: a rotation and a weekly template
        // with the same days designate the same weekly rest.
        string[] names = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        var anchor = new LocalDate(2027, 1, 4);
        for (var mask = 1; mask < 128; mask++)
        {
            var worked = Enumerable.Range(0, 7).Where(day => (mask & (1 << day)) != 0).ToArray();
            var definition = Fixtures.Definition(
                "{\"days\":{" + string.Join(',', worked.Select(day => $"\"{names[day]}\":{{\"segments\":[{{\"start\":\"09:00\",\"end\":\"17:00\"}}]}}")) + "}}");
            var rotation = new ShiftRotationCycle(
                anchor,
                [.. Enumerable.Range(0, 7).Select(day => worked.Contains(day) ? RotationPosition.Of(Morning, (IsoDayOfWeek)(day + 1)) : RotationPosition.Rest)]);
            foreach (var weekStart in Enum.GetValues<IsoDayOfWeek>().Where(static day => day != IsoDayOfWeek.None))
            {
                for (var restDays = 1; restDays <= 3; restDays++)
                {
                    for (var day = 0; day < 14; day++)
                    {
                        var date = anchor.PlusDays(day);
                        rotation.KindOf(date, 0, weekStart, restDays).ShouldBe(
                            definition.KindOf(date.DayOfWeek, weekStart, restDays), $"days {mask}, week from {weekStart}, {restDays} rest days, {date}");
                    }
                }
            }
        }
    }

    /// <summary>A cycle written as letters: <c>W</c> works the morning shift of Monday, <c>R</c> rests.</summary>
    internal static RotationPosition[] Cycle(string pattern) =>
        [.. pattern.Select(static letter => letter == 'W' ? RotationPosition.Of(Morning, IsoDayOfWeek.Monday) : RotationPosition.Rest)];

    private static DayKind[] Week(ShiftRotationCycle rotation, LocalDate first, IsoDayOfWeek weekStart, int restDays) =>
        [.. Enumerable.Range(0, 7).Select(day => rotation.KindOf(first.PlusDays(day), 0, weekStart, restDays))];
}
