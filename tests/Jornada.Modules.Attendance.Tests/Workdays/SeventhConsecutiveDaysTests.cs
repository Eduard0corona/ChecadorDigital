using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The seventh consecutive day of RN-050 (BLK-F2-003 part 3j; NRM-033), the parts that are not alerts: which date is the 7th of a run of dates with
/// <c>W_d &gt; 0</c> (any <c>DayKind</c>) and whether it carries <c>WorkedWithoutWeeklyRest</c>, which it does not when it already has
/// <c>RestDayWorkMinutes</c>. Neither is stored yet (<c>SUPUESTO</c> 103 of the note). <c>weekly_rest_days_per_6_worked</c> = 1, as in the catalogue.
/// </summary>
public sealed class SeventhConsecutiveDaysTests
{
    private const int RestDaysPerWeek = 1;

    private static readonly LocalDate Monday = new(2027, 9, 6);

    [Fact]
    [Trait("TST", "TST-019")]
    public void RN_050_working_from_Monday_6_to_Sunday_12_September_makes_Sunday_the_seventh_day_paid_as_rest_day_work()
    {
        // CP-19 (c): 8 h each day from Monday 6 to Sunday 12 September 2027; Sunday is the weekly rest (RestDay). The alert SeventhConsecutiveDay on Sunday
        // (BLK-F2-011 keeps it) and 480 RestDayWorkMinutes (MET-026 and MET-027), so no WorkedWithoutWeeklyRest.
        var days = Week("2027-09-06", "2027-09-12").Select(static day => day.Date == new LocalDate(2027, 9, 12) ? day with { Kind = DayKind.RestDay } : day).ToList();
        var punches = Enumerable.Range(0, 7)
            .SelectMany(static offset => new[] { In($"{Text(Monday.PlusDays(offset))}T09:00"), Out($"{Text(Monday.PlusDays(offset))}T17:00") })
            .ToArray();

        var workdays = Calculate(days, Instant.FromUtc(2027, 10, 1, 0, 0), punches);

        workdays.Count.ShouldBe(7);
        workdays[^1].RestDayWorkMinutes.ShouldBe(480);
        SeventhConsecutiveDays.Of(workdays.Select(WorkedDay.Of), RestDaysPerWeek)
            .ShouldBe([new SeventhConsecutiveDay(new LocalDate(2027, 9, 12), WorkedWithoutWeeklyRest: false)]);
        SeventhConsecutiveDays.Of(workdays.Take(6).Select(WorkedDay.Of), RestDaysPerWeek).ShouldBeEmpty("six days are not a seventh");
    }

    [Fact]
    public void RN_050_a_seventh_day_without_rest_day_work_carries_WorkedWithoutWeeklyRest()
    {
        // A rotation that rests on a weekday and works Sunday as a Workday: the 7th date has no RestDayWorkMinutes, so the flag is there (art. 73).
        var worked = Run(Monday, 7);

        SeventhConsecutiveDays.Of(worked, RestDaysPerWeek).ShouldBe([new SeventhConsecutiveDay(Monday.PlusDays(6), WorkedWithoutWeeklyRest: true)]);
    }

    [Fact]
    public void RN_050_any_kind_of_day_counts_and_a_date_without_work_breaks_the_run()
    {
        // Six dates, one without work (no workday, one open or one of less than a minute, W_d = 0), and seven more: only the last seven make a 7th.
        List<WorkedDay> worked = [.. Run(Monday, 6), new WorkedDay(Monday.PlusDays(6), 0, 0), .. Run(Monday.PlusDays(7), 7)];

        SeventhConsecutiveDays.Of(worked, RestDaysPerWeek).ShouldBe([new SeventhConsecutiveDay(Monday.PlusDays(13), true)]);
        SeventhConsecutiveDays.Of([.. Run(Monday, 6), .. Run(Monday.PlusDays(7), 6)], RestDaysPerWeek).ShouldBeEmpty("a date not given has no work");
    }

    [Theory]
    [InlineData(6, new int[0])]
    [InlineData(7, new[] { 6 })]
    [InlineData(13, new[] { 6 })]
    [InlineData(14, new[] { 6, 13 })]
    [InlineData(21, new[] { 6, 13, 20 })]
    public void RN_050_a_long_run_has_a_seventh_day_every_seven_dates(int length, int[] sevenths)
    {
        // SUPUESTO 102 of the note (PA-F2-003-28): after a 7th the count starts again, so the 8th to the 13th are not 7ths.
        SeventhConsecutiveDays.Of(Run(Monday, length), RestDaysPerWeek).Select(static day => day.Date).ShouldBe(sevenths.Select(Monday.PlusDays));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RN_050_a_date_with_two_workdays_counts_once_and_has_rest_day_work_if_either_has_it(bool restDayWorkFirst)
    {
        // The 7th date has a DoubleShift: one workday without minutes yet (open), and two worked ones, one with RestDayWorkMinutes and one without, in
        // both orders (MINOR 4914102407 of #421: the open one is dropped before the "or", so only two worked ones reach it). Input in any order.
        WorkedDay withRestDayWork = new(Monday.PlusDays(6), 300, 300);
        WorkedDay withoutRestDayWork = new(Monday.PlusDays(6), 200, 0);
        List<WorkedDay> worked =
        [
            new(Monday.PlusDays(6), 0, 0),
            .. restDayWorkFirst ? new[] { withRestDayWork, withoutRestDayWork } : [withoutRestDayWork, withRestDayWork],
            .. Enumerable.Reverse(Run(Monday, 6)),
            new(Monday.PlusDays(5), 200, 0),
        ];

        SeventhConsecutiveDays.Of(worked, RestDaysPerWeek).ShouldBe([new SeventhConsecutiveDay(Monday.PlusDays(6), WorkedWithoutWeeklyRest: false)]);
    }

    [Fact]
    public void RN_050_the_run_follows_weekly_rest_days_per_6_worked_as_RN_047_counts_it()
    {
        // SUPUESTO 102: a run may last 7 − weekly_rest_days_per_6_worked dates, as RN-047 warns when a schedule is changed (part 3f). With 2, the 6th date.
        SeventhConsecutiveDays.Of(Run(Monday, 6), 2).Select(static day => day.Date).ShouldBe([Monday.PlusDays(5)]);
        Should.Throw<ArgumentOutOfRangeException>(() => SeventhConsecutiveDays.Of(Run(Monday, 7), 0));
        Should.Throw<ArgumentOutOfRangeException>(() => SeventhConsecutiveDays.Of(Run(Monday, 7), 7));
        Should.Throw<ArgumentOutOfRangeException>(() => SeventhConsecutiveDays.Of([new WorkedDay(Monday, -1, 0)], RestDaysPerWeek));
        SeventhConsecutiveDays.Of([], RestDaysPerWeek).ShouldBeEmpty();
    }

    /// <summary><paramref name="length"/> consecutive dates from <paramref name="first"/> with 8 h each and no rest day work.</summary>
    private static List<WorkedDay> Run(LocalDate first, int length) =>
        [.. Enumerable.Range(0, length).Select(offset => new WorkedDay(first.PlusDays(offset), 480, 0))];

    private static string Text(LocalDate date) => NodaTime.Text.LocalDatePattern.Iso.Format(date);
}
