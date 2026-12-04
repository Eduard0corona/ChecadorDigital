using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>The kinds of day of a schedule without holidays (RN-041): the designated weekly rest and the other free days.</summary>
public sealed class DayKindTests
{
    private static readonly string[] AllDays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    private const string Weekdays = """
        {"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}]},"Tue":{"segments":[{"start":"09:00","end":"18:00"}]},
        "Wed":{"segments":[{"start":"09:00","end":"18:00"}]},"Thu":{"segments":[{"start":"09:00","end":"18:00"}]},"Fri":{"segments":[{"start":"09:00","end":"18:00"}]}}}
        """;

    [Fact]
    public void RN_041_in_a_5x2_Sunday_is_the_weekly_rest_and_Saturday_a_free_day_that_is_not_rest()
    {
        var definition = Fixtures.Definition(Weekdays);
        definition.KindOf(IsoDayOfWeek.Sunday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.RestDay);
        definition.KindOf(IsoDayOfWeek.Saturday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.NonWorkingDay);
        definition.KindOf(IsoDayOfWeek.Friday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.Workday);
        definition.RestDays(IsoDayOfWeek.Monday, 2).ShouldBe([IsoDayOfWeek.Sunday, IsoDayOfWeek.Saturday]);
    }

    [Fact]
    public void Without_a_free_Sunday_the_rest_is_the_first_free_day_of_the_week_and_a_week_without_free_days_has_none()
    {
        var sundayWorked = Fixtures.Definition("""
            {"days":{"Sun":{"segments":[{"start":"09:00","end":"17:00"}]},"Mon":{"segments":[{"start":"09:00","end":"17:00"}]},
            "Tue":{"segments":[{"start":"09:00","end":"17:00"}]},"Thu":{"segments":[{"start":"09:00","end":"17:00"}]},"Sat":{"segments":[{"start":"09:00","end":"17:00"}]}}}
            """);
        sundayWorked.RestDays(IsoDayOfWeek.Monday, 1).ShouldBe([IsoDayOfWeek.Wednesday]);
        sundayWorked.KindOf(IsoDayOfWeek.Friday, IsoDayOfWeek.Monday, 1).ShouldBe(DayKind.NonWorkingDay);
        sundayWorked.RestDays(IsoDayOfWeek.Thursday, 1).ShouldBe([IsoDayOfWeek.Friday]);

        var days = AllDays.Select(static day => "\"" + day + "\":{\"segments\":[{\"start\":\"09:00\",\"end\":\"13:00\"}]}");
        var everyDay = Fixtures.Definition("{\"days\":{" + string.Join(',', days) + "}}");
        everyDay.RestDays(IsoDayOfWeek.Monday, 1).ShouldBeEmpty();
    }

    [Fact]
    public void A_week_that_starts_on_another_day_or_no_rest_day_at_all_is_refused()
    {
        var definition = Fixtures.Definition(Weekdays);
        Should.Throw<ArgumentOutOfRangeException>(() => definition.RestDays(IsoDayOfWeek.None, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => definition.RestDays(IsoDayOfWeek.Monday, 0));
    }
}
