using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Minors;

/// <summary>
/// The rules of minors when a schedule is programmed (RN-047, last row; RN-051; art. 177 and 178; TST-015, the part of programming), over the days
/// programmed for one worker: who is under 16 and under 18 on each date (D36), Sunday and days of mandatory rest, overtime by day and by week, and the
/// daily maximum, the periods and the rests of a worker under 16, each limit from the values of the catalogue (<see cref="MinorLimits"/>).
/// </summary>
public sealed class MinorScheduleRulesTests
{
    /// <summary>Monday 4 January 2027.</summary>
    private static readonly LocalDate Monday = new(2027, 1, 4);

    /// <summary>Sunday 10 January 2027.</summary>
    private static readonly LocalDate Sunday = new(2027, 1, 10);

    /// <summary>The first day of the values in force of these tests.</summary>
    private static readonly LocalDate InForceFrom = new(2026, 12, 1);

    /// <summary>A worker of 17: turns 18 on 1 June 2027.</summary>
    private static readonly MinorDates Seventeen = new(null, new LocalDate(2027, 6, 1));

    /// <summary>A worker of 15: turns 16 on 1 March 2028 and 18 on 1 March 2030.</summary>
    private static readonly MinorDates Fifteen = new(new LocalDate(2028, 3, 1), new LocalDate(2030, 3, 1));

    private static readonly MinorDates Adult = new(null, null);

    [Fact]
    public void RN_051_a_worker_is_under_16_and_under_18_until_the_day_they_turn_16_and_18()
    {
        var dates = new MinorDates(new LocalDate(2027, 3, 10), new LocalDate(2029, 3, 10));

        dates.IsUnder16(new LocalDate(2027, 3, 9)).ShouldBeTrue();
        dates.IsUnder16(new LocalDate(2027, 3, 10)).ShouldBeFalse("the day they turn 16 they are 16");
        dates.IsUnder18(new LocalDate(2027, 3, 10)).ShouldBeTrue();
        dates.IsUnder18(new LocalDate(2029, 3, 9)).ShouldBeTrue();
        dates.IsUnder18(new LocalDate(2029, 3, 10)).ShouldBeFalse("the day they turn 18 they are 18");

        new MinorDates(null, new LocalDate(2029, 3, 10)).IsUnder16(new LocalDate(2027, 1, 1)).ShouldBeFalse("without Age16Date they are 16 or older (D36)");
        Adult.IsUnder16(Monday).ShouldBeFalse();
        Adult.IsUnder18(Monday).ShouldBeFalse();
    }

    [Fact]
    public void A_worker_under_16_is_under_18_even_when_the_row_lacks_the_day_they_turn_18()
    {
        // Organization refuses it; a row that held it anyway must not lift art. 178 from a worker of 15.
        var dates = new MinorDates(new LocalDate(2027, 3, 10), null);

        dates.IsUnder18(new LocalDate(2027, 3, 9)).ShouldBeTrue();
        dates.IsUnder18(new LocalDate(2027, 3, 10)).ShouldBeFalse();
    }

    [Fact]
    public void RN_051_work_programmed_on_a_sunday_for_a_worker_under_18_is_found_by_article_178()
    {
        var finding = Of(Seventeen, [Segment(Sunday, "09:00", "13:00")]).ShouldHaveSingleItem();

        finding.Code.ShouldBe(MinorScheduleRules.MinorSundayScheduled);
        finding.LegalBasis.ShouldBe("LFT 178");
        finding.Day.ShouldBe("Sun");
        finding.Date.ShouldBe(Sunday);
        finding.From.ShouldBe(InForceFrom);
        finding.Message.ShouldBe("El domingo 10-ene-2027 programa trabajo: un menor de 18 años no trabaja en domingo (art. 178).");

        Of(Seventeen, [Segment(Sunday.PlusDays(-1), "09:00", "13:00")]).ShouldBeEmpty("a Saturday");
        Of(new MinorDates(null, Sunday), [Segment(Sunday, "09:00", "13:00")]).ShouldBeEmpty("the worker turns 18 that Sunday");
        Of(new MinorDates(null, Sunday.PlusDays(1)), [Segment(Sunday, "09:00", "13:00")]).ShouldHaveSingleItem().Code.ShouldBe(MinorScheduleRules.MinorSundayScheduled);
    }

    [Fact]
    public void A_shift_that_crosses_midnight_into_a_sunday_programs_work_on_it_and_one_that_ends_at_midnight_does_not()
    {
        // 18:00 to 01:00 is a night workday of 7 h, within its maximum: only the Sunday is found.
        var saturday = new LocalDate(2027, 1, 9);
        var finding = Of(Seventeen, [Segment(saturday, "18:00", "01:00")]).ShouldHaveSingleItem();

        finding.Date.ShouldBe(saturday);
        finding.Day.ShouldBe("Sat");
        finding.Message.ShouldBe("La jornada del sábado 9-ene-2027 programa trabajo el domingo 10-ene-2027: un menor de 18 años no trabaja en domingo (art. 178).");

        Of(Seventeen, [Segment(saturday, "17:00", "00:00")]).ShouldBeEmpty("it ends at midnight, before the first minute of the Sunday");
    }

    [Fact]
    public void RN_051_work_programmed_on_a_day_of_mandatory_rest_for_a_worker_under_18_is_found_by_article_178()
    {
        // A holiday designated to work (art. 75) is a day programmed (RN-041): Monday 1 February 2027 (art. 74).
        var february = new LocalDate(2027, 2, 1);
        var finding = Of(Seventeen, [Segment(february, "09:00", "13:00")], [february]).ShouldHaveSingleItem();

        finding.Code.ShouldBe(MinorScheduleRules.MinorHolidayScheduled);
        finding.LegalBasis.ShouldBe("LFT 178");
        finding.Day.ShouldBe("Mon");
        finding.Date.ShouldBe(february);
        finding.Message.ShouldBe("El lunes 1-feb-2027 es un día de descanso obligatorio y programa trabajo: un menor de 18 años no trabaja en esos días (art. 178).");

        // A shift of 31 December that ends on 1 January.
        Of(Seventeen, [Segment(new LocalDate(2026, 12, 31), "18:00", "01:00")], [new LocalDate(2027, 1, 1)]).ShouldHaveSingleItem().Message.ShouldBe(
            "La jornada del jueves 31-dic-2026 programa trabajo el viernes 1-ene-2027, un día de descanso obligatorio: un menor de 18 años no trabaja en esos días (art. 178).");

        // A holiday on a Sunday is both.
        Of(Seventeen, [Segment(Sunday, "09:00", "13:00")], [Sunday]).Select(static found => found.Code)
            .ShouldBe([MinorScheduleRules.MinorSundayScheduled, MinorScheduleRules.MinorHolidayScheduled]);
    }

    [Fact]
    public void The_sundays_and_the_holidays_of_a_minor_are_forbidden_by_the_value_of_the_catalogue()
    {
        // minors_sunday_holiday_work_allowed = true is not the law today: it shows that the rule reads the value, never a constant.
        Of(Seventeen, [Segment(Sunday, "09:00", "13:00")], [Sunday], Limits(sundayHolidayAllowed: true)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-015")]
    public void RN_051_a_worker_of_17_programmed_one_hour_over_the_daily_maximum_is_blocked_for_overtime()
    {
        // CP-15, the part of programming: a worker of 17 with one hour of overtime programmed (art. 178), which blocks whatever the policy says.
        var finding = Of(Seventeen, [Segment(Monday, "07:00", "16:00")]).ShouldHaveSingleItem();

        finding.Code.ShouldBe(MinorScheduleRules.MinorDailyOvertimeScheduled);
        finding.LegalBasis.ShouldBe("LFT 178");
        finding.Day.ShouldBe("Mon");
        finding.Date.ShouldBe(Monday);
        finding.Message.ShouldBe("El lunes 4-ene-2027 programa 9 h y el máximo diario de una jornada diurna es de 8 h: un menor de 18 años no trabaja horas extra (art. 178).");
        ScheduleActions.Decide([finding], [ScheduleActions.Parse("warn")]).Blocking.ShouldBe([finding]);
    }

    [Theory]
    [InlineData("07:00", "15:00", null)]
    [InlineData("07:00", "15:01", "El lunes 4-ene-2027 programa 8.02 h y el máximo diario de una jornada diurna es de 8 h: un menor de 18 años no trabaja horas extra (art. 178).")]
    [InlineData("22:00", "05:00", null)]
    [InlineData("22:00", "05:01", "El lunes 4-ene-2027 programa 7.02 h y el máximo diario de una jornada nocturna es de 7 h: un menor de 18 años no trabaja horas extra (art. 178).")]
    public void RN_051_a_day_of_a_worker_under_18_exactly_at_the_maximum_of_its_type_is_not_overtime_and_one_minute_more_is(string start, string end, string? message) =>
        Of(Seventeen, [Segment(Monday, start, end)]).Select(static found => found.Message).ShouldBe(message is null ? [] : [message]);

    [Fact]
    public void The_overtime_of_a_minor_is_measured_with_the_values_of_the_catalogue()
    {
        var nine = Segment(Monday, "07:00", "16:00");

        Of(Seventeen, [nine], limits: Limits(dailyDayHours: 9)).ShouldBeEmpty("a daily maximum of 9 h");
        Of(Seventeen, [nine], limits: Limits(overtimeAllowed: true)).ShouldBeEmpty("minors_overtime_allowed = true, which is not the law today");

        var week = Week(Monday, 6, "07:00", "15:00");
        Of(Seventeen, week, limits: Limits(weeklyHours: 48)).ShouldBeEmpty("a weekly maximum of 48 h");
        Of(Seventeen, week, limits: Limits(overtimeAllowed: true)).ShouldBeEmpty("48 h with minors_overtime_allowed = true");
    }

    [Fact]
    public void RN_051_a_week_of_a_worker_under_18_over_the_weekly_maximum_is_found_by_article_178()
    {
        // Monday to Saturday 8 h: 48 h over the 46 h of 2027, with no day over its maximum.
        var finding = Of(Seventeen, Week(Monday, 6, "07:00", "15:00")).ShouldHaveSingleItem();

        finding.Code.ShouldBe(MinorScheduleRules.MinorWeeklyOvertimeScheduled);
        finding.LegalBasis.ShouldBe("LFT 178");
        finding.Day.ShouldBeNull();
        finding.Date.ShouldBe(Monday);
        finding.From.ShouldBe(InForceFrom);
        finding.Message.ShouldBe("La semana del lunes 4-ene-2027 programa 48 h y el máximo semanal es de 46 h: un menor de 18 años no trabaja horas extra (art. 178).");
    }

    [Fact]
    public void A_week_of_a_minor_exactly_at_the_weekly_maximum_is_not_overtime_and_one_minute_more_is()
    {
        // Five days of 8 h and a Saturday of 6 h are 46 h.
        var five = Week(Monday, 5, "07:00", "15:00");
        var saturday = Monday.PlusDays(5);

        Of(Seventeen, [.. five, Segment(saturday, "07:00", "13:00")]).ShouldBeEmpty();
        Of(Seventeen, [.. five, Segment(saturday, "07:00", "13:01")]).ShouldHaveSingleItem().Message.ShouldStartWith("La semana del lunes 4-ene-2027 programa 46.02 h");
    }

    [Fact]
    public void The_week_of_a_minor_starts_on_week_start_day_and_takes_the_lowest_weekly_maximum_in_force_in_it()
    {
        // From Wednesday (week_start_day), the same 48 h fall in two weeks of 16 h and 32 h.
        Of(Seventeen, Week(Monday, 6, "07:00", "15:00"), limits: Limits(weekStart: IsoDayOfWeek.Wednesday)).ShouldBeEmpty();

        // 27 December 2027 to 2 January 2028: 46 h and then 44 h (RN-006, most_favorable): 45 h are over 44.
        var december = new LocalDate(2027, 12, 27);
        var minor = new MinorDates(null, new LocalDate(2029, 1, 1));
        List<ScheduledDay> days = [.. Week(december, 5, "07:00", "15:00"), Segment(december.PlusDays(5), "07:00", "12:00")];
        MinorScheduleRules.Of(minor, days, new HashSet<LocalDate>(), [Limits(), Limits(new LocalDate(2028, 1, 1), weeklyHours: 44)])
            .ShouldHaveSingleItem().Message.ShouldBe("La semana del lunes 27-dic-2027 programa 45 h y el máximo semanal es de 44 h: un menor de 18 años no trabaja horas extra (art. 178).");
        MinorScheduleRules.Of(minor, days, new HashSet<LocalDate>(), [Limits()]).ShouldBeEmpty("45 h are within 46");
    }

    [Fact]
    public void A_week_is_checked_when_the_worker_is_under_18_on_any_day_of_it()
    {
        // The worker turns 18 on Thursday 7 January: the week still counts all its days.
        Of(new MinorDates(null, new LocalDate(2027, 1, 7)), Week(Monday, 6, "07:00", "15:00")).ShouldHaveSingleItem().Code
            .ShouldBe(MinorScheduleRules.MinorWeeklyOvertimeScheduled);
        Of(new MinorDates(null, Monday), Week(Monday, 6, "07:00", "15:00")).ShouldBeEmpty("18 from the first day of the week");
    }

    [Fact]
    public void RN_051_a_worker_under_16_programmed_over_6_hours_a_day_is_found_by_article_177()
    {
        // Three periods of 2 h with rests of 1 h are 6 h, the maximum; one minute more is over it.
        Of(Fifteen, [Day(Monday, Segments(("09:00", "11:00"), ("12:00", "14:00"), ("15:00", "17:00")))]).ShouldBeEmpty();
        var over = Day(Monday, Segments(("09:00", "11:00"), ("12:00", "14:00"), ("15:00", "17:01")));
        var finding = Of(Fifteen, [over]).ShouldHaveSingleItem();

        finding.Code.ShouldBe(MinorScheduleRules.MinorDailyMaxExceeded);
        finding.LegalBasis.ShouldBe("LFT 177");
        finding.Date.ShouldBe(Monday);
        finding.Message.ShouldBe("El lunes 4-ene-2027 programa 6.02 h: un menor de 16 años trabaja a lo más 6 h al día (art. 177).");

        // The same day for a worker of 17 is within the 8 h of a day workday, and the maximum is the one of the catalogue (minors_u16_daily_max_hours).
        Of(Seventeen, [over]).ShouldBeEmpty();
        Of(Fifteen, [over], limits: Limits(underSixteenDailyMinutes: 420)).ShouldBeEmpty();

        // Nine hours in periods of 3 h are one finding of art. 177, not also overtime.
        Of(Fifteen, [Day(Monday, Segments(("07:00", "10:00"), ("11:00", "14:00"), ("15:00", "18:00")))]).Select(static found => found.Code)
            .ShouldBe([MinorScheduleRules.MinorDailyMaxExceeded]);
    }

    [Theory]
    [InlineData("12:00", "13:00", null)]
    [InlineData("12:01", "13:01", "El lunes 4-ene-2027 programa 3.02 h seguidas sin un reposo de al menos 1 h: un menor de 16 años trabaja periodos de a lo más 3 h (art. 177).")]
    public void RN_051_a_worker_under_16_works_periods_of_at_most_3_hours(string firstEnd, string secondStart, string? message) =>
        Of(Fifteen, [Day(Monday, Segments(("09:00", firstEnd), (secondStart, "15:00")))]).Select(static found => found.Message).ShouldBe(message is null ? [] : [message]);

    [Theory]
    [InlineData("12:00", null)]
    [InlineData("11:59", "El lunes 4-ene-2027 programa 4 h seguidas sin un reposo de al menos 1 h: un menor de 16 años trabaja periodos de a lo más 3 h (art. 177).")]
    public void RN_051_a_rest_shorter_than_1_hour_does_not_end_a_period_of_a_worker_under_16(string secondStart, string? message) =>
        Of(Fifteen, [Day(Monday, Segments(("09:00", "11:00"), (secondStart, "13:00")))]).Select(static found => found.Message).ShouldBe(message is null ? [] : [message]);

    [Fact]
    public void The_periods_and_the_rests_of_a_worker_under_16_are_the_ones_of_the_catalogue()
    {
        // minors_u16_max_period_hours = 4 lets a period of 3 h 1 min; minors_u16_min_rest_hours = 0.5 makes a rest of 59 minutes end a period.
        Of(Fifteen, [Day(Monday, Segments(("09:00", "12:01"), ("13:01", "15:00")))], limits: Limits(underSixteenPeriodMinutes: 240)).ShouldBeEmpty();
        Of(Fifteen, [Day(Monday, Segments(("09:00", "11:00"), ("11:59", "13:00")))], limits: Limits(underSixteenRestMinutes: 30)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Meal", false, false)]
    [InlineData("Rest", false, false)]
    [InlineData("Meal", true, false)]
    [InlineData("Rest", true, false)]
    [InlineData("Personal", false, true)]
    [InlineData("UncountedTravel", false, true)]
    [InlineData("Lactation", true, true)]
    public void Only_a_meal_or_a_rest_ends_a_period_of_a_worker_under_16_whether_it_counts_or_not(string type, bool computable, bool found)
    {
        // 09:00 to 15:00 with a break from 12:00 to 13:00: periods of 3 h and 2 h when it is a meal or a rest (art. 64 calls them "horas de reposo" even
        // when they count); one period of 6 h when it is a nursing break, a trip or a personal break.
        var day = Day(Monday, """{"segments":[{"start":"09:00","end":"15:00"}],"breaks":[{"type":"TYPE","window":["12:00","13:00"],"expectedMinutes":60,"computable":COMPUTABLE}]}"""
            .Replace("TYPE", type, StringComparison.Ordinal).Replace("COMPUTABLE", computable ? "true" : "false", StringComparison.Ordinal));

        Of(Fifteen, [day]).Select(static finding => finding.Message).ShouldBe(found
            ? ["El lunes 4-ene-2027 programa 6 h seguidas sin un reposo de al menos 1 h: un menor de 16 años trabaja periodos de a lo más 3 h (art. 177)."]
            : []);
    }

    [Fact]
    public void A_short_break_never_makes_the_day_of_a_worker_under_16_worse_than_none()
    {
        // 09:00 to 11:00 with a rest of 15 minutes is one period of 2 h, as without it.
        Of(Fifteen, [Day(Monday, """{"segments":[{"start":"09:00","end":"11:00"}],"breaks":[{"type":"Rest","window":["10:00","10:15"],"expectedMinutes":15,"computable":true}]}""")])
            .ShouldBeEmpty();
        Of(Fifteen, [Segment(Monday, "09:00", "11:00")]).ShouldBeEmpty();
    }

    [Fact]
    public void A_meal_with_a_wider_window_is_taken_from_its_start_as_RN_026_deducts_it()
    {
        // 09:00 to 15:00 with a meal of 60 minutes in 11:00–14:00: from 11:00, so the periods are of 2 h and 3 h.
        Of(Fifteen, [Day(Monday, """{"segments":[{"start":"09:00","end":"15:00"}],"breaks":[{"type":"Meal","window":["11:00","14:00"],"expectedMinutes":60}]}""")])
            .ShouldBeEmpty();

        // In 12:30–14:00, from 12:30: a period of 3.5 h first.
        Of(Fifteen, [Day(Monday, """{"segments":[{"start":"09:00","end":"15:00"}],"breaks":[{"type":"Meal","window":["12:30","14:00"],"expectedMinutes":60}]}""")])
            .ShouldHaveSingleItem().Message.ShouldStartWith("El lunes 4-ene-2027 programa 3.5 h seguidas");
    }

    [Fact]
    public void The_periods_of_a_worker_under_16_are_measured_in_real_time_in_the_zone_of_the_day()
    {
        // In Tijuana the clocks go forward at 02:00 on Sunday 14 March 2027, so 00:00 to 04:00 lasts 3 h of real time and is within the 3 h, though it reads
        // 4 h on the clock (that Sunday is found apart); the next day, the same hours last 4 h.
        Of(Fifteen, [Day(new LocalDate(2027, 3, 14), Segments(("00:00", "04:00")), "America/Tijuana")]).Where(static found => found.Code == MinorScheduleRules.MinorPeriodWithoutRest)
            .ShouldBeEmpty();
        Of(Fifteen, [Day(new LocalDate(2027, 3, 15), Segments(("00:00", "04:00")), "America/Tijuana")]).Where(static found => found.Code == MinorScheduleRules.MinorPeriodWithoutRest)
            .ShouldHaveSingleItem().Message.ShouldStartWith("El lunes 15-mar-2027 programa 4 h seguidas");
    }

    [Fact]
    public void The_rules_of_a_minor_use_the_values_in_force_on_each_date()
    {
        // A reform lowers minors_u16_daily_max_hours to 5 h from 1 March 2027: a day of 5.5 h is within it before and over it after.
        var reform = new LocalDate(2027, 3, 1);
        var hours = Segments(("09:00", "11:00"), ("12:00", "14:00"), ("15:00", "16:30"));
        var finding = MinorScheduleRules.Of(
                Fifteen, [Day(new LocalDate(2027, 2, 22), hours), Day(reform, hours)], new HashSet<LocalDate>(), [Limits(), Limits(reform, underSixteenDailyMinutes: 300)])
            .ShouldHaveSingleItem();

        finding.Date.ShouldBe(reform);
        finding.From.ShouldBe(reform);
        finding.Message.ShouldBe("El lunes 1-mar-2027 programa 5.5 h: un menor de 16 años trabaja a lo más 5 h al día (art. 177).");
    }

    [Fact]
    public void The_rules_of_minors_do_not_reach_an_adult()
    {
        List<ScheduledDay> days = [Segment(Sunday, "07:00", "17:00"), .. Week(Monday, 6, "07:00", "17:00")];

        Of(Adult, days, [Sunday]).ShouldBeEmpty();
        Of(new MinorDates(null, new LocalDate(2027, 1, 1)), days, [Sunday]).ShouldBeEmpty("turned 18 before");
    }

    [Fact]
    public void Periods_out_of_order_or_a_day_without_values_in_force_are_refused()
    {
        Should.Throw<ArgumentException>(() => MinorScheduleRules.Of(Seventeen, [Segment(Monday, "09:00", "13:00")], new HashSet<LocalDate>(), [Limits(new LocalDate(2027, 2, 1)), Limits()]));
        Should.Throw<ArgumentException>(() => MinorScheduleRules.Of(Seventeen, [Segment(Monday, "09:00", "13:00")], new HashSet<LocalDate>(), [Limits(new LocalDate(2027, 2, 1))]));
    }

    private static IReadOnlyList<ScheduleWarning> Of(MinorDates dates, IReadOnlyList<ScheduledDay> days, LocalDate[]? holidays = null, MinorLimits? limits = null) =>
        MinorScheduleRules.Of(dates, days, new HashSet<LocalDate>(holidays ?? []), [limits ?? Limits()]);

    /// <summary>A day of one segment, in UTC.</summary>
    private static ScheduledDay Segment(LocalDate date, string start, string end) => Day(date, Segments((start, end)));

    /// <summary><paramref name="count"/> days in a row from <paramref name="first"/>, each with the same segment.</summary>
    private static List<ScheduledDay> Week(LocalDate first, int count, string start, string end) =>
        [.. Enumerable.Range(0, count).Select(day => Segment(first.PlusDays(day), start, end))];

    /// <summary>The definition of a day with these segments.</summary>
    private static string Segments(params (string Start, string End)[] segments) =>
        """{"segments":[""" + string.Join(',', segments.Select(static segment => $$"""{"start":"{{segment.Start}}","end":"{{segment.End}}"}""")) + "]}";

    /// <summary>A day defined by <paramref name="json"/> on <paramref name="date"/>, in UTC or in <paramref name="zone"/>.</summary>
    private static ScheduledDay Day(LocalDate date, string json, string? zone = null) =>
        Fixtures.Definition("{\"days\":{\"Mon\":" + json + "}}").Days[IsoDayOfWeek.Monday].Resolve(date, zone is null ? DateTimeZone.Utc : Fixtures.Zone(zone));

    /// <summary>The values of the seed <c>LFT-2026-05</c> in force from <paramref name="from"/>, with the weekly maximum of 2027, unless others are given.</summary>
    private static MinorLimits Limits(
        LocalDate? from = null,
        int weeklyHours = 46,
        int dailyDayHours = 8,
        bool overtimeAllowed = false,
        bool sundayHolidayAllowed = false,
        int underSixteenDailyMinutes = 360,
        int underSixteenPeriodMinutes = 180,
        int underSixteenRestMinutes = 60,
        IsoDayOfWeek weekStart = IsoDayOfWeek.Monday) => new(
        new ScheduleLimits(
            from ?? InForceFrom,
            Fixtures.Night,
            Fixtures.MixedThreshold,
            Duration.FromHours(dailyDayHours),
            Duration.FromHours(7),
            Duration.FromMinutes(450),
            Duration.FromHours(weeklyHours),
            30,
            1),
        weekStart,
        overtimeAllowed,
        sundayHolidayAllowed,
        Duration.FromMinutes(underSixteenDailyMinutes),
        Duration.FromMinutes(underSixteenPeriodMinutes),
        Duration.FromMinutes(underSixteenRestMinutes));
}
