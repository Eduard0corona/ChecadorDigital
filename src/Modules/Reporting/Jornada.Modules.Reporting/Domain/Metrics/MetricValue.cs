namespace Jornada.Modules.Reporting.Domain.Metrics;

/// <summary>The version of the definitions of the metrics (04 §1.1, §2.8): a change of a formula is <c>met/v2</c>, never a change of this one.</summary>
internal static class MetricVersion
{
    /// <summary>The version every metric of this folder calculates, which a report declares in its header (04 §1.9).</summary>
    public const string Current = "met/v1";
}

/// <summary>
/// The value of a metric (04 §1.2–1.4, G10): a count, a sum or a rate, with how many of the worker-days it counts are provisional (<c>n_prov</c>) and
/// disputed (<c>n_disp</c>). A rate is the quotient of the sums of the period, never an average of daily rates (04 §1.2), so it keeps its numerator and
/// its denominator: the rate of several units is the quotient of their sums.
/// </summary>
/// <remarks>
/// <see cref="IsAvailable"/> false means the metric has no source yet, or some row it needs lacks the column (S2): the UI hides it, never shows 0. An
/// available rate over an empty base has a null <see cref="Value"/> ("—"). Nothing is rounded here: rounding is presentation.
/// </remarks>
internal readonly record struct MetricValue
{
    private MetricValue(bool isAvailable, decimal? value, long? numerator, long? denominator, int provisional, int disputed)
    {
        IsAvailable = isAvailable;
        Value = value;
        Numerator = numerator;
        Denominator = denominator;
        Provisional = provisional;
        Disputed = disputed;
    }

    /// <summary>A metric without its source (S2): no value, no counts.</summary>
    public static MetricValue Unavailable { get; }

    /// <summary>Whether the metric has its source and every row it needs has its columns.</summary>
    public bool IsAvailable { get; }

    /// <summary>The value: a count, hours, or a fraction from 0 to 1 for a rate; null when unavailable or for a rate over an empty base.</summary>
    public decimal? Value { get; }

    /// <summary>For a rate, its numerator; for a count or a sum, the amount in its base unit (days, people, punches or minutes).</summary>
    public long? Numerator { get; }

    /// <summary>For a rate, its denominator; null for a count or a sum.</summary>
    public long? Denominator { get; }

    /// <summary><c>n_prov</c> (04 §1.3): how many of the worker-days counted are provisional ("incluye N provisionales").</summary>
    public int Provisional { get; }

    /// <summary><c>n_disp</c> (04 §1.4): how many of the worker-days counted are disputed.</summary>
    public int Disputed { get; }

    /// <summary>A count of days, people or punches.</summary>
    public static MetricValue Count(long count, int provisional = 0, int disputed = 0)
    {
        Check(count, provisional, disputed);
        return new MetricValue(true, count, count, null, provisional, disputed);
    }

    /// <summary>A sum of minutes, shown in hours (MET-017, MET-018: <c>Σ minutes / 60</c>).</summary>
    public static MetricValue Hours(long minutes, int provisional = 0, int disputed = 0)
    {
        Check(minutes, provisional, disputed);
        return new MetricValue(true, minutes / 60m, minutes, null, provisional, disputed);
    }

    /// <summary>A rate: <paramref name="numerator"/> / <paramref name="denominator"/>; its value is null when the denominator is 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A part is negative, or the numerator is larger than the denominator.</exception>
    public static MetricValue Rate(long numerator, long denominator, int provisional = 0, int disputed = 0)
    {
        Check(numerator, provisional, disputed);
        ArgumentOutOfRangeException.ThrowIfLessThan(denominator, numerator);
        return new MetricValue(true, denominator == 0 ? null : (decimal)numerator / denominator, numerator, denominator, provisional, disputed);
    }

    /// <summary>
    /// A ratio that is not a fraction (MET-018 <c>HT_porDía</c>): <paramref name="numerator"/> / <paramref name="denominator"/> / <paramref name="divisor"/>;
    /// its value is null when the denominator is 0.
    /// </summary>
    public static MetricValue Ratio(long numerator, long denominator, int divisor, int provisional = 0, int disputed = 0)
    {
        Check(numerator, provisional, disputed);
        ArgumentOutOfRangeException.ThrowIfNegative(denominator);
        ArgumentOutOfRangeException.ThrowIfLessThan(divisor, 1);
        decimal? value = denominator == 0 ? null : (decimal)numerator / denominator / divisor;
        return new MetricValue(true, value, numerator, denominator, provisional, disputed);
    }

    private static void Check(long amount, int provisional, int disputed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        ArgumentOutOfRangeException.ThrowIfNegative(provisional);
        ArgumentOutOfRangeException.ThrowIfNegative(disputed);
    }
}
