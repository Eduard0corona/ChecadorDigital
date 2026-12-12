using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>A day of a schedule on a date (RN-040): its segments, the breaks that do not count (RN-026) and <c>S_d</c>.</summary>
public sealed class ScheduledDayTests
{
    private static readonly LocalDate Monday = new(2027, 1, 11);
    private static readonly DateTimeZone MexicoCity = Zone("America/Mexico_City");

    [Fact]
    public void RF_TUR_001_CA1_and_RN_040_a_day_of_09_to_18_with_a_meal_of_14_to_15_that_does_not_count_is_8_hours()
    {
        var day = Day("09:00", "18:00", """{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}""")
            .Resolve(Monday, MexicoCity);
        day.Scheduled.ShouldBe(Duration.FromMinutes(480));
        day.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 11, 15, 0));
        day.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 12, 0, 0));
        day.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 20, 0), Instant.FromUtc(2027, 1, 11, 21, 0))]);
        day.Effective.ShouldBe([
            new Interval(Instant.FromUtc(2027, 1, 11, 15, 0), Instant.FromUtc(2027, 1, 11, 20, 0)),
            new Interval(Instant.FromUtc(2027, 1, 11, 21, 0), Instant.FromUtc(2027, 1, 12, 0, 0)),
        ]);
        day.Continuous.ShouldBeFalse();
    }

    [Fact]
    public void RF_TUR_006_CA1_a_break_that_counts_is_not_deducted_and_neither_is_a_nursing_break()
    {
        Day("09:00", "17:00", """{"type":"Rest","window":["12:00","12:30"],"expectedMinutes":30,"computable":true}""")
            .Resolve(Monday, MexicoCity).Scheduled.ShouldBe(Duration.FromHours(8));
        var nursing = Day("09:00", "17:00", """{"type":"Lactation","window":["11:00","12:00"],"expectedMinutes":60}""").Resolve(Monday, MexicoCity);
        nursing.Scheduled.ShouldBe(Duration.FromHours(8));
        nursing.DeductedBreaks.ShouldBeEmpty();
    }

    [Theory]
    [Trait("TST", "TST-001")]
    [InlineData(true, 420)]
    [InlineData(false, 390)]
    public void CP_01_the_night_of_22_to_05_counts_its_meal_of_01_00_to_01_30_only_if_the_worker_cannot_leave(bool computable, int minutes)
    {
        // 03 §15 CP-01: S_d is 420 with the meal that counts and 390 with free exit (the variant of its fixture). The engine receives this S_d.
        var meal = """{"type":"Meal","window":["01:00","01:30"],"expectedMinutes":30,"computable":""" + (computable ? "true" : "false") + "}";

        Day("22:00", "05:00", meal).Resolve(new LocalDate(2027, 1, 18), MexicoCity).Scheduled.ShouldBe(Duration.FromMinutes(minutes));
    }

    [Theory]
    [Trait("TST", "TST-003")]
    [InlineData(2027, 11, 6, 480)]
    [InlineData(2027, 3, 13, 360)]
    public void CP_03_in_Ciudad_Juarez_the_night_of_22_to_05_before_a_change_of_offset_lasts_its_real_hours(int year, int month, int date, int minutes)
    {
        // 03 §15 CP-03: the clock goes back on Sunday 7 November 2027 and forward on Sunday 14 March, at 02:00, so the shift lasts 8 and 6 real hours.
        Day("22:00", "05:00").Resolve(new LocalDate(year, month, date), Zone("America/Ciudad_Juarez")).Scheduled.ShouldBe(Duration.FromMinutes(minutes));
    }

    [Fact]
    public void A_break_between_two_segments_deducts_nothing_as_in_the_example_of_06()
    {
        // 06 ENT-WorkScheduleVersion: 09:00–14:00 and 16:00–20:00 with a meal of 14:00 to 15:00. RN-026 deducts min(60, |segments ∩ window|) = 0.
        var day = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"09:00","end":"14:00"},{"start":"16:00","end":"20:00"}],
            "breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false}},
            "flex":{}}
            """).Days[IsoDayOfWeek.Monday].Resolve(Monday, MexicoCity);
        day.Scheduled.ShouldBe(Duration.FromHours(9));
        day.DeductedBreaks.ShouldBeEmpty();
        day.Segments.Count.ShouldBe(2);
    }

    [Fact]
    public void A_window_longer_than_its_break_takes_the_break_from_its_start_and_a_window_half_outside_takes_only_what_is_inside()
    {
        var wide = Day("09:00", "18:00", """{"type":"Meal","window":["13:00","16:00"],"expectedMinutes":60}""").Resolve(Monday, MexicoCity);
        wide.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 19, 0), Instant.FromUtc(2027, 1, 11, 20, 0))]);
        wide.Scheduled.ShouldBe(Duration.FromHours(8));

        // The window 17:30–18:30 covers only 30 minutes of the segment: min(60, 30) = 30.
        var edge = Day("09:00", "18:00", """{"type":"Meal","window":["17:30","18:30"],"expectedMinutes":60}""").Resolve(Monday, MexicoCity);
        edge.Scheduled.ShouldBe(Duration.FromMinutes(510));
    }

    [Fact]
    public void Two_breaks_with_the_same_window_take_consecutive_parts_and_never_the_same_minutes_twice()
    {
        var day = Day("09:00", "18:00", """
            {"type":"Meal","window":["14:00","15:00"],"expectedMinutes":40},{"type":"Rest","window":["14:00","15:00"],"expectedMinutes":40}
            """).Resolve(Monday, MexicoCity);
        day.DeductedBreaks.ShouldBe([
            new Interval(Instant.FromUtc(2027, 1, 11, 20, 0), Instant.FromUtc(2027, 1, 11, 20, 40)),
            new Interval(Instant.FromUtc(2027, 1, 11, 20, 40), Instant.FromUtc(2027, 1, 11, 21, 0)),
        ]);
        day.Scheduled.ShouldBe(Duration.FromHours(8));
    }

    [Fact]
    public void A_night_shift_crosses_midnight_its_break_after_midnight_belongs_to_it_and_its_date_is_the_date_of_its_start()
    {
        var day = Day("22:00", "06:00", """{"type":"Meal","window":["02:00","02:30"],"expectedMinutes":30}""", continuous: true).Resolve(Monday, MexicoCity);
        day.Date.ShouldBe(Monday);
        day.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 12, 4, 0));
        day.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 12, 12, 0));
        day.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 12, 8, 0), Instant.FromUtc(2027, 1, 12, 8, 30))]);
        day.Scheduled.ShouldBe(Duration.FromMinutes(450));
        day.Continuous.ShouldBeTrue();
        day.Classify(Night, MixedThreshold).Type.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void A_split_day_whose_second_segment_starts_after_midnight_and_a_window_of_the_evening_before_for_a_day_that_starts_at_midnight()
    {
        var split = Fixtures.Definition("""{"days":{"Fri":{"segments":[{"start":"18:00","end":"23:00"},{"start":"00:30","end":"03:00"}]}}}""")
            .Days[IsoDayOfWeek.Friday].Resolve(new LocalDate(2027, 1, 15), MexicoCity);
        split.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 16, 9, 0));
        split.Scheduled.ShouldBe(Duration.FromMinutes(450));

        var early = Day("00:00", "08:00", """{"type":"Rest","window":["23:50","00:20"],"expectedMinutes":30}""").Resolve(Monday, MexicoCity);
        early.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 6, 0), Instant.FromUtc(2027, 1, 11, 6, 20))]);
        early.Scheduled.ShouldBe(Duration.FromMinutes(460));
    }
    [Fact]
    public void RN_026_each_break_comes_in_the_order_of_the_template_with_its_type_its_window_as_instants_its_minutes_and_whether_it_is_punched_and_counts()
    {
        // The meal comes first in the template and keeps that place, although the rest starts earlier: the template orders the breaks (BLK-F1-017).
        var day = Day("09:00", "18:00", """
            {"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":true,"computable":false},
            {"type":"Rest","window":["11:00","11:20"],"expectedMinutes":15,"punchRequired":false,"computable":true}
            """).Resolve(Monday, MexicoCity);

        day.Breaks.ShouldBe([
            new ScheduledBreakOfDay(
                BreakTypeCode.Meal, new Interval(Instant.FromUtc(2027, 1, 11, 20, 0), Instant.FromUtc(2027, 1, 11, 21, 0)), Duration.FromMinutes(60), true, false),
            new ScheduledBreakOfDay(
                BreakTypeCode.Rest, new Interval(Instant.FromUtc(2027, 1, 11, 17, 0), Instant.FromUtc(2027, 1, 11, 17, 20)), Duration.FromMinutes(15), false, true),
        ]);
        day.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 20, 0), Instant.FromUtc(2027, 1, 11, 21, 0))]);
    }

    [Fact]
    public void RN_026_a_window_that_goes_past_the_segment_comes_whole_and_only_the_minutes_inside_the_segment_are_deducted()
    {
        // The window 17:30–18:30 covers 30 minutes of the segment 09:00–18:00: the break is published whole, as the template keeps it (BLK-F1-017), and
        // S_d deducts min(60, 30) = 30. The engine does the same intersection with what was worked.
        var day = Day("09:00", "18:00", """{"type":"Meal","window":["17:30","18:30"],"expectedMinutes":60}""").Resolve(Monday, MexicoCity);

        day.Breaks.Single().Window.ShouldBe(new Interval(Instant.FromUtc(2027, 1, 11, 23, 30), Instant.FromUtc(2027, 1, 12, 0, 30)));
        day.Breaks.Single().Expected.ShouldBe(Duration.FromMinutes(60));
        day.DeductedBreaks.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 23, 30), Instant.FromUtc(2027, 1, 12, 0, 0))]);
        day.Scheduled.ShouldBe(Duration.FromMinutes(510));
    }

    [Theory]
    [InlineData("Meal", BreakTypeCode.Meal)]
    [InlineData("Rest", BreakTypeCode.Rest)]
    [InlineData("Personal", BreakTypeCode.Personal)]
    [InlineData("Lactation", BreakTypeCode.Lactation)]
    [InlineData("UncountedTravel", BreakTypeCode.UncountedTravel)]
    public void RN_026_each_of_the_five_types_of_break_keeps_its_type(string type, BreakTypeCode code)
    {
        var computable = type == "Lactation" ? "true" : "false";
        var day = Day("09:00", "18:00", "{\"type\":\"" + type + "\",\"window\":[\"12:00\",\"12:30\"],\"expectedMinutes\":30,\"computable\":" + computable + "}")
            .Resolve(Monday, MexicoCity);

        day.Breaks.Select(static scheduledBreak => scheduledBreak.Type).ShouldBe([code]);
    }

    [Fact]
    public void RN_003_the_window_of_a_break_after_midnight_belongs_to_the_next_date_and_a_day_without_breaks_has_none()
    {
        var night = Day("22:00", "06:00", """{"type":"Meal","window":["02:00","02:30"],"expectedMinutes":30}""", continuous: true).Resolve(Monday, MexicoCity);
        night.Breaks.Single().Window.ShouldBe(new Interval(Instant.FromUtc(2027, 1, 12, 8, 0), Instant.FromUtc(2027, 1, 12, 8, 30)));

        Day("09:00", "17:00").Resolve(Monday, MexicoCity).Breaks.ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-003")]
    public void RN_003_in_Ciudad_Juarez_the_window_of_a_break_takes_the_offset_of_its_own_wall_clock_minutes_on_the_night_the_clock_goes_back()
    {
        // 03 §15 CP-03: the clock goes back at 02:00 on Sunday 7-nov-2027. 00:30 is still MDT (−06) and 04:00 is already MST (−07).
        var day = Day("22:00", "05:00", """
            {"type":"Rest","window":["00:30","00:45"],"expectedMinutes":15,"computable":true},
            {"type":"Meal","window":["04:00","04:30"],"expectedMinutes":30}
            """).Resolve(new LocalDate(2027, 11, 6), Zone("America/Ciudad_Juarez"));

        day.Breaks.Select(static scheduledBreak => scheduledBreak.Window).ShouldBe([
            new Interval(Instant.FromUtc(2027, 11, 7, 6, 30), Instant.FromUtc(2027, 11, 7, 6, 45)),
            new Interval(Instant.FromUtc(2027, 11, 7, 11, 0), Instant.FromUtc(2027, 11, 7, 11, 30)),
        ]);
        day.Scheduled.ShouldBe(Duration.FromMinutes(450), "eight real hours minus the meal that does not count");
    }
}
