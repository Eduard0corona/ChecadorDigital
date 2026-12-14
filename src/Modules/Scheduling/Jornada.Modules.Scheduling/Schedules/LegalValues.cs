using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Domain;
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

    /// <summary>A yes or a no (<c>true</c> or <c>false</c>, as <c>minors_overtime_allowed</c> in <c>LFT-2026-05</c>).</summary>
    /// <exception cref="InvalidOperationException">The value is not <c>true</c> or <c>false</c>.</exception>
    public static bool Flag(LegalParameterValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new InvalidOperationException($"The legal parameter {value.Key} is not true or false: the catalogue is wrong."),
        };
    }

    /// <summary>The keys of the catalogue that the rules of minors read besides those of a schedule (<see cref="MinorLimits"/>; RN-046, RN-051).</summary>
    public static IReadOnlyList<string> MinorKeys { get; } =
    [
        LegalParameterKeys.WeekStartDay, LegalParameterKeys.MinorsOvertimeAllowed, LegalParameterKeys.MinorsSundayHolidayWorkAllowed,
        LegalParameterKeys.MinorsUnder16DailyMaxHours, LegalParameterKeys.MinorsUnder16MaxPeriodHours, LegalParameterKeys.MinorsUnder16MinRestHours,
    ];

    /// <summary>
    /// The values of the rules of minors in force from the first day of <paramref name="schedule"/>, read from <paramref name="values"/>, the version in
    /// force that day of each key of <see cref="MinorKeys"/> (AI-01 §4, invariant 7: never constants).
    /// </summary>
    /// <param name="schedule">The values of a schedule in force from the same day.</param>
    /// <param name="values">The versions in force, by key.</param>
    /// <exception cref="ArgumentException">A key of <see cref="MinorKeys"/> is not given.</exception>
    /// <exception cref="InvalidOperationException">A value is not of its kind.</exception>
    public static MinorLimits Minors(ScheduleLimits schedule, IReadOnlyDictionary<string, LegalParameterValue> values)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(values);
        LegalParameterValue Get(string key) =>
            values.TryGetValue(key, out var value) ? value : throw new ArgumentException($"The legal parameter {key} is not given.", nameof(values));

        return new MinorLimits(
            schedule,
            DayOfWeek(Get(LegalParameterKeys.WeekStartDay)),
            Flag(Get(LegalParameterKeys.MinorsOvertimeAllowed)),
            Flag(Get(LegalParameterKeys.MinorsSundayHolidayWorkAllowed)),
            Hours(Get(LegalParameterKeys.MinorsUnder16DailyMaxHours)),
            Hours(Get(LegalParameterKeys.MinorsUnder16MaxPeriodHours)),
            Hours(Get(LegalParameterKeys.MinorsUnder16MinRestHours)));
    }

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
