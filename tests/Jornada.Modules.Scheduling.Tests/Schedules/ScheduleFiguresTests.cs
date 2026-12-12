using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>
/// What a template version stores from its definition (06 ENT-WorkScheduleVersion): S_d of each day (RN-040), the weekly minutes and the most
/// restrictive type of its days (RN-045) with the legal parameters it is given, never constants.
/// </summary>
public sealed class ScheduleFiguresTests
{
    private static readonly LocalDate January = new(2027, 1, 4);

    private static readonly string[] WorkDays = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static readonly string[] SixDays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    private const string Meal = """{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}""";

    [Fact]
    public void RF_TUR_001_CA1_monday_to_friday_from_nine_to_six_with_an_hour_for_the_meal_schedules_eight_hours_a_day_and_forty_a_week()
    {
        var figures = ScheduleFigures.Of(Weekdays("09:00", "18:00", Meal), January, Fixtures.Night, Fixtures.MixedThreshold);

        figures.DailyScheduledMinutes.Keys.Order().ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday]);
        figures.DailyScheduledMinutes.Values.ShouldAllBe(minutes => minutes == 480);
        figures.WeeklyScheduledMinutes.ShouldBe(2_400);
        figures.ScheduledWorkdayType.ShouldBe(WorkdayType.Day);
    }

    [Theory]
    [InlineData("06:00", "14:00", WorkdayType.Day)]
    [InlineData("15:00", "22:30", WorkdayType.Mixed)]
    [InlineData("18:00", "01:00", WorkdayType.Night)]
    [InlineData("22:00", "05:00", WorkdayType.Night)]
    public void RF_TUR_005_the_type_of_a_version_is_the_one_of_RN_045_for_its_hours(string start, string end, WorkdayType expected)
    {
        ScheduleFigures.Of(Weekdays(start, end), January, Fixtures.Night, Fixtures.MixedThreshold).ScheduledWorkdayType.ShouldBe(expected);
    }

    [Fact]
    public void A_version_takes_the_most_restrictive_type_of_its_days()
    {
        var day = """{"segments":[{"start":"08:00","end":"16:00"}]}""";
        var mixed = """{"segments":[{"start":"15:00","end":"22:30"}]}""";
        var night = """{"segments":[{"start":"22:00","end":"05:00"}]}""";

        Of("""{"days":{"Mon":""" + day + ""","Tue":""" + day + "}}").ScheduledWorkdayType.ShouldBe(WorkdayType.Day);
        Of("""{"days":{"Mon":""" + day + ""","Tue":""" + mixed + "}}").ScheduledWorkdayType.ShouldBe(WorkdayType.Mixed);
        Of("""{"days":{"Mon":""" + mixed + ""","Tue":""" + night + ""","Wed":""" + day + "}}").ScheduledWorkdayType.ShouldBe(WorkdayType.Night);

        static VersionFigures Of(string json) => ScheduleFigures.Of(Fixtures.Definition(json), January, Fixtures.Night, Fixtures.MixedThreshold);
    }

    [Fact]
    public void The_type_follows_the_parameters_it_is_given_not_constants()
    {
        // With the night from 22:00 instead of 20:00, 18:00 to 01:00 has 3 night hours (less than 3.5): mixed, not night.
        var lateNight = new NightWindow(new LocalTime(22, 0), new LocalTime(6, 0));
        ScheduleFigures.Of(Weekdays("18:00", "01:00"), January, lateNight, Fixtures.MixedThreshold).ScheduledWorkdayType.ShouldBe(WorkdayType.Mixed);

        // With a threshold of 2 hours, 15:00 to 22:30 (2.5 night hours) is night.
        ScheduleFigures.Of(Weekdays("15:00", "22:30"), January, Fixtures.Night, Duration.FromHours(2)).ScheduledWorkdayType.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void A_template_has_no_zone_so_a_week_with_a_change_of_hour_gives_the_same_figures()
    {
        // 14 March 2027 changes the hour in Ciudad Juárez at 02:00 (RN-003): the Saturday from 22:00 to 06:00 crosses it, and in that zone it would be 420.
        // The template reads its hours in wall-clock time; the day of a worker is RN-040's.
        var definition = Fixtures.Definition("{\"days\":{" + string.Join(',', SixDays.Select(static day => $$"""
            "{{day}}":{"segments":[{"start":"22:00","end":"06:00"}]}
            """)) + "}}");
        var march = ScheduleFigures.Of(definition, new LocalDate(2027, 3, 8), Fixtures.Night, Fixtures.MixedThreshold);
        var january = ScheduleFigures.Of(definition, January, Fixtures.Night, Fixtures.MixedThreshold);

        march.DailyScheduledMinutes.Keys.ShouldContain(IsoDayOfWeek.Saturday);
        march.DailyScheduledMinutes.Values.ShouldAllBe(minutes => minutes == 480);
        march.WeeklyScheduledMinutes.ShouldBe(january.WeeklyScheduledMinutes);
        march.ScheduledWorkdayType.ShouldBe(january.ScheduledWorkdayType);
    }

    [Fact]
    public void A_template_without_hours_schedules_nothing_and_is_a_day_type()
    {
        var figures = ScheduleFigures.Of(ScheduleFigures.Unscheduled, January, Fixtures.Night, Fixtures.MixedThreshold);

        figures.DailyScheduledMinutes.ShouldBeEmpty();
        figures.WeeklyScheduledMinutes.ShouldBe(0);
        figures.ScheduledWorkdayType.ShouldBe(WorkdayType.Day);
    }

    [Fact]
    public void A_computable_break_stays_in_the_day_and_one_that_does_not_count_leaves_it()
    {
        var rest = """{"type":"Rest","window":["11:00","11:30"],"expectedMinutes":30,"punchRequired":false,"computable":true}""";

        ScheduleFigures.DailyMinutes(Weekdays("09:00", "18:00", rest), January)[IsoDayOfWeek.Monday].ShouldBe(540);
        ScheduleFigures.DailyMinutes(Weekdays("09:00", "18:00", Meal + "," + rest), January)[IsoDayOfWeek.Monday].ShouldBe(480);
    }

    [Fact]
    public void A_fixed_template_has_the_same_hours_every_day_worked()
    {
        ScheduleFigures.SameEveryDay(Weekdays("09:00", "18:00", Meal)).ShouldBeTrue();
        ScheduleFigures.SameEveryDay(Fixtures.Definition("""{"days":{"Sat":{"segments":[{"start":"09:00","end":"13:00"}]}}}""")).ShouldBeTrue();
        ScheduleFigures.SameEveryDay(ScheduleFigures.Unscheduled).ShouldBeTrue();

        var monday = """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[""" + Meal + "]}";
        var noBreak = """{"segments":[{"start":"09:00","end":"18:00"}]}""";
        var continuous = """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[""" + Meal + "],\"continuous\":true}";
        var shorter = """{"segments":[{"start":"09:00","end":"14:00"}]}""";
        ScheduleFigures.SameEveryDay(Fixtures.Definition("""{"days":{"Mon":""" + monday + ""","Tue":""" + noBreak + "}}")).ShouldBeFalse("a break differs");
        ScheduleFigures.SameEveryDay(Fixtures.Definition("""{"days":{"Mon":""" + monday + ""","Tue":""" + continuous + "}}")).ShouldBeFalse("the continuity differs");
        ScheduleFigures.SameEveryDay(Fixtures.Definition("""{"days":{"Mon":""" + noBreak + ""","Tue":""" + shorter + "}}")).ShouldBeFalse("a segment differs");
    }

    /// <summary>Monday to Friday with one segment and the given breaks.</summary>
    private static ScheduleDefinition Weekdays(string start, string end, string breaks = "")
    {
        var day = "{\"segments\":[{\"start\":\"" + start + "\",\"end\":\"" + end + "\"}],\"breaks\":[" + breaks + "]}";
        return Fixtures.Definition("{\"days\":{" + string.Join(",", WorkDays.Select(name => "\"" + name + "\":" + day)) + "}}");
    }
}
