using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using NodaTime;

namespace Jornada.Modules.Scheduling.Schedules;

/// <summary>The values of the catalogue as the schedules read them (AI-01 §4, invariant 7): a wrong type is a wrong catalogue, never a default.</summary>
internal static class LegalValues
{
    /// <summary>A number.</summary>
    /// <exception cref="InvalidOperationException">The value is not a number.</exception>
    public static decimal Number(LegalParameterValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.AsDecimal() ?? throw new InvalidOperationException($"The legal parameter {value.Key} is not a number: the catalogue is wrong.");
    }

    /// <summary>A number of hours, as a duration to the second.</summary>
    public static Duration Hours(LegalParameterValue value) => Duration.FromSeconds((long)decimal.Round(Number(value) * 3_600m));

    /// <summary>A day of the week by its English name (<c>"Monday"</c>, the value of <c>week_start_day</c> in <c>LFT-2026-05</c>).</summary>
    /// <exception cref="InvalidOperationException">The value is not the name of a day.</exception>
    public static IsoDayOfWeek DayOfWeek(LegalParameterValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var name = value.Value.ValueKind == JsonValueKind.String ? value.Value.GetString() : null;
        return name switch
        {
            "Monday" => IsoDayOfWeek.Monday,
            "Tuesday" => IsoDayOfWeek.Tuesday,
            "Wednesday" => IsoDayOfWeek.Wednesday,
            "Thursday" => IsoDayOfWeek.Thursday,
            "Friday" => IsoDayOfWeek.Friday,
            "Saturday" => IsoDayOfWeek.Saturday,
            "Sunday" => IsoDayOfWeek.Sunday,
            _ => throw new InvalidOperationException($"The legal parameter {value.Key} is not the name of a day of the week: the catalogue is wrong."),
        };
    }
}
