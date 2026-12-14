using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The flags of Sunday, rest day and holiday of a workday (RN-049; BLK-F2-003 part 3j): <c>SundayWork</c> by the date of the workday
/// (<c>premium_day_attribution = workday_date</c>), and <c>RestDayWorkMinutes</c> or <c>HolidayWorkMinutes</c> <c>= min(W_d, L_d)</c> by the kind of its
/// date (RN-041), each only with <c>W_d &gt; 0</c>. September 2027 in Mexico City (UTC−6 all year): Saturday 11, Sunday 12, and Thursday 16, a holiday.
/// </summary>
public sealed class PremiumFlagsTests
{
    private const string Wednesday = "2027-09-08";
    private const string Saturday = "2027-09-11";
    private const string Sunday = "2027-09-12";
    private const string Monday = "2027-09-13";
    private const string Holiday = "2027-09-16";

    private static readonly Instant Later = Punches.At("2027-10-01T00:00");

    [Theory]
    [InlineData(DayKind.Workday)]
    [InlineData(DayKind.NonWorkingDay)]
    [InlineData(DayKind.RestDay)]
    [InlineData(DayKind.Holiday)]
    public void RN_049_a_workday_dated_on_a_Sunday_is_SundayWork_whatever_the_kind_of_its_day(DayKind kind)
    {
        var days = Shape(Week(Sunday, Sunday), Sunday, day => day with { Kind = kind, IsHoliday = kind == DayKind.Holiday });

        var workday = Calculate(days, Later, In($"{Sunday}T09:00"), Out($"{Sunday}T15:00")).ShouldHaveSingleItem();

        workday.IsSundayWork.ShouldBeTrue();
        (workday.RestDayWorkMinutes, workday.HolidayWorkMinutes)
            .ShouldBe((kind == DayKind.RestDay ? 360 : 0, kind == DayKind.Holiday ? 360 : 0), "6 h, below the 8 h of a day workday");
    }

    [Fact]
    public void RN_049_a_workday_dated_on_another_day_is_not_SundayWork()
    {
        var days = Shape(Week(Saturday, Saturday), Saturday, static day => day with { Kind = DayKind.RestDay });

        var workday = Calculate(days, Later, In($"{Saturday}T09:00"), Out($"{Saturday}T15:00")).ShouldHaveSingleItem();

        (workday.IsSundayWork, workday.RestDayWorkMinutes).ShouldBe((false, 360), "a Saturday that is the weekly rest of a rotation");
    }

    [Fact]
    public void RN_049_a_night_workday_from_Saturday_into_Sunday_is_not_SundayWork_and_one_from_Sunday_into_Monday_is()
    {
        // Without a schedule the workday has the date of its entry (RN-004). Its minutes by calendar date stay in the split, for payroll to decide.
        var days = Week(Saturday, Monday);

        var saturday = Calculate(days, Later, In($"{Saturday}T22:00"), Out($"{Sunday}T06:00")).ShouldHaveSingleItem();
        var sunday = Calculate(days, Later, In($"{Sunday}T22:00"), Out($"{Monday}T06:00")).ShouldHaveSingleItem();

        (saturday.WorkdayDate, saturday.IsSundayWork).ShouldBe((Day(Saturday), false));
        Split(saturday).ShouldBe([(Day(Saturday), 120), (Day(Sunday), 360)], "6 of its 8 hours fall on Sunday");
        (sunday.WorkdayDate, sunday.IsSundayWork).ShouldBe((Day(Sunday), true));
        Split(sunday).ShouldBe([(Day(Sunday), 120), (Day(Monday), 360)], "only 2 of its 8 hours fall on Sunday");
    }

    [Fact]
    public void RN_049_a_late_entry_on_Sunday_to_the_night_shift_of_Saturday_is_a_workday_of_Saturday_and_not_SundayWork()
    {
        // The shift of Saturday from 22:00 to 06:00: an entry at 00:30 of Sunday is within the window of association of its start (RN-004), so every
        // minute worked falls on Sunday and the workday is still of Saturday.
        var days = Week(Saturday, Sunday, (Saturday, Shift(($"{Saturday}T22:00", $"{Sunday}T06:00"))));

        var workday = Calculate(days, Later, In($"{Sunday}T00:30"), Out($"{Sunday}T06:00")).ShouldHaveSingleItem();

        (workday.WorkdayDate, workday.IsSundayWork).ShouldBe((Day(Saturday), false));
        Split(workday).ShouldBe([(Day(Sunday), 330)]);
    }

    [Theory]
    [InlineData("08:00", "18:00", 480)]
    [InlineData("08:00", "16:00", 480)]
    [InlineData("09:00", "14:00", 300)]
    public void RN_049_on_a_rest_day_RestDayWorkMinutes_is_W_d_up_to_L_d(string entry, string exit, int expected)
    {
        // Wednesday 8 September, the weekly rest of a rotation, without a schedule: a day workday, L_d = 8 h. What exceeds it is overtime (RN-080).
        var days = Shape(Week(Wednesday, Wednesday), Wednesday, static day => day with { Kind = DayKind.RestDay });

        var workday = Calculate(days, Later, In($"{Wednesday}T{entry}"), Out($"{Wednesday}T{exit}")).ShouldHaveSingleItem();

        workday.DailyLimitMinutes.ShouldBe(480);
        (workday.RestDayWorkMinutes, workday.HolidayWorkMinutes, workday.IsSundayWork).ShouldBe((expected, 0, false));
    }

    [Fact]
    public void RN_049_the_L_d_of_a_night_on_a_rest_day_is_that_of_a_night_workday()
    {
        // 22:00 to 07:00: 9 h, a night workday (RN-045), L_d = 7 h.
        var days = Shape(Week(Wednesday, Wednesday), Wednesday, static day => day with { Kind = DayKind.RestDay });

        var workday = Calculate(days, Later, In($"{Wednesday}T22:00"), Out("2027-09-09T07:00")).ShouldHaveSingleItem();

        (workday.WorkdayType, workday.Time.EffectiveMinutes, workday.RestDayWorkMinutes).ShouldBe((WorkdayType.Night, 540, 420));
    }

    [Theory]
    [InlineData(false, "08:00", "19:00", 480)]
    [InlineData(true, "08:00", "19:00", 480)]
    [InlineData(false, "09:00", "14:00", 300)]
    [InlineData(true, "09:00", "14:00", 300)]
    public void RN_049_on_a_holiday_HolidayWorkMinutes_is_W_d_up_to_L_d_designated_to_work_or_not(bool designated, string entry, string exit, int expected)
    {
        // Designated to work (art. 75; the change of shift of part 3f), the day keeps its kind and has the shift of 09:00 to 17:00.
        var shift = Shift(($"{Holiday}T09:00", $"{Holiday}T17:00"));
        var days = Shape(
            Week(Holiday, Holiday, (Holiday, shift)),
            Holiday,
            day => day with { Kind = DayKind.Holiday, IsHoliday = true, DesignatedToWork = designated, Scheduled = designated ? shift : null });

        var workday = Calculate(days, Later, In($"{Holiday}T{entry}"), Out($"{Holiday}T{exit}")).ShouldHaveSingleItem();

        (workday.DayKind, workday.IsDesignatedToWork).ShouldBe((DayKind.Holiday, designated));
        (workday.HolidayWorkMinutes, workday.RestDayWorkMinutes, workday.IsSundayWork).ShouldBe((expected, 0, false));
    }

    [Fact]
    [Trait("TST", "TST-019")]
    public void RN_049_eight_hours_on_the_holiday_of_16_September_are_480_HolidayWorkMinutes_with_or_without_designation()
    {
        // CP-19 (a), the part of the workday: Thursday 16 September 2027, 8 h, with and without designation. The alert of the one without designation
        // (HolidayWorkWithoutDesignation) and that it has no overtime are BLK-F2-011's.
        var shift = Shift(($"{Holiday}T09:00", $"{Holiday}T17:00"));
        foreach (var designated in new[] { true, false })
        {
            var days = Shape(
                Week(Holiday, Holiday),
                Holiday,
                day => day with { Kind = DayKind.Holiday, IsHoliday = true, DesignatedToWork = designated, Scheduled = designated ? shift : null });

            var workday = Calculate(days, Later, In($"{Holiday}T09:00"), Out($"{Holiday}T17:00")).ShouldHaveSingleItem();

            (workday.Time.EffectiveMinutes, workday.HolidayWorkMinutes, workday.RestDayWorkMinutes).ShouldBe((480, 480, 0), $"designated: {designated}");
        }
    }

    [Fact]
    [Trait("TST", "TST-019")]
    public void RN_049_a_Sunday_programmed_by_a_rotation_is_SundayWork_without_RestDayWorkMinutes()
    {
        // CP-19 (b), the part of the workday: the Sunday of a rotation that works it is a Workday (part 3a), not the weekly rest; 8 h.
        var days = Week(Sunday, Sunday, (Sunday, Shift(($"{Sunday}T09:00", $"{Sunday}T17:00"))));

        var workday = Calculate(days, Later, In($"{Sunday}T09:00"), Out($"{Sunday}T17:00")).ShouldHaveSingleItem();

        (workday.DayKind, workday.ScheduleVersionId).ShouldBe((DayKind.Workday, (Guid?)VersionId));
        (workday.IsSundayWork, workday.RestDayWorkMinutes, workday.HolidayWorkMinutes).ShouldBe((true, 0, 0));
    }

    [Fact]
    public void RN_041_a_holiday_on_the_weekly_rest_stays_a_rest_day_and_its_work_is_RestDayWorkMinutes()
    {
        // SUPUESTO 100 of the note: RN-049 reads the kind of the day, and RN-041 keeps a holiday that falls on the weekly rest a RestDay with IsHoliday.
        var days = Shape(Week(Sunday, Sunday), Sunday, static day => day with { Kind = DayKind.RestDay, IsHoliday = true });

        var workday = Calculate(days, Later, In($"{Sunday}T08:00"), Out($"{Sunday}T18:00")).ShouldHaveSingleItem();

        (workday.DayKind, workday.IsHoliday).ShouldBe((DayKind.RestDay, true));
        (workday.IsSundayWork, workday.RestDayWorkMinutes, workday.HolidayWorkMinutes).ShouldBe((true, 480, 0));
    }

    [Theory]
    [InlineData(DayKind.Workday)]
    [InlineData(DayKind.NonWorkingDay)]
    public void RN_049_work_on_a_working_day_or_on_a_free_day_of_the_distribution_has_no_rest_day_or_holiday_minutes(DayKind kind)
    {
        // S-03 of 03: the free Saturday of a 5×2 is not the weekly rest; working on it is overtime (RN-041), not rest day work.
        var days = Shape(Week(Saturday, Saturday), Saturday, day => day with { Kind = kind });

        var workday = Calculate(days, Later, In($"{Saturday}T08:00"), Out($"{Saturday}T18:00")).ShouldHaveSingleItem();

        (workday.IsSundayWork, workday.RestDayWorkMinutes, workday.HolidayWorkMinutes).ShouldBe((false, 0, 0));
    }

    [Fact]
    public void RN_049_example_a_workday_of_31_December_that_ends_on_the_holiday_of_1_January_has_no_HolidayWorkMinutes()
    {
        // The example of RN-049: without a schedule, 31 Dec 23:30 to 1 Jan 07:30 is a workday of 31 Dec (not a holiday), with 450 of its 480 minutes on
        // the holiday, identified apart in the split.
        var days = Shape(Week("2026-12-31", "2026-12-31"), "2027-01-01", static day => day with { Kind = DayKind.Holiday, IsHoliday = true });

        var workday = Calculate(days, Later, In("2026-12-31T23:30"), Out("2027-01-01T07:30")).ShouldHaveSingleItem();

        (workday.WorkdayDate, workday.DayKind, workday.HolidayWorkMinutes).ShouldBe((Day("2026-12-31"), DayKind.Workday, 0));
        Split(workday).ShouldBe([(Day("2026-12-31"), 30), (Day("2027-01-01"), 450)]);
    }

    [Fact]
    public void RN_049_a_flexible_day_on_Sunday_is_SundayWork_and_counts_its_hours_against_its_L_d()
    {
        // A band from 07:00 to 10:00 with 8 h on Sunday (a Workday of the flexible template, part 3g), entered at 09:45 and left at 17:50; and the same
        // hours on the weekly rest of the template, which has no shift.
        var band = Band(Sunday, "07:00", "10:00", $"{Sunday}T18:00", 480);
        var scheduled = Week(Sunday, Sunday, (Sunday, band));
        var rest = Shape(Week(Sunday, Sunday), Sunday, static day => day with { Kind = DayKind.RestDay });

        var workday = Calculate(scheduled, Later, In($"{Sunday}T09:45"), Out($"{Sunday}T17:50")).ShouldHaveSingleItem();
        var restDay = Calculate(rest, Later, In($"{Sunday}T09:45"), Out($"{Sunday}T17:50")).ShouldHaveSingleItem();

        (workday.Scheduled, workday.Time.EffectiveMinutes).ShouldBe((band, 485));
        (workday.IsSundayWork, workday.RestDayWorkMinutes, workday.HolidayWorkMinutes).ShouldBe((true, 0, 0));
        (restDay.IsSundayWork, restDay.RestDayWorkMinutes).ShouldBe((true, 480), "485 minutes, up to the 8 h of a day workday");
    }

    [Fact]
    public void RN_049_a_workday_without_an_effective_minute_carries_no_flag()
    {
        // SUPUESTO 99 of the note: W_d > 0 in whole minutes. Sunday 12 is the weekly rest and a holiday, so a workday on it would carry the three flags.
        var days = Shape(Week(Sunday, Sunday), Sunday, static day => day with { Kind = DayKind.RestDay, IsHoliday = true });

        // Open: only the entry, before its deadline. Incomplete: the same entry after it. And a workday of 59 seconds, also on Sunday: min(W_d, L_d) is 0
        // whatever W_d > 0 is measured in, but SundayWork is not (MINOR 4914101359 of #421; on Thursday 16 the test held with seconds too).
        var open = Calculate(days, Punches.At($"{Sunday}T12:00"), In($"{Sunday}T09:00")).ShouldHaveSingleItem();
        var incomplete = Calculate(days, Later, In($"{Sunday}T09:00")).ShouldHaveSingleItem();
        var instant = Calculate(days, Later, In($"{Sunday}T09:00:00"), Out($"{Sunday}T09:00:59")).ShouldHaveSingleItem();

        open.Flags.ShouldBe(WorkdayFlags.Open);
        incomplete.Flags.ShouldBe(WorkdayFlags.Incomplete);
        (instant.WorkdayDate, instant.DayKind, instant.Time.Effective).ShouldBe((Day(Sunday), DayKind.RestDay, Duration.FromSeconds(59)));
        instant.IsSundayWork.ShouldBeFalse("59 seconds are 0 whole minutes, so W_d = 0 (03 §0.1)");
        foreach (var workday in new[] { open, incomplete, instant })
        {
            workday.Time.EffectiveMinutes.ShouldBe(0);
            (workday.IsSundayWork, workday.RestDayWorkMinutes, workday.HolidayWorkMinutes).ShouldBe((false, 0, 0));
        }
    }

    [Fact]
    public void RN_049_each_workday_of_a_double_shift_carries_its_own_minutes()
    {
        // SUPUESTO 101 of the note: RN-049 is "por jornada". On the weekly rest of Sunday, 07:00 to 12:00 and 18:30 to 23:30: 6.5 h apart, more than
        // segment_merge_gap_hours (RN-005), so two workdays of the date, 5 h each.
        var days = Shape(Week(Sunday, Sunday), Sunday, static day => day with { Kind = DayKind.RestDay });

        var workdays = Calculate(
            days, Later, In($"{Sunday}T07:00"), Out($"{Sunday}T12:00"), In($"{Sunday}T18:30"), Out($"{Sunday}T23:30"));

        workdays.Select(static workday => (workday.Ordinal, workday.IsSundayWork, workday.RestDayWorkMinutes)).ShouldBe([(1, true, 300), (2, true, 300)]);
    }

    [Theory]
    [InlineData(true, true, 360)]
    [InlineData(false, true, 480)]
    [InlineData(false, false, 480)]
    public void RN_046_a_worker_under_18_has_the_same_flags_with_the_L_d_of_their_age(bool underSixteen, bool underEighteen, int expected)
    {
        // RN-049 has no rule of its own for a minor: under 16, L_d is at most minors_u16_daily_max_hours (6 h, RN-046), so are the premium minutes; under
        // 18 and over 16, nothing changes. The high alert of a minor (RN-051) is BLK-F2-011's.
        var days = Shape(
            Shape(
                Week(Sunday, Holiday).Select(day => day with { UnderSixteen = underSixteen, UnderEighteen = underEighteen }).ToList(),
                Sunday,
                static day => day with { Kind = DayKind.RestDay }),
            Holiday,
            static day => day with { Kind = DayKind.Holiday, IsHoliday = true });

        var workdays = Calculate(
            days, Later, In($"{Sunday}T09:00"), Out($"{Sunday}T17:00"), In($"{Holiday}T09:00"), Out($"{Holiday}T17:00"));

        var (sunday, holiday) = (workdays[0], workdays[1]);
        (sunday.IsSundayWork, sunday.RestDayWorkMinutes, sunday.DailyLimitMinutes).ShouldBe((true, expected, expected));
        (holiday.IsSundayWork, holiday.HolidayWorkMinutes).ShouldBe((false, expected));
    }

    /// <summary>The days given with the one of <paramref name="date"/> shaped.</summary>
    private static List<WorkdayDay> Shape(List<WorkdayDay> days, string date, Func<WorkdayDay, WorkdayDay> shape) =>
        [.. days.Select(day => day.Date == Day(date) ? shape(day) : day)];

    /// <summary>The minutes of the workday by local date (RN-049), as <c>CalendarSplitJson</c> keeps them.</summary>
    private static IEnumerable<(LocalDate Date, int Minutes)> Split(WorkdayResult workday) =>
        WorkdayRecords.CalendarSplit(workday.Time.EffectiveIntervals, workday.ReferenceZone)
            .Select(static part => (part.Date, WorkdayMinutes.Of(part.Time)));

    /// <summary>
    /// The scheduled hours of a flexible day of Mexico City as the effective day passes them (part 3g): one span from the start of the band to
    /// <paramref name="latestEnd"/>, <c>LateRef = BandEnd</c>.
    /// </summary>
    private static ScheduledHours Band(string date, string bandStart, string bandEnd, string latestEnd, int targetMinutes)
    {
        var start = Punches.At($"{date}T{bandStart}");
        var end = Punches.At($"{date}T{bandEnd}");
        var target = Duration.FromMinutes(targetMinutes);
        return new ScheduledHours([new Interval(start, Punches.At(latestEnd))], [], [new Interval(start, start + target)], target, Continuous: false)
        {
            Flexible = new FlexibleHours(new Interval(start, end), end),
        };
    }
}
