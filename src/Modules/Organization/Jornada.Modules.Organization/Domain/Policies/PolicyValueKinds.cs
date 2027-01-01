using System.Text.Json;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Organization.Domain.Policies;

/// <summary>
/// The kind of value a key of a policy takes, and how a value of it is checked before it is saved. A check never repeats the value in its message (the
/// rule of <c>IValidator</c>): it says what the key takes.
/// </summary>
internal abstract record PolicyValueKind
{
    /// <summary>Why <paramref name="value"/> is not a value of this kind, or null when it is.</summary>
    public abstract string? Check(JsonElement value);
}

/// <summary>A whole number in a range, optionally null ("sin política", as <c>grace_in_minutes</c>).</summary>
/// <param name="Unit">What it counts, for the message ("minutos").</param>
/// <param name="Min">The least value.</param>
/// <param name="Max">The greatest value: the limit of 03 when it has one (<c>offline_max_window_hours</c> ≤ 168, D25), else a bound of its unit.</param>
/// <param name="Nullable">Whether null is a value.</param>
internal sealed record WholeNumberKind(string Unit, int Min, int Max, bool Nullable = false) : PolicyValueKind
{
    public override string? Check(JsonElement value)
    {
        if (Nullable && value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= Min && number <= Max
            ? null
            : $"Lleva un número entero de {Unit} entre {Min} y {Max}{(Nullable ? ", o null" : string.Empty)}.";
    }
}

/// <summary>True or false.</summary>
internal sealed record YesNoKind : PolicyValueKind
{
    public override string? Check(JsonElement value) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : "Lleva true o false.";
}

/// <summary>One of the values its rule names (<c>warn</c> / <c>block</c>…).</summary>
/// <param name="Values">The values, in the order of its rule; the first one is usually the default.</param>
internal sealed record ChoiceKind(IReadOnlyList<string> Values) : PolicyValueKind
{
    public override string? Check(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && Values.Contains(value.GetString()!, StringComparer.Ordinal)
            ? null
            : $"Lleva uno de estos valores: {string.Join(", ", Values)}.";
}

/// <summary>
/// The rounding of the daily total for the payroll layout (RN-029): <c>{"unit": 1 | 5 | 10 | 15, "mode": "none" | "nearest" | "up"}</c>. The mode
/// <c>down</c> does not exist: it would pay less time than was worked.
/// </summary>
internal sealed record RoundingKind : PolicyValueKind
{
    private static readonly int[] Units = [1, 5, 10, 15];

    private static readonly string[] Modes = ["none", "nearest", "up"];

    public override string? Check(JsonElement value)
    {
        const string Shape = "Lleva {\"unit\": 1, 5, 10 o 15, \"mode\": \"none\", \"nearest\" o \"up\"} (RN-029: no existe el redondeo hacia abajo).";
        if (value.ValueKind != JsonValueKind.Object)
        {
            return Shape;
        }

        var names = value.EnumerateObject().Select(static property => property.Name).ToList();
        return names.Count == 2 && names.Contains("unit") && names.Contains("mode")
            && value.GetProperty("unit") is { ValueKind: JsonValueKind.Number } unit && unit.TryGetInt32(out var minutes) && Units.Contains(minutes)
            && value.GetProperty("mode") is { ValueKind: JsonValueKind.String } mode && Modes.Contains(mode.GetString(), StringComparer.Ordinal)
                ? null
                : Shape;
    }
}

/// <summary>A list of days before a deadline, each once (<c>Correction.reminders_days_before</c>, RN-163); empty for no reminder.</summary>
/// <param name="MaxItems">The most days.</param>
/// <param name="MaxDay">The greatest day.</param>
internal sealed record DayListKind(int MaxItems, int MaxDay) : PolicyValueKind
{
    public override string? Check(JsonElement value)
    {
        var message = $"Lleva una lista de hasta {MaxItems} días distintos, cada uno entre 1 y {MaxDay}.";
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > MaxItems)
        {
            return message;
        }

        List<int> days = [];
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var day) || day < 1 || day > MaxDay || days.Contains(day))
            {
                return message;
            }

            days.Add(day);
        }

        return null;
    }
}

/// <summary>
/// The rule of verification of the level (06: <c>Verification.rule_id</c>): the id of a rule of the tenant. Whether that rule exists and is active is
/// checked when the value is saved; without a value at any level the worker has the default rule of the platform (02 §4.1).
/// </summary>
internal sealed record RuleReferenceKind : PolicyValueKind
{
    public override string? Check(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && Guid.TryParseExact(value.GetString(), "D", out var id) && id != Guid.Empty
            ? null
            : "Lleva el id de una regla de verificación.";
}

/// <summary>
/// An improvement of a level <c>M</c> legal parameter (RN-221): the key of the legal catalogue it improves. Its value has the shape of the legal one and is
/// checked against the version in force when it is saved (<c>ILegalImprovements</c>, part 1c); without a value at any level the worker has the legal one
/// (RN-220: <c>Plataforma/Ley (L.*)</c> is the first level). Better for the worker is not enough for a number: 0 or −5 weekly hours are "lower" than the law
/// and still no value, so a key can name the <paramref name="Shape"/> of its domain, checked here before the comparison with the law.
/// </summary>
/// <param name="LegalKey">The key of the legal catalogue (01 §5, 06 §9.2).</param>
/// <param name="Shape">The domain of the value, when its legal comparison does not bound it (a number in the direction <c>Lower</c>); null when it does.</param>
internal sealed record LegalImprovementKind(string LegalKey, PolicyValueKind? Shape = null) : PolicyValueKind
{
    public override string? Check(JsonElement value) => Shape?.Check(value);
}

/// <summary>A stretch of local time inside one day (<c>"14:00"</c>–<c>"15:00"</c>).</summary>
/// <param name="Start">When it starts.</param>
/// <param name="End">When it ends, later the same day.</param>
internal readonly record struct LocalStretch(LocalTime Start, LocalTime End);

/// <summary>A value of <see cref="BusinessHoursKind"/> as it was read.</summary>
/// <param name="Days">The days of the week it covers, each once.</param>
/// <param name="Hours">From when to when, the same every day it covers.</param>
/// <param name="Breaks">The breaks that do not count, in order, inside <paramref name="Hours"/>.</param>
internal sealed record BusinessHoursShape(IReadOnlyList<IsoDayOfWeek> Days, LocalStretch Hours, IReadOnlyList<LocalStretch> Breaks);

/// <summary>
/// The business hours of the fallback of RN-203 (<c>Approval.fallback_business_hours</c>, 03 §12.3, S-18; BLK-F2-004 part 4j-2):
/// <c>{"days":["Mon","Tue","Wed","Thu","Fri"],"start":"09:00","end":"18:00","breaks":[]}</c>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 263 of the note of BLK-F2-004, adopted as the technical contract by the technical resolution of <c>PA-F2-004-76</c> (recomendación
/// técnica del asistente autorizado por Eduardo, comentario 8275737556 de #609), without a documentary ratification: 03 gives the shape and its default,
/// not its bounds. The days are <c>Mon</c> to <c>Sun</c>, at least one and
/// each once; the times are <c>HH:mm</c> of 24 hours, with <c>start</c> before <c>end</c> on the same day (no stretch over midnight); each break is
/// <c>{"start","end"}</c> in the same form, half-open, inside the hours, in order and without overlapping (contiguous ones are valid), at most
/// <see cref="MaxBreaks"/> (a technical bound, not a labour criterion), and together they leave at least a minute that counts: a fallback without hours
/// would stop the clock without end. Unknown or repeated properties and nulls are refused; no break is ever inferred.
/// </remarks>
internal sealed record BusinessHoursKind : PolicyValueKind
{
    /// <summary>The most breaks a value declares.</summary>
    public const int MaxBreaks = 8;

    private const string Shape =
        "Lleva {\"days\": días de \"Mon\" a \"Sun\" sin repetir, \"start\" y \"end\" en HH:mm con start antes que end, \"breaks\": hasta 8 pausas "
        + "{\"start\", \"end\"} en orden, sin traslaparse, dentro del horario y sin cubrirlo} (03 §12.3).";

    private static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    private static readonly LocalTimePattern Time = LocalTimePattern.CreateWithInvariantCulture("HH':'mm");

    public override string? Check(JsonElement value) => Read(value) is null ? Shape : null;

    /// <summary>The value read, or null when it is not a value of this kind.</summary>
    public static BusinessHoursShape? Read(JsonElement value)
    {
        if (!Exactly(value, "days", "start", "end", "breaks") || Stretch(value) is not { } hours)
        {
            return null;
        }

        var days = value.GetProperty("days");
        var breaks = value.GetProperty("breaks");
        if (days.ValueKind != JsonValueKind.Array || breaks.ValueKind != JsonValueKind.Array || breaks.GetArrayLength() > MaxBreaks)
        {
            return null;
        }

        List<IsoDayOfWeek> weekdays = [];
        foreach (var day in days.EnumerateArray())
        {
            var index = day.ValueKind == JsonValueKind.String ? Array.IndexOf(DayNames, day.GetString()) : -1;
            var weekday = (IsoDayOfWeek)(index + 1);
            if (index < 0 || weekdays.Contains(weekday))
            {
                return null;
            }

            weekdays.Add(weekday);
        }

        List<LocalStretch> pauses = [];
        var counted = hours.End.TickOfDay - hours.Start.TickOfDay;
        foreach (var pause in breaks.EnumerateArray())
        {
            if (!Exactly(pause, "start", "end") || Stretch(pause) is not { } stretch || stretch.Start < (pauses.Count == 0 ? hours.Start : pauses[^1].End)
                || stretch.End > hours.End)
            {
                return null;
            }

            counted -= stretch.End.TickOfDay - stretch.Start.TickOfDay;
            pauses.Add(stretch);
        }

        // The order of the days says nothing: they are read Monday first, so two values with the same days mean the same (PA-F2-004-76).
        return weekdays.Count > 0 && counted > 0 ? new BusinessHoursShape([.. weekdays.Order()], hours, pauses) : null;
    }

    private static bool Exactly(JsonElement value, params string[] names) =>
        value.ValueKind == JsonValueKind.Object
        && value.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));

    private static LocalStretch? Stretch(JsonElement value) =>
        At(value.GetProperty("start")) is { } start && At(value.GetProperty("end")) is { } end && start < end ? new LocalStretch(start, end) : null;

    private static LocalTime? At(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && Time.Parse(value.GetString()!) is { Success: true } parsed ? parsed.Value : null;
}
