using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>A reason why a definition was refused, with the path of the field (<c>days.Mon.segments[0].start</c>).</summary>
/// <param name="Path">The path of the field inside the definition; empty for the whole text.</param>
/// <param name="Message">What is wrong, for the person who wrote it.</param>
internal sealed record DefinitionError(string Path, string Message);

/// <summary>The definition that was read, or the reasons why it was refused (never both).</summary>
/// <param name="Definition">The definition, or null when it was refused.</param>
/// <param name="Errors">The reasons, empty when it was read.</param>
internal sealed record ScheduleDefinitionReading(ScheduleDefinition? Definition, IReadOnlyList<DefinitionError> Errors);

/// <summary>
/// Reads <c>DefinitionJson</c> of a fixed or weekly-variable schedule (06 ENT-WorkScheduleVersion):
/// <c>{"days":{"Mon":{"segments":[{"start":"09:00","end":"14:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,
/// "punchRequired":false,"computable":false}],"continuous":false}}}</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The days are <c>Mon</c> to <c>Sun</c>, at least one; a day left out is free. <c>flex</c> is for the flexible schedules of BLK-F2-003
/// (<see cref="FlexibleScheduleJson"/>): here it is left out, null or empty.</item>
/// <item>Hours are <c>HH:mm</c>. Each hour of a day comes at its first occurrence after the one before it, so a segment that ends at an earlier hour ends the
/// next day (22:00 to 06:00) and a later segment can start after midnight. The segments of a day last at most 24 hours from the start of the first one.</item>
/// <item>The days do not overlap one another, Sunday to Monday included: a day that crosses midnight ends before the first segment of the next one starts
/// (it may end when the next one starts), so no instant of the week is scheduled twice (RN-040, RN-004).</item>
/// <item>A break window goes at its occurrence (the evening before, the same day or the next one) that overlaps the span of the segments; one that overlaps
/// none is refused. Its expected minutes go from 1 to the length of the window. A nursing break always counts (art. 170 fr. IV), so
/// <c>"computable": false</c> is refused on it rather than ignored.</item>
/// <item>Unknown or repeated fields are refused, as is any value of another type.</item>
/// </list>
/// </remarks>
internal static class ScheduleDefinitionJson
{
    /// <summary>The most segments of a day.</summary>
    public const int MaxSegmentsPerDay = 6;

    /// <summary>The most breaks of a day.</summary>
    public const int MaxBreaksPerDay = 6;

    /// <summary>The minutes of a day of the wall clock.</summary>
    internal const int MinutesPerDay = 1_440;

    private const int MinutesPerWeek = 7 * MinutesPerDay;

    private static readonly LocalTimePattern Hour = LocalTimePattern.Create("HH':'mm", CultureInfo.InvariantCulture);

    /// <summary>The days of the week by their code (<c>Mon</c> to <c>Sun</c>).</summary>
    internal static readonly FrozenDictionary<string, IsoDayOfWeek> DayNames = new Dictionary<string, IsoDayOfWeek>(StringComparer.Ordinal)
    {
        ["Mon"] = IsoDayOfWeek.Monday,
        ["Tue"] = IsoDayOfWeek.Tuesday,
        ["Wed"] = IsoDayOfWeek.Wednesday,
        ["Thu"] = IsoDayOfWeek.Thursday,
        ["Fri"] = IsoDayOfWeek.Friday,
        ["Sat"] = IsoDayOfWeek.Saturday,
        ["Sun"] = IsoDayOfWeek.Sunday,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, BreakType> BreakTypes =
        Enum.GetValues<BreakType>().ToFrozenDictionary(static type => type.ToString(), StringComparer.Ordinal);

    /// <summary>Reads a definition, or says every reason why it is refused.</summary>
    public static ScheduleDefinitionReading Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException)
        {
            return new ScheduleDefinitionReading(null, [new DefinitionError(string.Empty, "La definición no es un JSON válido.")]);
        }

        using (document)
        {
            List<DefinitionError> errors = [];
            Dictionary<IsoDayOfWeek, DayDefinition> days = [];
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new DefinitionError(string.Empty, "La definición es un objeto con \"days\"."));
            }
            else
            {
                var fields = Fields(root, string.Empty, errors);
                if (!fields.TryGetValue("days", out var daysElement))
                {
                    errors.Add(new DefinitionError("days", "Falta \"days\": los días trabajados de la semana."));
                }
                else
                {
                    ReadDays(daysElement, days, errors);
                }

                if (fields.TryGetValue("flex", out var flex) && !(flex.ValueKind == JsonValueKind.Null || (flex.ValueKind == JsonValueKind.Object && !flex.EnumerateObject().Any())))
                {
                    errors.Add(new DefinitionError("flex", "Un horario fijo o semanal no lleva \"flex\": un horario flexible es una plantilla de tipo Flexible."));
                }

                foreach (var name in fields.Keys.Where(static name => name is not "days" and not "flex"))
                {
                    errors.Add(new DefinitionError(name, "Campo desconocido."));
                }
            }

            return errors.Count > 0
                ? new ScheduleDefinitionReading(null, errors)
                : new ScheduleDefinitionReading(new ScheduleDefinition(days.ToFrozenDictionary()), []);
        }
    }

    private static void ReadDays(JsonElement element, Dictionary<IsoDayOfWeek, DayDefinition> days, List<DefinitionError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new DefinitionError("days", "\"days\" es un objeto con los días trabajados (Mon a Sun)."));
            return;
        }

        var fields = Fields(element, "days", errors);
        if (fields.Count == 0)
        {
            errors.Add(new DefinitionError("days", "Un horario trabaja al menos un día de la semana."));
        }

        foreach (var (name, value) in fields)
        {
            var path = $"days.{name}";
            if (!DayNames.TryGetValue(name, out var day))
            {
                errors.Add(new DefinitionError(path, "Los días son Mon, Tue, Wed, Thu, Fri, Sat y Sun."));
            }
            else if (ReadDay(value, path, errors) is { } definition)
            {
                days[day] = definition;
            }
        }

        Overlaps(days, errors);
    }

    /// <summary>
    /// Refuses each day whose span (from its first segment to the end of its last one) overlaps the span of an earlier day of the week, on the week laid
    /// out from Monday at 00:00 and wrapped from Sunday to Monday.
    /// </summary>
    private static void Overlaps(Dictionary<IsoDayOfWeek, DayDefinition> days, List<DefinitionError> errors)
    {
        var spans = days.OrderBy(static pair => pair.Key)
            .Select(static pair => (Day: pair.Key, Span: Shift(new WallSpan(pair.Value.Segments[0].Start, pair.Value.Segments[^1].End), ((int)pair.Key - 1) * MinutesPerDay)))
            .ToList();
        for (var later = 1; later < spans.Count; later++)
        {
            for (var earlier = 0; earlier < later; earlier++)
            {
                var (first, second) = (spans[earlier], spans[later]);
                if (first.Span.Overlaps(second.Span))
                {
                    errors.Add(Overlap(second.Day, first.Day));
                    break;
                }

                // The end of the week reaches the start of the next one: a Sunday night against the Monday after it.
                if (second.Span.Overlaps(Shift(first.Span, MinutesPerWeek)))
                {
                    errors.Add(Overlap(first.Day, second.Day));
                    break;
                }
            }
        }
    }

    private static DefinitionError Overlap(IsoDayOfWeek day, IsoDayOfWeek other) =>
        new($"days.{DayCode(day)}", $"El día se traslapa con el de {DayCode(other)}: un mismo momento de la semana quedaría programado dos veces.");

    private static string DayCode(IsoDayOfWeek day) => DayNames.Single(pair => pair.Value == day).Key;

    private static WallSpan Shift(WallSpan span, int minutes) => new(span.Start + minutes, span.End + minutes);

    private static DayDefinition? ReadDay(JsonElement element, string path, List<DefinitionError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new DefinitionError(path, "Un día es un objeto con \"segments\"."));
            return null;
        }

        var before = errors.Count;
        var fields = Fields(element, path, errors);
        foreach (var name in fields.Keys.Where(static name => name is not "segments" and not "breaks" and not "continuous"))
        {
            errors.Add(new DefinitionError($"{path}.{name}", "Campo desconocido."));
        }

        var segments = fields.TryGetValue("segments", out var segmentsElement)
            ? ReadSegments(segmentsElement, $"{path}.segments", errors)
            : Missing(errors, $"{path}.segments", "Falta \"segments\": los tramos del día.");
        var continuous = !fields.TryGetValue("continuous", out var continuousElement) || continuousElement.ValueKind == JsonValueKind.Null
            ? false
            : Boolean(continuousElement, $"{path}.continuous", errors);
        List<ScheduledBreak> breaks = [];
        if (fields.TryGetValue("breaks", out var breaksElement) && breaksElement.ValueKind != JsonValueKind.Null)
        {
            if (breaksElement.ValueKind != JsonValueKind.Array || breaksElement.GetArrayLength() > MaxBreaksPerDay)
            {
                errors.Add(new DefinitionError($"{path}.breaks", $"\"breaks\" es una lista de a lo más {MaxBreaksPerDay} pausas."));
            }
            else if (segments is { Count: > 0 })
            {
                var span = new WallSpan(segments[0].Start, segments[^1].End);
                var index = 0;
                foreach (var item in breaksElement.EnumerateArray())
                {
                    if (ReadBreak(item, $"{path}.breaks[{index}]", span, errors) is { } scheduledBreak)
                    {
                        breaks.Add(scheduledBreak);
                    }

                    index++;
                }
            }
        }

        return errors.Count == before && segments is { Count: > 0 } ? new DayDefinition(segments, breaks, continuous) : null;
    }

    private static List<WallSpan>? ReadSegments(JsonElement element, string path, List<DefinitionError> errors)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() is 0 or > MaxSegmentsPerDay)
        {
            errors.Add(new DefinitionError(path, $"\"segments\" es una lista de 1 a {MaxSegmentsPerDay} tramos."));
            return null;
        }

        List<WallSpan> segments = [];
        int? cursor = null;
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var itemPath = $"{path}[{index++}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new DefinitionError(itemPath, "Un tramo es un objeto con \"start\" y \"end\"."));
                return null;
            }

            var fields = Fields(item, itemPath, errors);
            foreach (var name in fields.Keys.Where(static name => name is not "start" and not "end"))
            {
                errors.Add(new DefinitionError($"{itemPath}.{name}", "Campo desconocido."));
            }

            var start = fields.TryGetValue("start", out var startElement) ? Minute(startElement, $"{itemPath}.start", errors) : MissingMinute(errors, $"{itemPath}.start");
            var end = fields.TryGetValue("end", out var endElement) ? Minute(endElement, $"{itemPath}.end", errors) : MissingMinute(errors, $"{itemPath}.end");
            if (start is null || end is null)
            {
                return null;
            }

            if (start == end)
            {
                errors.Add(new DefinitionError(itemPath, "Un tramo empieza y termina a horas distintas."));
                return null;
            }

            var startsAt = cursor is { } previous ? AtOrAfter(start.Value, previous) : start.Value;
            var endsAt = After(end.Value, startsAt);
            segments.Add(new WallSpan(startsAt, endsAt));
            cursor = endsAt;
        }

        if (segments[^1].End - segments[0].Start > MinutesPerDay)
        {
            errors.Add(new DefinitionError(path, "Los tramos de un día duran a lo más 24 horas desde el inicio del primero."));
            return null;
        }

        return segments;
    }

    /// <summary>
    /// A break (<c>{"type","window","expectedMinutes","punchRequired","computable"}</c>), its window at its occurrence (the evening before, the same day or
    /// the next one) that overlaps <paramref name="span"/>; null, with its reasons in <paramref name="errors"/>, when it is refused.
    /// </summary>
    internal static ScheduledBreak? ReadBreak(JsonElement element, string path, WallSpan span, List<DefinitionError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new DefinitionError(path, "Una pausa es un objeto con \"type\", \"window\" y \"expectedMinutes\"."));
            return null;
        }

        var before = errors.Count;
        var fields = Fields(element, path, errors);
        foreach (var name in fields.Keys.Where(static name => name is not "type" and not "window" and not "expectedMinutes" and not "punchRequired" and not "computable"))
        {
            errors.Add(new DefinitionError($"{path}.{name}", "Campo desconocido."));
        }

        BreakType? type = null;
        if (!fields.TryGetValue("type", out var typeElement))
        {
            errors.Add(new DefinitionError($"{path}.type", "Falta \"type\": Meal, Rest, Personal, Lactation o UncountedTravel."));
        }
        else if (typeElement.ValueKind != JsonValueKind.String || !BreakTypes.TryGetValue(typeElement.GetString()!, out var known))
        {
            errors.Add(new DefinitionError($"{path}.type", "El tipo es Meal, Rest, Personal, Lactation o UncountedTravel."));
        }
        else
        {
            type = known;
        }

        var window = fields.TryGetValue("window", out var windowElement)
            ? Window(windowElement, $"{path}.window", span, errors)
            : MissingWindow(errors, $"{path}.window");
        int? expected = null;
        if (!fields.TryGetValue("expectedMinutes", out var expectedElement))
        {
            errors.Add(new DefinitionError($"{path}.expectedMinutes", "Falta \"expectedMinutes\": cuántos minutos dura la pausa."));
        }
        else if (expectedElement.ValueKind != JsonValueKind.Number || !expectedElement.TryGetInt32(out var minutes) || minutes < 1
                 || (window is { } placed && minutes > placed.Minutes))
        {
            errors.Add(new DefinitionError($"{path}.expectedMinutes", "La pausa dura de 1 minuto a lo que dura su ventana."));
        }
        else
        {
            expected = minutes;
        }

        var punchRequired = fields.TryGetValue("punchRequired", out var punchElement) && punchElement.ValueKind != JsonValueKind.Null
            && Boolean(punchElement, $"{path}.punchRequired", errors);
        var computable = fields.TryGetValue("computable", out var computableElement) && computableElement.ValueKind != JsonValueKind.Null
            ? Boolean(computableElement, $"{path}.computable", errors)
            : type == BreakType.Lactation;
        if (type == BreakType.Lactation && !computable && errors.Count == before)
        {
            errors.Add(new DefinitionError($"{path}.computable", "La pausa de lactancia siempre computa como tiempo trabajado (art. 170 fr. IV)."));
        }

        return errors.Count == before && type is { } breakType && window is { } breakWindow && expected is { } expectedMinutes
            ? new ScheduledBreak(breakType, breakWindow, expectedMinutes, punchRequired, computable)
            : null;
    }

    /// <summary>The window at its occurrence (the evening before, the same day or the next one) that overlaps the span of the segments.</summary>
    private static WallSpan? Window(JsonElement element, string path, WallSpan span, List<DefinitionError> errors)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != 2)
        {
            errors.Add(new DefinitionError(path, "La ventana es [\"HH:mm\", \"HH:mm\"]."));
            return null;
        }

        var start = Minute(element[0], $"{path}[0]", errors);
        var end = Minute(element[1], $"{path}[1]", errors);
        if (start is null || end is null)
        {
            return null;
        }

        foreach (var day in (ReadOnlySpan<int>)[-1, 0, 1])
        {
            var startsAt = start.Value + (day * MinutesPerDay);
            var candidate = new WallSpan(startsAt, After(end.Value, startsAt));
            if (candidate.Overlaps(span))
            {
                return candidate;
            }
        }

        errors.Add(new DefinitionError(path, "La ventana de la pausa cae fuera de los tramos del día."));
        return null;
    }

    /// <summary>The fields of an object by name; a repeated one is refused (JSON allows it, but its meaning would be ambiguous).</summary>
    internal static Dictionary<string, JsonElement> Fields(JsonElement element, string path, List<DefinitionError> errors)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!fields.TryAdd(property.Name, property.Value))
            {
                errors.Add(new DefinitionError(path.Length == 0 ? property.Name : $"{path}.{property.Name}", "Campo repetido."));
            }
        }

        return fields;
    }

    /// <summary>An hour <c>HH:mm</c> as minutes from midnight; null, with its reason in <paramref name="errors"/>, when it is not one.</summary>
    internal static int? Minute(JsonElement element, string path, List<DefinitionError> errors)
    {
        if (element.ValueKind == JsonValueKind.String && Hour.Parse(element.GetString()!) is { Success: true } parsed && parsed.Value.Second == 0)
        {
            return (parsed.Value.Hour * 60) + parsed.Value.Minute;
        }

        errors.Add(new DefinitionError(path, "Una hora va como \"HH:mm\", de 00:00 a 23:59."));
        return null;
    }

    private static bool Boolean(JsonElement element, string path, List<DefinitionError> errors)
    {
        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return element.GetBoolean();
        }

        errors.Add(new DefinitionError(path, "Va true o false."));
        return false;
    }

    /// <summary>The first minute at or after <paramref name="cursor"/> with the hour of <paramref name="minuteOfDay"/>.</summary>
    internal static int AtOrAfter(int minuteOfDay, int cursor)
    {
        var candidate = (cursor - Modulo(cursor)) + minuteOfDay;
        return candidate >= cursor ? candidate : candidate + MinutesPerDay;
    }

    /// <summary>The first minute strictly after <paramref name="start"/> with the hour of <paramref name="minuteOfDay"/>.</summary>
    internal static int After(int minuteOfDay, int start) => AtOrAfter(minuteOfDay, start + 1);

    private static int Modulo(int minute) => ((minute % MinutesPerDay) + MinutesPerDay) % MinutesPerDay;

    private static List<WallSpan>? Missing(List<DefinitionError> errors, string path, string message)
    {
        errors.Add(new DefinitionError(path, message));
        return null;
    }

    private static int? MissingMinute(List<DefinitionError> errors, string path)
    {
        errors.Add(new DefinitionError(path, "Falta la hora (\"HH:mm\")."));
        return null;
    }

    private static WallSpan? MissingWindow(List<DefinitionError> errors, string path)
    {
        errors.Add(new DefinitionError(path, "Falta \"window\": [\"HH:mm\", \"HH:mm\"]."));
        return null;
    }
}
