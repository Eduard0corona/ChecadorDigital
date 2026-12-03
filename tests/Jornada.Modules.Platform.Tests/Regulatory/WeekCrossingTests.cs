using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>RN-006: a weekly parameter whose value changes inside the week (CP-17).</summary>
public sealed class WeekCrossingTests
{
    // CP-17: the week of 27-dic-2027 to 2-ene-2028, five days at 46 h and two at 44 h.
    private static readonly decimal?[] Cp17 = [46m, 46m, 46m, 46m, 46m, 44m, 44m];

    [Theory]
    [Trait("TST", "TST-017")]
    [InlineData(WeekCrossingRule.MostFavorable, 2_640)]
    [InlineData(WeekCrossingRule.WeekStart, 2_760)]
    [InlineData(WeekCrossingRule.Prorate, 2_725)]
    public void CP_17_the_three_rules_of_the_week_that_crosses_2027_to_2028(WeekCrossingRule rule, long minutes)
    {
        WeekCrossing.Minutes(Cp17, rule, ImprovementDirection.Lower).ShouldBe(minutes);
    }

    [Fact]
    public void A_week_without_a_change_is_the_same_under_every_rule()
    {
        decimal?[] week = [48m, 48m, 48m, 48m, 48m, 48m, 48m];

        foreach (var rule in Enum.GetValues<WeekCrossingRule>())
        {
            WeekCrossing.Minutes(week, rule, ImprovementDirection.Lower).ShouldBe(2_880);
        }
    }

    [Fact]
    public void Most_favorable_follows_the_direction_of_the_parameter()
    {
        decimal?[] week = [1m, 1m, 1m, 2m, 2m, 2m, 2m];

        WeekCrossing.Minutes(week, WeekCrossingRule.MostFavorable, ImprovementDirection.Lower).ShouldBe(60);
        WeekCrossing.Minutes(week, WeekCrossingRule.MostFavorable, ImprovementDirection.Higher).ShouldBe(120);
        Should.Throw<InvalidOperationException>(() => WeekCrossing.Minutes(week, WeekCrossingRule.MostFavorable, ImprovementDirection.None));
    }

    [Fact]
    public void A_day_without_a_cap_is_the_highest_value()
    {
        // overtime_triple_weekly_cap_hours: null (no cap) until 2026-04-30, 4 from Friday 2026-05-01.
        decimal?[] week = [null, null, null, null, 4m, 4m, 4m];

        WeekCrossing.Minutes(week, WeekCrossingRule.MostFavorable, ImprovementDirection.Lower).ShouldBe(240);
        WeekCrossing.Minutes(week, WeekCrossingRule.MostFavorable, ImprovementDirection.Higher).ShouldBeNull();
        WeekCrossing.Minutes(week, WeekCrossingRule.WeekStart, ImprovementDirection.Lower).ShouldBeNull();
        WeekCrossing.Minutes(week, WeekCrossingRule.Prorate, ImprovementDirection.Lower).ShouldBeNull();
        WeekCrossing.Minutes([null, null, null, null, null, null, null], WeekCrossingRule.MostFavorable, ImprovementDirection.Lower).ShouldBeNull();
    }

    [Fact]
    public void A_week_has_seven_days()
    {
        Should.Throw<ArgumentException>(() => WeekCrossing.Minutes([46m, 46m], WeekCrossingRule.WeekStart, ImprovementDirection.Lower));
    }
}
