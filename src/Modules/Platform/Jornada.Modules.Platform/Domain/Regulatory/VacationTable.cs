using System.Globalization;
using System.Text.Json;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// The days of vacation by year of seniority (art. 76 LFT; 01 §5.2 <c>vacation_days_by_seniority</c>): contiguous ranges from the first year
/// (<c>"1":12</c>, <c>"6-10":22</c>…) and, after the last one, <c>thereafter</c> adds <c>addDays</c> for each <c>everyYears</c> started
/// (<c>{"everyYears":5,"addDays":2}</c>: 34 days from year 36 to 40). Without <c>thereafter</c> the last value stays.
/// </summary>
internal sealed class VacationTable
{
    /// <summary>The years compared by RN-221: beyond any real seniority.</summary>
    public const int ComparedYears = 100;

    private const string Thereafter = "thereafter";

    private readonly IReadOnlyList<(int From, int To, int Days)> _ranges;

    private readonly (int EveryYears, int AddDays)? _thereafter;

    private VacationTable(IReadOnlyList<(int From, int To, int Days)> ranges, (int EveryYears, int AddDays)? thereafter)
    {
        _ranges = ranges;
        _thereafter = thereafter;
    }

    /// <summary>The table of <paramref name="json"/>, or null with the reason it is not one.</summary>
    public static VacationTable? TryParse(JsonElement json, out string? problem)
    {
        problem = null;
        if (json.ValueKind != JsonValueKind.Object)
        {
            problem = "La tabla de vacaciones es un objeto de años a días (\"1\":12, \"6-10\":22…).";
            return null;
        }

        List<(int From, int To, int Days)> ranges = [];
        (int EveryYears, int AddDays)? thereafter = null;
        foreach (var property in json.EnumerateObject())
        {
            if (property.Name == Thereafter)
            {
                if (property.Value.ValueKind != JsonValueKind.Object
                    || !property.Value.TryGetProperty("everyYears", out var every) || !RegulatoryShapes.TryInt(every, out var everyYears) || everyYears < 1
                    || !property.Value.TryGetProperty("addDays", out var add) || !RegulatoryShapes.TryInt(add, out var addDays) || addDays < 0
                    || property.Value.EnumerateObject().Count() != 2)
                {
                    problem = "thereafter lleva everyYears (≥ 1) y addDays (≥ 0).";
                    return null;
                }

                thereafter = (everyYears, addDays);
                continue;
            }

            if (Years(property.Name) is not { } years || !RegulatoryShapes.TryInt(property.Value, out var days) || days < 0)
            {
                problem = "Cada renglón es un año o un rango de años (\"6-10\") con un número entero de días.";
                return null;
            }

            ranges.Add((years.From, years.To, days));
        }

        ranges.Sort(static (left, right) => left.From.CompareTo(right.From));
        var expected = 1;
        foreach (var range in ranges)
        {
            if (range.From != expected)
            {
                problem = $"Los años de la tabla van seguidos desde el primero; falta o se repite el año {expected}.";
                return null;
            }

            expected = range.To + 1;
        }

        if (ranges.Count == 0)
        {
            problem = "La tabla de vacaciones necesita al menos el primer año.";
            return null;
        }

        return new VacationTable(ranges, thereafter);
    }

    /// <summary>The days of the year <paramref name="year"/> of seniority (1 or more).</summary>
    public int DaysFor(int year)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 1);
        foreach (var range in _ranges)
        {
            if (year <= range.To)
            {
                return range.Days;
            }
        }

        var last = _ranges[^1];
        if (_thereafter is not { } growth)
        {
            return last.Days;
        }

        var started = ((year - last.To) + growth.EveryYears - 1) / growth.EveryYears;
        return last.Days + (started * growth.AddDays);
    }

    private static (int From, int To)? Years(string name)
    {
        var parts = name.Split('-');
        if (parts.Length is < 1 or > 2 || parts.Any(static part => part.Length is 0 or > 3 || !part.All(char.IsAsciiDigit)))
        {
            return null;
        }

        var from = int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture);
        var to = parts.Length == 2 ? int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture) : from;
        return from >= 1 && to >= from ? (from, to) : null;
    }
}
