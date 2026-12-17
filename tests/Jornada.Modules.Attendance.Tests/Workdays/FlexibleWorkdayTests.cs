using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The calculation of a workday of a flexible schedule (RN-043; BLK-F2-003 part 3g) with the scheduled hours the effective day passes (<c>SUPUESTO</c> 43
/// to 45 of the note): one span from the start of the band to its latest end, <c>ExpectedStart = LateRef</c> and no <c>ExpectedEndOrdinary</c> (RN-060).
/// Lateness is BLK-F2-005 (RN-061).
/// </summary>
public sealed class FlexibleWorkdayTests
{
    private const string Monday = "2027-01-18";
    private const string Tuesday = "2027-01-19";

    private static readonly Instant Later = Punches.At("2027-02-01T00:00");

    [Fact]
    public void RN_043_example_a_band_from_7_to_10_with_a_target_of_8_hours_entering_at_0945_and_leaving_at_1750_works_8_hours_and_5_minutes()
    {
        var shift = Band(Monday, "07:00", "10:00", $"{Monday}T18:00", 480);

        foreach (var earlyArrivalCounts in new[] { true, false })
        {
            var ruleSet = RuleSet with { WorkedTime = new WorkedTimeRules(Duration.Zero, earlyArrivalCounts) };

            var result = Calculate(Week(Monday, Monday, (Monday, shift)), Later, ruleSet, In($"{Monday}T09:45"), Out($"{Monday}T17:50")).ShouldHaveSingleItem();

            result.Scheduled.ShouldBe(shift);
            result.Time.EffectiveMinutes.ShouldBe(485, "09:45 is inside the band, so nothing is excluded as early arrival (SUPUESTO 45)");
            result.Time.EarlyArrivalExcludedMinutes.ShouldBe(0);
            result.ScheduledMinutes.ShouldBe(480);
            result.ExpectedStart.ShouldBe(Punches.At($"{Monday}T10:00"), "ExpectedStart = LateRef = BandEnd (RN-060)");
            result.FirstClockIn!.Value.ShouldBeLessThan(result.ExpectedStart!.Value, "the entry is before LateRef: no lateness (RN-043)");
            result.ExpectedEndOrdinary.ShouldBeNull("a flexible day has no early exit (RN-060)");
            result.WorkdayType.ShouldBe(WorkdayType.Day);
            result.Flags.ShouldBe(WorkdayFlags.None);
        }
    }

    [Fact]
    public void RN_071_without_early_arrival_only_the_time_before_the_band_is_excluded()
    {
        // SUPUESTO 45: the time before the start of the band, not before LateRef; from 06:30 to 15:00 with a band from 07:00 to 10:00, 30 minutes.
        var shift = Band(Monday, "07:00", "10:00", $"{Monday}T18:00", 480);
        var ruleSet = RuleSet with { WorkedTime = new WorkedTimeRules(Duration.Zero, EarlyArrivalCounts: false) };

        var result = Calculate(Week(Monday, Monday, (Monday, shift)), Later, ruleSet, In($"{Monday}T06:30"), Out($"{Monday}T15:00")).ShouldHaveSingleItem();

        result.Time.GrossMinutes.ShouldBe(510);
        result.Time.EarlyArrivalExcludedMinutes.ShouldBe(30);
        result.Time.EffectiveMinutes.ShouldBe(480);
    }

    [Theory]
    [InlineData("06:30")]
    [InlineData("07:30")]
    [InlineData("11:30")]
    [InlineData("13:00")]
    public void RN_004_an_entry_early_in_a_wide_band_or_late_after_it_takes_the_flexible_shift_of_its_day(string entry)
    {
        // SUPUESTO 44: the window of RN-004 is measured from the start of the band (06:00), not from LateRef (12:00): 06:30 and 07:30 are more than 4 h
        // before LateRef but within the band. 13:00 is 7 h after the start of the band, outside the window, but inside the span: a big lateness that still
        // takes the shift.
        var shift = Band(Monday, "06:00", "12:00", $"{Monday}T20:00", 480);

        var result = Calculate(Week(Monday, Monday, (Monday, shift)), Later, In($"{Monday}T{entry}"), Out($"{Monday}T19:00")).ShouldHaveSingleItem();

        result.Scheduled.ShouldBe(shift);
        result.WorkdayDate.ShouldBe(Calendars.Day(Monday));
        result.ScheduleVersionId.ShouldBe(VersionId);
    }

    [Fact]
    public void RN_004_an_entry_after_midnight_in_a_night_band_belongs_to_the_day_the_band_opens()
    {
        // A band from 22:00 to 02:00 with 7 h: entering at 01:30 of the Tuesday is 3.5 h after the start of the band of the Monday.
        var monday = Band(Monday, "22:00", $"{Tuesday}T02:00", $"{Tuesday}T09:00", 420);
        var tuesday = Band(Tuesday, "22:00", "2027-01-20T02:00", "2027-01-20T09:00", 420);

        var result = Calculate(Week(Monday, Tuesday, (Monday, monday), (Tuesday, tuesday)), Later, In($"{Tuesday}T01:30"), Out($"{Tuesday}T08:30"))
            .ShouldHaveSingleItem();

        result.WorkdayDate.ShouldBe(Calendars.Day(Monday));
        result.Scheduled.ShouldBe(monday);
        result.Time.EffectiveMinutes.ShouldBe(420);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    public void RN_005_a_flexible_workday_without_its_exit_stays_open_until_its_latest_end_plus_the_grace(int minutesFromDeadline, bool open)
    {
        // SUPUESTO 43: the "fin programado" of a flexible day is its latest end (10:00 + 8 h = 18:00), so the deadline is 22:00, before 09:45 + 16 h.
        var shift = Band(Monday, "07:00", "10:00", $"{Monday}T18:00", 480);
        var entry = In($"{Monday}T09:45");
        var deadline = Punches.At($"{Monday}T22:00");

        var result = Calculate(Week(Monday, Monday, (Monday, shift)), deadline + Duration.FromMinutes(minutesFromDeadline), entry).ShouldHaveSingleItem();

        result.Flags.ShouldBe(open ? WorkdayFlags.Open : WorkdayFlags.Incomplete);
        result.OpenUntil.ShouldBe(open ? deadline : null);
        PairingAnomaly[] expected = open ? [] : [new MissingPunch(PunchTypeCode.ClockOut, entry.PunchId)];
        result.Anomalies.ShouldBe(expected);
    }

    /// <summary>
    /// The scheduled hours of a flexible day of Mexico City as the effective day passes them: one span from the start of the band to
    /// <paramref name="latestEnd"/>, classified on the target from the start of the band, <c>LateRef = BandEnd</c>.
    /// </summary>
    private static ScheduledHours Band(string date, string bandStart, string bandEnd, string latestEnd, int targetMinutes)
    {
        var start = Punches.At($"{date}T{bandStart}");
        var end = Punches.At(bandEnd.Length > 5 ? bandEnd : $"{date}T{bandEnd}");
        var target = Duration.FromMinutes(targetMinutes);
        return new ScheduledHours([new Interval(start, Punches.At(latestEnd))], [], [new Interval(start, start + target)], target, Continuous: false)
        {
            Flexible = new FlexibleHours(new Interval(start, end), end),
        };
    }
}
