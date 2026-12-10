using Jornada.Modules.Reporting.Domain.Metrics;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>The value of a metric: counts, hours and rates with their parts (04 §1.2–1.4), and the metric without its source (S2).</summary>
public sealed class MetricValueTests
{
    [Fact]
    public void A_metric_without_its_source_has_no_value_and_is_not_a_zero()
    {
        var none = MetricValue.Unavailable;

        none.IsAvailable.ShouldBeFalse();
        none.Value.ShouldBeNull();
        none.Numerator.ShouldBeNull();
        none.ShouldBe(default(MetricValue));
        none.ShouldNotBe(MetricValue.Count(0));
    }

    [Fact]
    public void A_rate_keeps_its_parts_and_over_an_empty_base_it_is_available_without_a_value()
    {
        var rate = MetricValue.Rate(3, 4, provisional: 1, disputed: 2);

        rate.Value.ShouldBe(0.75m);
        rate.Numerator.ShouldBe(3);
        rate.Denominator.ShouldBe(4);
        rate.Provisional.ShouldBe(1);
        rate.Disputed.ShouldBe(2);
        MetricValue.Rate(0, 0).IsAvailable.ShouldBeTrue();
        MetricValue.Rate(0, 0).Value.ShouldBeNull();
    }

    [Fact]
    public void Hours_are_the_minutes_over_60_without_rounding()
    {
        MetricValue.Hours(61).Value.ShouldBe(61m / 60m);
        MetricValue.Hours(61).Numerator.ShouldBe(61);
        MetricValue.Hours(61).Denominator.ShouldBeNull();
    }

    [Fact]
    public void A_rate_above_1_or_a_negative_part_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => MetricValue.Rate(5, 4));
        Should.Throw<ArgumentOutOfRangeException>(() => MetricValue.Count(-1));
        Should.Throw<ArgumentOutOfRangeException>(() => MetricValue.Count(1, provisional: -1));
        Should.Throw<ArgumentOutOfRangeException>(() => MetricValue.Ratio(1, -1, 60));
        Should.Throw<ArgumentOutOfRangeException>(() => MetricValue.Ratio(1, 1, 0));
    }
}
