using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests.Flexible;

/// <summary>
/// A flexible template saved and in force (RN-043; BLK-F2-003 part 3g): the figures of its version (<c>SUPUESTO</c> 37 to 39 of the note), its warnings of
/// RN-047 (<c>SUPUESTO</c> 40 and 41), its effective day (<c>SUPUESTO</c> 42) and the scheduled hours it passes to the calculation of the workday
/// (<c>SUPUESTO</c> 43), with the values of the seed <c>LFT-2026-05</c>.
/// </summary>
public sealed class FlexibleTemplateTests
{
    private const string WorkDays = """["Mon","Tue","Wed","Thu","Fri"]""";

    private const string Meal = """{"type":"Meal","window":["13:00","16:00"],"expectedMinutes":60,"punchRequired":true,"computable":false}""";

    private static readonly LocalDate January = new(2027, 1, 4);

    private static readonly LocalDate Monday = new(2027, 1, 11);

    private static readonly DateTimeZone MexicoCity = Zone("America/Mexico_City");

    private static readonly DayRules Rules = new(IsoDayOfWeek.Monday, 1, Night, MixedThreshold);

    [Fact]
    public void RN_047_ten_hours_a_day_in_a_band_from_seven_exceed_article_61_each_day_and_article_59_in_2027()
    {
        var warnings = ScheduleWarnings.OfFlexible(Band("07:00", "10:00", daily: 600), [Limits(January)]);

        warnings.Select(static warning => (warning.Code, warning.Day)).ShouldBe(
        [
            (ScheduleWarnings.DailyMaxExceeded, "Mon"),
            (ScheduleWarnings.DailyMaxExceeded, "Tue"),
            (ScheduleWarnings.DailyMaxExceeded, "Wed"),
            (ScheduleWarnings.DailyMaxExceeded, "Thu"),
            (ScheduleWarnings.DailyMaxExceeded, "Fri"),
            (ScheduleWarnings.WeeklyMaxExceeded, null),
        ]);
        warnings[0].Message.ShouldBe("El lunes programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).");
        warnings[0].LegalBasis.ShouldBe("LFT 61");
        warnings[^1].Message.ShouldBe("50 h programadas exceden el máximo semanal de 46 h vigente en 2027.");
        warnings.ShouldAllBe(warning => warning.From == January);
    }

    [Fact]
    public void RN_047_a_weekly_target_that_asks_more_than_the_daily_maximum_on_average_warns_once_by_article_61()
    {
        // SUPUESTO 40: S_d = L_d never passes the daily maximum; 48 h in 5 days ask 9.6 h a day, which no week meets within 8 h a day.
        var warnings = ScheduleWarnings.OfFlexible(Band("07:00", "10:00", weekly: 2880), [Limits(January)]);

        warnings.Select(static warning => (warning.Code, warning.Day)).ShouldBe([(ScheduleWarnings.DailyMaxExceeded, null), (ScheduleWarnings.WeeklyMaxExceeded, null)]);
        warnings[0].Message.ShouldBe("El objetivo semanal de 48 h en 5 días pide en promedio 9.6 h al día y el máximo diario de una jornada diurna es de 8 h (art. 61).");
        warnings[1].Message.ShouldBe("48 h programadas exceden el máximo semanal de 46 h vigente en 2027.");

        ScheduleWarnings.OfFlexible(Band("07:00", "10:00", weekly: 2400), [Limits(January)])
            .ShouldBeEmpty("40 h in 5 days ask 8 h a day, the daily maximum");
    }

    [Fact]
    public void RN_047_a_flexible_template_of_seven_days_leaves_no_weekly_rest_day()
    {
        var warning = ScheduleWarnings.OfFlexible(
            Band("07:00", "10:00", daily: 360, days: """["Mon","Tue","Wed","Thu","Fri","Sat","Sun"]"""), [Limits(January)])
            .ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.NoWeeklyRestDay);
        warning.LegalBasis.ShouldBe("LFT 69");
        warning.Message.ShouldBe("La semana programa 7 días y deja sin el descanso semanal del art. 69.");
    }

    [Fact]
    public void RN_047_a_band_at_night_is_held_to_the_daily_maximum_of_a_night_workday()
    {
        // From 22:00, 7 h end at 05:00 and 7.5 h at 05:30: all inside the night window, a night workday (RN-045, SUPUESTO 10).
        ScheduleWarnings.OfFlexible(Band("22:00", "23:00", daily: 420), [Limits(January)]).ShouldBeEmpty();

        var warnings = ScheduleWarnings.OfFlexible(Band("22:00", "23:00", daily: 450), [Limits(January)]);

        warnings.Count.ShouldBe(5);
        warnings[0].Message.ShouldBe("El lunes programa 7.5 h y el máximo diario de una jornada nocturna es de 7 h (art. 61).");
    }

    [Fact]
    public void RN_047_eight_hours_in_a_band_with_no_break_have_no_warning_because_no_flexible_day_is_a_continuous_shift()
    {
        // SUPUESTO 41 (PA-F2-003-14): flex has no "continuous", so the rest of art. 63 is not evaluated, as for a day of a template that does not say so.
        ScheduleWarnings.OfFlexible(Band("07:00", "10:00", daily: 480), [Limits(January)]).ShouldBeEmpty();
    }

    [Fact]
    public void RN_047_the_weekly_maximum_of_each_period_applies_from_its_first_day()
    {
        var sixDays = Band("07:00", "10:00", daily: 480, days: """["Mon","Tue","Wed","Thu","Fri","Sat"]""");

        var warning = ScheduleWarnings.OfFlexible(sixDays, [Limits(new LocalDate(2026, 12, 7), weeklyHours: 48), Limits(new LocalDate(2027, 1, 1))])
            .ShouldHaveSingleItem();

        warning.Code.ShouldBe(ScheduleWarnings.WeeklyMaxExceeded);
        warning.From.ShouldBe(new LocalDate(2027, 1, 1));
        warning.Message.ShouldBe("48 h programadas exceden el máximo semanal de 46 h vigente en 2027.");
    }

    [Fact]
    public void The_figures_of_a_flexible_version_are_its_daily_target_its_week_and_the_type_from_the_start_of_its_band()
    {
        // SUPUESTO 37 to 39: T_d each day and T_d × days a week; with a weekly target, T_w and no S_d of its own (a legal value of the date).
        var daily = ScheduleFigures.Of(Band("07:00", "10:00", daily: 480), January, Limits(January));
        daily.ScheduledWorkdayType.ShouldBe(WorkdayType.Day);
        daily.WeeklyScheduledMinutes.ShouldBe(2_400);
        daily.DailyScheduledMinutes.Keys.Order().ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday]);
        daily.DailyScheduledMinutes.Values.ShouldAllBe(minutes => minutes == 480);

        var weekly = ScheduleFigures.Of(Band("07:00", "10:00", weekly: 2280), January, Limits(January));
        weekly.WeeklyScheduledMinutes.ShouldBe(2_280);
        weekly.DailyScheduledMinutes.ShouldBeEmpty();
        weekly.ScheduledWorkdayType.ShouldBe(WorkdayType.Day);

        // From 15:00, 8 h end at 23:00: 3 h of night, under the 3.5 h of the threshold, a mixed workday.
        ScheduleFigures.Of(Band("15:00", "16:00", daily: 480), January, Limits(January)).ScheduledWorkdayType.ShouldBe(WorkdayType.Mixed);
        ScheduleFigures.Of(Band("22:00", "23:00", daily: 420), January, Limits(January)).ScheduledWorkdayType.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void RN_043_a_day_worked_of_a_flexible_template_has_its_band_its_late_reference_its_target_and_its_latest_end()
    {
        var flexible = Band("07:00", "10:00", daily: 480, breaks: Meal);

        var monday = EffectiveDays.Resolve(Monday, MexicoCity, Schedule(), flexible, [], Rules, Limits(Monday));

        monday.Kind.ShouldBe(DayKind.Workday);
        monday.Scheduled.ShouldBeNull("a flexible day has no segments of its own");
        monday.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Day);
        var day = monday.Flexible.ShouldNotBeNull();
        day.Band.ShouldBe(new Interval(Instant.FromUtc(2027, 1, 11, 13, 0), Instant.FromUtc(2027, 1, 11, 16, 0)), "07:00 to 10:00 in Mexico City (UTC−6)");
        day.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 11, 16, 0), "LateRef = BandEnd without core hours");
        day.Scheduled.ShouldBe(Duration.FromMinutes(480));

        // From 07:00 the target ends at 16:00 with the hour of the meal that does not count (13:00 to 14:00); from 10:00, at 19:00 (SUPUESTO 43).
        day.Classified.ShouldBe(
        [
            new Interval(Instant.FromUtc(2027, 1, 11, 13, 0), Instant.FromUtc(2027, 1, 11, 19, 0)),
            new Interval(Instant.FromUtc(2027, 1, 11, 20, 0), Instant.FromUtc(2027, 1, 11, 22, 0)),
        ]);
        day.Deducted.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 19, 0), Instant.FromUtc(2027, 1, 11, 20, 0))]);
        day.LatestEnd.ShouldBe(Instant.FromUtc(2027, 1, 12, 1, 0));
    }

    [Fact]
    public void RN_041_the_days_of_a_flexible_template_are_free_rest_or_holidays_as_those_of_a_weekly_template()
    {
        var flexible = Band("07:00", "10:00", daily: 480);
        var newYear = new DayHoliday("National", "Statutory", "holiday.new_year", null);

        var saturday = EffectiveDays.Resolve(new LocalDate(2027, 1, 9), MexicoCity, Schedule(), flexible, [], Rules, Limits(January));
        saturday.Kind.ShouldBe(DayKind.NonWorkingDay);
        saturday.Flexible.ShouldBeNull();
        saturday.Classification.ShouldBeNull();

        EffectiveDays.Resolve(new LocalDate(2027, 1, 10), MexicoCity, Schedule(), flexible, [], Rules, Limits(January)).Kind.ShouldBe(DayKind.RestDay);

        var holiday = EffectiveDays.Resolve(new LocalDate(2027, 1, 1), MexicoCity, Schedule(), flexible, [newYear], Rules, Limits(January));
        holiday.Kind.ShouldBe(DayKind.Holiday);
        holiday.IsHoliday.ShouldBeTrue();
        holiday.Flexible.ShouldBeNull("a holiday without designation is not a programmed day");

        Should.Throw<ArgumentException>(() => EffectiveDays.Resolve(Monday, MexicoCity, Schedule(unscheduled: true), flexible, [], Rules, Limits(Monday)));
    }

    [Fact]
    public void RN_060_the_hours_of_a_flexible_day_start_expected_at_its_late_reference_and_have_no_ordinary_end()
    {
        // SUPUESTO 43: one span from the start of the band to the latest end; ExpectedStart = LateRef and no ExpectedEndOrdinary (RN-060).
        var flexible = Band("07:00", "10:00", daily: 480, breaks: Meal, core: ("10:00", "15:00"));
        var day = EffectiveDays.Resolve(Monday, MexicoCity, Schedule(), flexible, [], Rules, Limits(Monday));

        var hours = SchedulingQueries.Hours(day).ShouldNotBeNull();

        hours.Segments.ShouldBe([new Interval(Instant.FromUtc(2027, 1, 11, 13, 0), Instant.FromUtc(2027, 1, 12, 1, 0))]);
        hours.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 11, 16, 0));
        hours.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 1, 12, 1, 0));
        hours.ExpectedEndOrdinary.ShouldBeNull();
        hours.Scheduled.ShouldBe(Duration.FromMinutes(480));
        hours.Continuous.ShouldBeFalse();
        hours.Effective.ShouldBe(day.Flexible!.Classified);
        hours.DeductedBreaks.ShouldBe(day.Flexible.Deducted);
        hours.Breaks.ShouldHaveSingleItem().Window.ShouldBe(new Interval(Instant.FromUtc(2027, 1, 11, 19, 0), Instant.FromUtc(2027, 1, 11, 22, 0)));
        var own = hours.Flexible.ShouldNotBeNull();
        own.Band.ShouldBe(day.Flexible.Band);
        own.LateRef.ShouldBe(Instant.FromUtc(2027, 1, 11, 16, 0));

        var fixedDay = EffectiveDays.Resolve(Monday, MexicoCity, Schedule(), Definition("""{"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}]}}}"""), [], Rules);
        var fixedHours = SchedulingQueries.Hours(fixedDay).ShouldNotBeNull();
        fixedHours.Flexible.ShouldBeNull();
        fixedHours.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 1, 11, 15, 0));
        fixedHours.ExpectedEndOrdinary.ShouldBe(fixedHours.ExpectedEnd);

        SchedulingQueries.Hours(EffectiveDays.Resolve(new LocalDate(2027, 1, 9), MexicoCity, Schedule(), flexible, [], Rules, Limits(January))).ShouldBeNull();
    }

    /// <summary>A flexible schedule with a band, a daily or a weekly target and its days (Monday to Friday unless given).</summary>
    private static FlexibleSchedule Band(
        string start, string end, int? daily = null, int? weekly = null, string days = WorkDays, string breaks = "", (string Start, string End)? core = null)
    {
        var target = daily is { } minutes ? $"\"targetDailyMinutes\":{minutes}" : $"\"targetWeeklyMinutes\":{weekly}";
        var hours = core is { } span ? $"\"coreStart\":\"{span.Start}\",\"coreEnd\":\"{span.End}\"," : string.Empty;
        return Flex($$"""{"bandStart":"{{start}}","bandEnd":"{{end}}",{{hours}}{{target}},"days":{{days}},"breaks":[{{breaks}}]}""");
    }

    /// <summary>The values of the seed in force from <paramref name="from"/>, with the weekly maximum of its year.</summary>
    private static ScheduleLimits Limits(LocalDate from, int weeklyHours = 46) => new(
        from, Night, MixedThreshold, Duration.FromHours(8), Duration.FromHours(7), Duration.FromMinutes(450), Duration.FromHours(weeklyHours), 30, 1);

    private static DaySchedule Schedule(bool unscheduled = false) => new(
        Guid.Parse("80000000-0000-7000-8000-000000000001"),
        ScheduleAssignmentTarget.WorkSite,
        Guid.Parse("30000000-0000-7000-8000-000000000001"),
        false,
        Guid.Parse("90000000-0000-7000-8000-000000000001"),
        Guid.Parse("90000000-0000-7000-8000-000000000002"),
        1,
        unscheduled,
        unscheduled ? "Unscheduled" : "Flexible");
}
