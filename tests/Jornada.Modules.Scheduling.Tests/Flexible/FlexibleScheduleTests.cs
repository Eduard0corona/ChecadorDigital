using System.Globalization;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests.Flexible;

/// <summary>
/// The pure core of a flexible schedule (RN-043; BLK-F2-003 part 3c): <c>LateRef = CoreStart ?? BandEnd</c> and <c>ExpectedStart</c> (RN-060), <c>S_d</c> with
/// a daily target (<c>T_d</c>) or a weekly one (<c>L_d</c>, RN-046), <c>HoursShortfall = max(0, T_d − W_d)</c>, the classification of art. 60 of a flexible
/// day (RN-045; <c>SUPUESTO</c> 10 and 24 of the note) and its kinds of day (RN-041). Lateness itself is measured by BLK-F2-005 (RN-061).
/// </summary>
public sealed class FlexibleScheduleTests
{
    private static readonly LocalDate Monday = new(2027, 1, 11);

    private static readonly DateTimeZone MexicoCity = Zone("America/Mexico_City");

    [Theory]
    [InlineData("07:00", "10:00", null, null, 10 * 60)]
    [InlineData("07:00", "10:00", "09:00", "15:00", 9 * 60)]
    [InlineData("07:00", "10:00", "07:00", "15:00", 7 * 60)]
    [InlineData("07:00", "10:00", "10:00", "15:00", 10 * 60)]
    [InlineData("22:00", "01:00", null, null, 25 * 60)]
    [InlineData("22:00", "01:00", "00:30", "06:00", (24 * 60) + 30)]
    public void RN_043_the_late_reference_is_the_start_of_the_core_hours_or_else_the_end_of_the_band(
        string bandStart, string bandEnd, string? coreStart, string? coreEnd, int lateRef)
    {
        var core = coreStart is null ? string.Empty : $$""","coreStart":"{{coreStart}}","coreEnd":"{{coreEnd}}" """;
        var schedule = Flex($$"""{"bandStart":"{{bandStart}}","bandEnd":"{{bandEnd}}"{{core}},"targetDailyMinutes":480,"days":["Mon"]}""");

        schedule.LateRef.ShouldBe(lateRef);
    }

    [Theory]
    [InlineData("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""", 11, 16)]
    [InlineData("""{"bandStart":"07:00","bandEnd":"10:00","coreStart":"09:00","coreEnd":"15:00","targetDailyMinutes":480,"days":["Mon"]}""", 11, 15)]
    [InlineData("""{"bandStart":"22:00","bandEnd":"01:00","targetWeeklyMinutes":2100,"days":["Mon"]}""", 12, 7)]
    public void RN_060_the_expected_start_of_a_flexible_day_is_its_late_reference_in_the_zone_of_the_day(string flex, int utcDate, int utcHour) =>
        Flex(flex).Resolve(Monday, MexicoCity, Limits()).ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, utcDate, utcHour, 0));

    [Fact]
    public void RF_TUR_004_a_band_of_07_to_10_with_a_target_of_8_hours_expects_the_entry_by_10_and_8_h_05_leave_no_shortfall()
    {
        // RN-043, its example: the lateness itself (none at 09:45; 20 minutes before tolerance at 10:20) is measured from ExpectedStart by BLK-F2-005.
        var day = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"]}""")
            .Resolve(Monday, MexicoCity, Limits());

        day.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 11, 16, 0));
        (Instant.FromUtc(2027, 1, 11, 15, 45) - day.ExpectedStart).ShouldBeLessThan(Duration.Zero);
        (Instant.FromUtc(2027, 1, 11, 16, 20) - day.ExpectedStart).ShouldBe(Duration.FromMinutes(20));
        day.HoursShortfall(Instant.FromUtc(2027, 1, 11, 23, 50) - Instant.FromUtc(2027, 1, 11, 15, 45)).ShouldBe(Duration.Zero);
        day.Scheduled.ShouldBe(Duration.FromHours(8));
        day.DailyTarget.ShouldBe(Duration.FromHours(8));
        day.Classification.Type.ShouldBe(WorkdayType.Day);
    }

    [Theory]
    [InlineData(450, 30)]
    [InlineData(479, 1)]
    [InlineData(480, 0)]
    [InlineData(485, 0)]
    [InlineData(0, 480)]
    public void RN_043_the_shortfall_of_a_day_is_what_the_time_worked_lacks_of_the_daily_target_and_never_negative(int worked, int shortfall)
    {
        var day = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""").Resolve(Monday, MexicoCity, Limits());

        day.HoursShortfall(Duration.FromMinutes(worked)).ShouldBe(Duration.FromMinutes(shortfall));
    }

    [Theory]
    [InlineData(2_280, 120)]
    [InlineData(2_400, 0)]
    [InlineData(2_500, 0)]
    public void RF_TUR_004_with_a_weekly_target_the_shortfall_is_of_the_week_and_not_of_a_day(int worked, int shortfall)
    {
        var weekly = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":2400,"days":["Mon","Tue","Wed","Thu","Fri"]}""");
        var daily = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""");

        weekly.WeeklyShortfall(Duration.FromMinutes(worked)).ShouldBe(Duration.FromMinutes(shortfall));
        weekly.Resolve(Monday, MexicoCity, Limits()).HoursShortfall(Duration.FromMinutes(worked)).ShouldBeNull();
        daily.WeeklyShortfall(Duration.FromMinutes(worked)).ShouldBeNull();
    }

    [Fact]
    public void A_negative_time_worked_is_a_mistake_of_the_caller()
    {
        var day = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""").Resolve(Monday, MexicoCity, Limits());
        var weekly = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":2400,"days":["Mon"]}""");

        Should.Throw<ArgumentOutOfRangeException>(() => day.HoursShortfall(Duration.FromMinutes(-1)));
        Should.Throw<ArgumentOutOfRangeException>(() => weekly.WeeklyShortfall(Duration.FromMinutes(-1)));
    }

    [Fact]
    public void RN_043_with_a_daily_target_the_scheduled_minutes_are_the_target_whatever_the_type_of_the_day()
    {
        // A night day of 8 hours: S_d = T_d = 480 over the 420 of a night workday; RN-047 warns of it by art. 61 when the template is saved (part 3g).
        var night = Flex("""{"bandStart":"22:00","bandEnd":"23:00","targetDailyMinutes":480,"days":["Mon"]}""").Resolve(Monday, MexicoCity, Limits());
        night.Classification.Type.ShouldBe(WorkdayType.Night);
        night.Scheduled.ShouldBe(Duration.FromMinutes(480));

        Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":300,"days":["Mon"]}""").Resolve(Monday, MexicoCity, Limits())
            .Scheduled.ShouldBe(Duration.FromMinutes(300));
    }

    [Theory]
    [InlineData("07:00", "09:00", WorkdayType.Day, 480)]
    [InlineData("14:30", "16:30", WorkdayType.Mixed, 450)]
    [InlineData("05:00", "07:00", WorkdayType.Mixed, 450)]
    [InlineData("16:00", "18:00", WorkdayType.Night, 420)]
    [InlineData("22:00", "00:00", WorkdayType.Night, 420)]
    public void RN_043_with_a_weekly_target_the_scheduled_minutes_are_the_daily_maximum_of_the_type_of_the_day(
        string bandStart, string bandEnd, WorkdayType type, int scheduled)
    {
        // The interval lasts the longest daily maximum (8 h) from the band: 14:30 to 22:30 has 150 night minutes and 16:00 to 24:00 has 240.
        var day = Flex($$"""{"bandStart":"{{bandStart}}","bandEnd":"{{bandEnd}}","targetWeeklyMinutes":2400,"days":["Mon"]}""")
            .Resolve(Monday, MexicoCity, Limits());

        day.Classification.Type.ShouldBe(type);
        day.Scheduled.ShouldBe(Duration.FromMinutes(scheduled));
        day.DailyTarget.ShouldBeNull();
    }

    [Fact]
    public void The_scheduled_minutes_of_a_weekly_target_and_its_interval_come_from_the_daily_maxima_of_the_legal_values()
    {
        // Values of the catalogue unlike the seed (invariant 7): 7 h of day, 6 h of night and 6.5 h mixed.
        var lower = Limits(dayMinutes: 420, nightMinutes: 360, mixedMinutes: 390);
        Weekly("07:00", "09:00").Resolve(Monday, MexicoCity, lower).Scheduled.ShouldBe(Duration.FromMinutes(420));
        var evening = Weekly("16:00", "18:00").Resolve(Monday, MexicoCity, lower);
        evening.Classification.ShouldBe(new WorkdayClassification(WorkdayType.Mixed, Duration.FromMinutes(420), Duration.FromMinutes(180)));
        evening.Scheduled.ShouldBe(Duration.FromMinutes(390));

        // The interval lasts the longest of the three maxima, here the mixed one: 13:00 to 20:30 has 30 night minutes; 7 h from 13:00 would have none.
        var mixedLongest = Weekly("13:00", "15:00").Resolve(Monday, MexicoCity, Limits(dayMinutes: 420, nightMinutes: 360, mixedMinutes: 450));
        mixedLongest.Classification.Type.ShouldBe(WorkdayType.Mixed);
        mixedLongest.Classified.ShouldBe([Between(13, 0, 20, 30)]);
        mixedLongest.Scheduled.ShouldBe(Duration.FromMinutes(450));
    }

    [Fact]
    public void RN_046_with_a_weekly_target_a_worker_under_16_is_scheduled_at_most_the_maximum_of_the_catalogue()
    {
        var weekly = Weekly("07:00", "09:00");
        weekly.Resolve(Monday, MexicoCity, Limits(), under16DailyMax: Duration.FromHours(6)).Scheduled.ShouldBe(Duration.FromHours(6));
        weekly.Resolve(Monday, MexicoCity, Limits(), under16DailyMax: Duration.FromHours(9)).Scheduled.ShouldBe(Duration.FromHours(8));
        weekly.Resolve(Monday, MexicoCity, Limits()).Scheduled.ShouldBe(Duration.FromHours(8));

        // A daily target stays the target: the rules of minors block a day of a worker under 16 over the maximum (part 3b, MinorScheduleRules).
        Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}""")
            .Resolve(Monday, MexicoCity, Limits(), under16DailyMax: Duration.FromHours(6)).Scheduled.ShouldBe(Duration.FromHours(8));
    }

    [Theory]
    [InlineData(6, 480, WorkdayType.Day, 0)]
    [InlineData(15, 450, WorkdayType.Mixed, 150)]
    [InlineData(17, 450, WorkdayType.Night, 270)]
    [InlineData(18, 420, WorkdayType.Night, 300)]
    [InlineData(5, 480, WorkdayType.Mixed, 60)]
    public void RN_045_a_flexible_day_is_classified_on_the_target_from_the_start_of_the_band(int bandStart, int target, WorkdayType type, int night)
    {
        // The examples of RN-045 (06:00 to 14:00, 15:00 to 22:30, 17:00 to 00:30, 18:00 to 01:00 and 05:00 to 13:00), as bands of one hour and targets.
        var day = Flex($$"""
            {"bandStart":"{{Hour(bandStart)}}","bandEnd":"{{Hour(bandStart + 1)}}","targetDailyMinutes":{{target.ToString(CultureInfo.InvariantCulture)}},"days":["Mon"]}
            """).Resolve(Monday, MexicoCity, Limits());

        day.Classification.ShouldBe(new WorkdayClassification(type, Duration.FromMinutes(target), Duration.FromMinutes(night)));
        var from = Between(bandStart, 0, bandStart + 1, 0).Start;
        day.Classified.ShouldBe([new Interval(from, from + Duration.FromMinutes(target))]);
    }

    [Theory]
    [InlineData("05:00", "10:00", WorkdayType.Mixed)]
    [InlineData("13:00", "16:00", WorkdayType.Mixed)]
    public void RN_045_a_flexible_day_is_classified_from_the_first_minute_of_its_band_and_not_from_its_end(string bandStart, string bandEnd, WorkdayType type)
    {
        // SUPUESTO 10 (PA-F2-003-3): 05:00 to 13:00 has 60 night minutes (from 10:00 it would be day) and 13:00 to 21:00 has 60 (from 16:00 it would be night).
        Flex($$"""{"bandStart":"{{bandStart}}","bandEnd":"{{bandEnd}}","targetDailyMinutes":480,"days":["Mon"]}""")
            .Resolve(Monday, MexicoCity, Limits()).Classification.ShouldBe(new WorkdayClassification(type, Duration.FromHours(8), Duration.FromHours(1)));
    }

    [Fact]
    public void RN_045_the_breaks_that_do_not_count_lengthen_the_interval_classified_and_are_deducted_from_their_windows()
    {
        // 6 hours from 14:00 with a meal of 60 minutes from 17:00 that does not count: 14:00 to 21:00 without 17:00 to 18:00, so 60 night minutes.
        var meal = Flex("""
            {"bandStart":"14:00","bandEnd":"16:00","targetDailyMinutes":360,"days":["Mon"],
            "breaks":[{"type":"Meal","window":["17:00","18:00"],"expectedMinutes":60,"computable":false}]}
            """).Resolve(Monday, MexicoCity, Limits());
        meal.Classified.ShouldBe([Between(14, 0, 17, 0), Between(18, 0, 21, 0)]);
        meal.Classification.ShouldBe(new WorkdayClassification(WorkdayType.Mixed, Duration.FromHours(6), Duration.FromHours(1)));
        meal.Scheduled.ShouldBe(Duration.FromHours(6));
        var window = meal.Breaks.ShouldHaveSingleItem();
        window.ShouldBe(new ScheduledBreakOfDay(BreakTypeCode.Meal, Between(17, 0, 18, 0), Duration.FromHours(1), PunchRequired: false, Computable: false));

        // A rest that counts is time worked: it does not lengthen the interval, which ends at 20:00 with no night minute.
        var rest = Flex("""
            {"bandStart":"14:00","bandEnd":"16:00","targetDailyMinutes":360,"days":["Mon"],
            "breaks":[{"type":"Rest","window":["17:00","17:30"],"expectedMinutes":30,"computable":true}]}
            """).Resolve(Monday, MexicoCity, Limits());
        rest.Classified.ShouldBe([Between(14, 0, 20, 0)]);
        rest.Classification.Type.ShouldBe(WorkdayType.Day);
    }

    [Theory]
    [InlineData("23:00", "00:00")]
    [InlineData("20:30", "21:30")]
    [InlineData("20:00", "21:00")]
    public void RN_045_a_break_that_does_not_count_and_falls_after_the_target_does_not_lengthen_the_interval_classified(string from, string to)
    {
        // 6 hours from 14:00 end at 20:00: a meal after that, or that starts within the hour after it, deducts nothing, so the day is 14:00 to 20:00, Day.
        var day = Flex($$"""
            {"bandStart":"14:00","bandEnd":"16:00","targetDailyMinutes":360,"days":["Mon"],
            "breaks":[{"type":"Meal","window":["{{from}}","{{to}}"],"expectedMinutes":60,"computable":false}]}
            """).Resolve(Monday, MexicoCity, Limits());

        day.Classified.ShouldBe([Between(14, 0, 20, 0)]);
        day.Classification.ShouldBe(new WorkdayClassification(WorkdayType.Day, Duration.FromHours(6), Duration.Zero));
        day.Breaks.ShouldHaveSingleItem().Expected.ShouldBe(Duration.FromHours(1));
    }

    [Fact]
    public void RN_045_a_break_that_the_target_reaches_lengthens_the_interval_only_by_what_it_deducts()
    {
        // 6.5 hours from 14:00 reach the meal of 20:00 to 21:00 after 6: it deducts its 60 minutes and the day ends at 21:30, with 30 night minutes.
        var reached = Flex("""
            {"bandStart":"14:00","bandEnd":"16:00","targetDailyMinutes":390,"days":["Mon"],
            "breaks":[{"type":"Meal","window":["20:00","21:00"],"expectedMinutes":60,"computable":false}]}
            """).Resolve(Monday, MexicoCity, Limits());
        reached.Classified.ShouldBe([Between(14, 0, 20, 0), Between(21, 0, 21, 30)]);
        reached.Classification.ShouldBe(new WorkdayClassification(WorkdayType.Mixed, Duration.FromMinutes(390), Duration.FromMinutes(30)));

        // A window of two hours from 19:30 takes its 60 minutes at its start (RN-026): 14:00 to 19:30, then 20:30 to 21:00.
        var wide = Flex("""
            {"bandStart":"14:00","bandEnd":"16:00","targetDailyMinutes":360,"days":["Mon"],
            "breaks":[{"type":"Meal","window":["19:30","21:30"],"expectedMinutes":60,"computable":false}]}
            """).Resolve(Monday, MexicoCity, Limits());
        wide.Classified.ShouldBe([Between(14, 0, 19, 30), Between(20, 30, 21, 0)]);
        wide.Classification.ShouldBe(new WorkdayClassification(WorkdayType.Mixed, Duration.FromHours(6), Duration.FromMinutes(30)));
    }

    [Fact]
    public void RN_046_with_a_weekly_target_a_break_after_the_longest_maximum_does_not_make_the_day_mixed()
    {
        // The longest maximum (8 h) from 12:00 ends at 20:00: a meal of 21:00 to 22:00 deducts nothing, so the day is Day and S_d = L_d = 8 h, not 7.5 h.
        var day = Flex("""
            {"bandStart":"12:00","bandEnd":"13:00","targetWeeklyMinutes":2400,"days":["Mon"],
            "breaks":[{"type":"Meal","window":["21:00","22:00"],"expectedMinutes":60,"computable":false}]}
            """).Resolve(Monday, MexicoCity, Limits());

        day.Classified.ShouldBe([Between(12, 0, 20, 0)]);
        day.Classification.Type.ShouldBe(WorkdayType.Day);
        day.Scheduled.ShouldBe(Duration.FromHours(8));
    }

    [Fact]
    public void RN_045_the_time_classified_is_the_target_wherever_the_window_of_a_break_that_does_not_count_falls()
    {
        // 6 hours from 14:00 and a meal of 60 minutes that does not count, its window of one or two hours at every quarter of the 24 hours from the band: what
        // is classified holds exactly the 6 hours, from 14:00 or, when the meal opens the band, from its end; never more, as when every break lengthened it.
        var start = Between(14, 0, 16, 0).Start;
        foreach (var width in new[] { 60, 120 })
        {
            for (var offset = 0; offset + width < 24 * 60; offset += 15)
            {
                var from = new LocalTime(14, 0).PlusMinutes(offset).ToString("HH':'mm", CultureInfo.InvariantCulture);
                var to = new LocalTime(14, 0).PlusMinutes(offset + width).ToString("HH':'mm", CultureInfo.InvariantCulture);
                var day = Flex($$"""
                    {"bandStart":"14:00","bandEnd":"16:00","targetDailyMinutes":360,"days":["Mon"],
                    "breaks":[{"type":"Meal","window":["{{from}}","{{to}}"],"expectedMinutes":60,"computable":false}]}
                    """).Resolve(Monday, MexicoCity, Limits());

                var window = $"{from}–{to}";
                day.Classified[0].Start.ShouldBe(offset == 0 ? start + Duration.FromHours(1) : start, window);
                day.Classified.Aggregate(Duration.Zero, static (sum, interval) => sum + interval.Duration).ShouldBe(Duration.FromHours(6), window);
                day.Classification.Worked.ShouldBe(Duration.FromHours(6), window);
            }
        }
    }

    [Fact]
    public void RN_003_in_Ciudad_Juarez_the_target_of_a_night_when_the_clock_goes_forward_is_real_time()
    {
        // The shift 22:00 to 06:00 of Saturday 13 March 2027 lasts 7 real hours (RN-003, CP-03); 8 hours of target from 22:00 end at 07:00 MDT.
        var juarez = Zone("America/Ciudad_Juarez");
        var day = Flex("""{"bandStart":"22:00","bandEnd":"23:00","targetDailyMinutes":480,"days":["Sat"]}""")
            .Resolve(new LocalDate(2027, 3, 13), juarez, Limits());

        day.Classified.ShouldBe([new Interval(Instant.FromUtc(2027, 3, 14, 5, 0), Instant.FromUtc(2027, 3, 14, 13, 0))]);
        day.Classification.ShouldBe(new WorkdayClassification(WorkdayType.Night, Duration.FromHours(8), Duration.FromHours(7)));
        day.Scheduled.ShouldBe(Duration.FromHours(8));
        day.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 3, 14, 6, 0));

        // A band that opens and closes in the hour that does not exist starts at the first valid instant after it (03:00 MDT).
        var skipped = Flex("""{"bandStart":"02:00","bandEnd":"02:30","targetDailyMinutes":480,"days":["Sun"]}""")
            .Resolve(new LocalDate(2027, 3, 14), juarez, Limits());
        skipped.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 3, 14, 9, 0));
        skipped.Classified.ShouldBe([new Interval(Instant.FromUtc(2027, 3, 14, 9, 0), Instant.FromUtc(2027, 3, 14, 17, 0))]);
        skipped.Classification.Type.ShouldBe(WorkdayType.Mixed);
    }

    [Fact]
    public void RN_041_the_days_of_a_flexible_schedule_have_the_kinds_of_a_weekly_template_with_the_same_days()
    {
        // RN-041, its example: Monday to Friday, Saturday is NonWorkingDay and Sunday RestDay.
        var weekdays = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"]}""");
        weekdays.KindOf(IsoDayOfWeek.Saturday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.NonWorkingDay);
        weekdays.KindOf(IsoDayOfWeek.Sunday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.RestDay);
        weekdays.KindOf(IsoDayOfWeek.Monday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.Workday);

        // Every set of days, every first day of the week and one to three rest days: the same kinds as a weekly template.
        for (var mask = 1; mask < 128; mask++)
        {
            var days = Enumerable.Range(1, 7).Where(day => (mask & (1 << (day - 1))) != 0).Select(static day => ScheduleWarnings.Code((IsoDayOfWeek)day)).ToList();
            var flexible = Flex($$"""{"bandStart":"08:00","bandEnd":"10:00","targetWeeklyMinutes":2400,"days":[{{string.Join(',', days.Select(static day => $"\"{day}\""))}}]}""");
            var template = Definition("{\"days\":{" + string.Join(',', days.Select(static day => $$"""
                "{{day}}":{"segments":[{"start":"09:00","end":"17:00"}]}
                """)) + "}}");
            for (var weekStart = IsoDayOfWeek.Monday; weekStart <= IsoDayOfWeek.Sunday; weekStart++)
            {
                for (var restDays = 1; restDays <= 3; restDays++)
                {
                    for (var day = IsoDayOfWeek.Monday; day <= IsoDayOfWeek.Sunday; day++)
                    {
                        flexible.KindOf(day, weekStart, restDays).ShouldBe(template.KindOf(day, weekStart, restDays), $"{string.Join(',', days)} from {weekStart}, {restDays}");
                    }
                }
            }
        }
    }

    [Fact]
    public void A_day_the_flexible_schedule_does_not_work_is_not_resolved()
    {
        var schedule = Flex("""{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Tue"]}""");

        Should.Throw<ArgumentException>(() => schedule.Resolve(Monday, MexicoCity, Limits()));
        Should.Throw<ArgumentOutOfRangeException>(() => schedule.Resolve(Monday.PlusDays(1), MexicoCity, Limits(), under16DailyMax: Duration.Zero));
    }

    [Fact]
    public void A_flexible_schedule_keeps_its_rules_when_it_is_built_without_its_text()
    {
        var band = new WallSpan(7 * 60, 10 * 60);
        var eight = Duration.FromHours(8);
        IsoDayOfWeek[] monday = [IsoDayOfWeek.Monday];

        Should.Throw<ArgumentException>(() => new FlexibleSchedule(band, null, eight, Duration.FromHours(40), monday, []));
        Should.Throw<ArgumentException>(() => new FlexibleSchedule(band, null, null, null, monday, []));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(band, new WallSpan((7 * 60) - 1, 15 * 60), eight, null, monday, []));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(band, new WallSpan((10 * 60) + 1, 15 * 60), eight, null, monday, []));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(new WallSpan(7 * 60, (31 * 60) + 1), null, eight, null, monday, []));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(new WallSpan(-1, 10 * 60), null, eight, null, monday, []));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(band, null, Duration.FromSeconds(28_830), null, monday, []));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(band, null, Duration.Zero, null, monday, []));
        Should.Throw<ArgumentException>(() => new FlexibleSchedule(band, null, eight, null, [], []));
        Should.Throw<ArgumentException>(() => new FlexibleSchedule(
            band, null, Duration.FromMinutes(1_400), null, monday, [new ScheduledBreak(BreakType.Meal, new WallSpan(13 * 60, 14 * 60), 60, false, false)]));
        Should.Throw<ArgumentOutOfRangeException>(() => new FlexibleSchedule(
            band, null, eight, null, monday, [.. Enumerable.Repeat(new ScheduledBreak(BreakType.Rest, new WallSpan(11 * 60, (11 * 60) + 10), 10, false, true), 7)]));
    }

    private static string Hour(int hour) => hour.ToString("00", CultureInfo.InvariantCulture) + ":00";

    private static FlexibleSchedule Weekly(string bandStart, string bandEnd) =>
        Flex($$"""{"bandStart":"{{bandStart}}","bandEnd":"{{bandEnd}}","targetWeeklyMinutes":2400,"days":["Mon"]}""");

    /// <summary>From one local hour to another of <see cref="Monday"/> in Mexico City, the end on the next day when it is not after the start.</summary>
    private static Interval Between(int fromHour, int fromMinute, int toHour, int toMinute)
    {
        var from = Monday.At(new LocalTime(fromHour, fromMinute)).InZoneStrictly(MexicoCity).ToInstant();
        var toDate = (toHour, toMinute).CompareTo((fromHour, fromMinute)) > 0 ? Monday : Monday.PlusDays(1);
        return new Interval(from, toDate.At(new LocalTime(toHour, toMinute)).InZoneStrictly(MexicoCity).ToInstant());
    }

    /// <summary>The values of the seed (8, 7 and 7.5 h a day; the night window and threshold of <see cref="Fixtures"/>), or others for one test.</summary>
    private static ScheduleLimits Limits(int dayMinutes = 480, int nightMinutes = 420, int mixedMinutes = 450) => new(
        Monday,
        Night,
        MixedThreshold,
        Duration.FromMinutes(dayMinutes),
        Duration.FromMinutes(nightMinutes),
        Duration.FromMinutes(mixedMinutes),
        Duration.FromHours(46),
        30,
        1);
}
