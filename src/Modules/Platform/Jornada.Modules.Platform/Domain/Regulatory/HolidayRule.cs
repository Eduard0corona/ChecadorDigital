using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// The rule of a day of mandatory rest of art. 74 (RN-048), stored as the value of its <c>holiday.*</c> parameter (01 §5.4): the dates are data, never
/// constants (AI-01 §4, invariant 7). <c>Fixed</c> (<c>{"rule":"Fixed","month":1,"day":1}</c>), <c>NthWeekday</c> (<c>{"rule":"NthWeekday","month":2,
/// "weekday":"Monday","n":1}</c>), <c>Sexennial</c> (<c>{"rule":"Sexennial","month":10,"day":1,"fromYear":2024}</c>: the years ≡ <c>fromYear</c> mod 6)
/// and <c>Election</c> (<c>{"rule":"Election"}</c>: the dates are the ones the platform publishes, not computed).
/// </summary>
internal abstract record HolidayRule
{
    /// <summary>The date of the holiday in <paramref name="year"/>, or null when the rule gives none that year (a sexennial out of its years, an election).</summary>
    public abstract LocalDate? DateIn(int year);

    /// <summary>Reads a rule from the value of its parameter.</summary>
    /// <exception cref="FormatException">The value is not one of the rules of RN-048.</exception>
    public static HolidayRule Parse(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("rule", out var rule))
        {
            throw new FormatException("A holiday rule is an object with a \"rule\" (RN-048).");
        }

        return rule.GetString() switch
        {
            "Fixed" => new FixedHolidayRule(Number(value, "month"), Number(value, "day")),
            "NthWeekday" => new NthWeekdayHolidayRule(Number(value, "month"), Weekday(value), Number(value, "n")),
            "Sexennial" => new SexennialHolidayRule(Number(value, "month"), Number(value, "day"), Number(value, "fromYear")),
            "Election" => new ElectionHolidayRule(),
            var other => throw new FormatException($"Unknown holiday rule '{other}' (RN-048: Fixed, NthWeekday, Sexennial, Election)."),
        };
    }

    private static int Number(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.TryGetInt32(out var number)
            ? number
            : throw new FormatException($"The holiday rule needs the integer \"{name}\".");

    private static IsoDayOfWeek Weekday(JsonElement value) =>
        value.TryGetProperty("weekday", out var property) && Enum.TryParse<IsoDayOfWeek>(property.GetString(), ignoreCase: false, out var day) && day != IsoDayOfWeek.None
            ? day
            : throw new FormatException("The holiday rule NthWeekday needs a \"weekday\" (Monday…Sunday).");
}

/// <summary>The same day every year (1-ene, 1-may, 16-sep, 25-dic).</summary>
internal sealed record FixedHolidayRule(int Month, int Day) : HolidayRule
{
    /// <inheritdoc />
    public override LocalDate? DateIn(int year) => new LocalDate(year, Month, Day);
}

/// <summary>The n-th weekday of a month (the first Monday of February, the third Monday of March and of November).</summary>
internal sealed record NthWeekdayHolidayRule(int Month, IsoDayOfWeek Weekday, int N) : HolidayRule
{
    /// <inheritdoc />
    public override LocalDate? DateIn(int year)
    {
        var first = new LocalDate(year, Month, 1);
        var offset = ((int)Weekday - (int)first.DayOfWeek + 7) % 7;
        return first.PlusDays(offset + (7 * (N - 1)));
    }
}

/// <summary>A day every six years (1-oct, transmission of the federal Executive: 2024, 2030…).</summary>
internal sealed record SexennialHolidayRule(int Month, int Day, int FromYear) : HolidayRule
{
    /// <inheritdoc />
    public override LocalDate? DateIn(int year) =>
        year >= FromYear && (year - FromYear) % 6 == 0 ? new LocalDate(year, Month, Day) : null;
}

/// <summary>An election day: its dates (federal, or local by state) are published by the platform, not computed (01 §5.4).</summary>
internal sealed record ElectionHolidayRule : HolidayRule
{
    /// <inheritdoc />
    public override LocalDate? DateIn(int year) => null;
}
