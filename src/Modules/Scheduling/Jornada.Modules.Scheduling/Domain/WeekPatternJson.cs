using System.Collections.Frozen;
using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The pattern that was read, or the reasons why it was refused (never both).</summary>
/// <param name="Pattern">The pattern, or null when it was refused.</param>
/// <param name="Errors">The reasons, empty when it was read.</param>
internal sealed record WeekPatternReading(WeekPattern? Pattern, IReadOnlyList<DefinitionError> Errors);

/// <summary>
/// Reads <c>WeekPatternJson</c> (06 ENT-HybridPattern): one week, <c>{"Mon":"Remote","Tue":"OnSite","Fri":"Remote"}</c>, or a cycle of two weeks,
/// <c>{"weeks":[{"Mon":"Remote"},{"Thu":"Remote","Fri":"Remote"}]}</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The days are <c>Mon</c> to <c>Sun</c> and their mode is <c>OnSite</c> or <c>Remote</c>; a day left out is on site (SUPUESTO).</item>
/// <item>A cycle has exactly two weeks: a single one is written without <c>weeks</c>.</item>
/// <item>A hybrid pattern has at least one remote day and at least one day on site in its cycle (SUPUESTO): otherwise it is the mode <c>Remote</c> or
/// <c>OnSite</c> of the worker, not a hybrid calendar.</item>
/// <item>Unknown or repeated fields are refused, as is any value of another type.</item>
/// </list>
/// </remarks>
internal static class WeekPatternJson
{
    /// <summary>The weeks of a cycle (06: "admite ciclos de 2 semanas").</summary>
    public const int CycleWeeks = 2;

    private static readonly FrozenDictionary<string, IsoDayOfWeek> DayNames = new Dictionary<string, IsoDayOfWeek>(StringComparer.Ordinal)
    {
        ["Mon"] = IsoDayOfWeek.Monday,
        ["Tue"] = IsoDayOfWeek.Tuesday,
        ["Wed"] = IsoDayOfWeek.Wednesday,
        ["Thu"] = IsoDayOfWeek.Thursday,
        ["Fri"] = IsoDayOfWeek.Friday,
        ["Sat"] = IsoDayOfWeek.Saturday,
        ["Sun"] = IsoDayOfWeek.Sunday,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<IsoDayOfWeek, string> NamesOfDays = DayNames.ToFrozenDictionary(static pair => pair.Value, static pair => pair.Key);

    /// <summary>Reads a pattern, or says every reason why it is refused.</summary>
    public static WeekPatternReading Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException)
        {
            return new WeekPatternReading(null, [new DefinitionError(string.Empty, "El patrón no es un JSON válido.")]);
        }

        using (document)
        {
            List<DefinitionError> errors = [];
            List<IReadOnlyDictionary<IsoDayOfWeek, DayWorkMode>> weeks = [];
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new DefinitionError(string.Empty, "El patrón es un objeto con la modalidad de cada día (Mon a Sun) o con \"weeks\"."));
            }
            else if (root.TryGetProperty("weeks", out var cycle))
            {
                ReadCycle(root, cycle, weeks, errors);
            }
            else if (ReadWeek(root, string.Empty, errors) is { } week)
            {
                weeks.Add(week);
            }

            if (errors.Count == 0)
            {
                var modes = weeks.SelectMany(static week => DayNames.Values.Select(day => week.TryGetValue(day, out var mode) ? mode : DayWorkMode.OnSite)).ToList();
                if (!modes.Contains(DayWorkMode.Remote) || !modes.Contains(DayWorkMode.OnSite))
                {
                    errors.Add(new DefinitionError(
                        string.Empty,
                        "Un patrón híbrido tiene al menos un día remoto y uno presencial; si todos son iguales, la modalidad es Remote u OnSite."));
                }
            }

            return errors.Count > 0 ? new WeekPatternReading(null, errors) : new WeekPatternReading(new WeekPattern(weeks), []);
        }
    }

    /// <summary>The text of a pattern as it is stored: the days in order from Monday, each with its mode, and <c>weeks</c> only for a cycle.</summary>
    public static string Canonical(WeekPattern pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            if (pattern.Weeks.Count == 1)
            {
                WriteWeek(writer, pattern.Weeks[0]);
            }
            else
            {
                writer.WriteStartObject();
                writer.WriteStartArray("weeks");
                foreach (var week in pattern.Weeks)
                {
                    WriteWeek(writer, week);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void ReadCycle(JsonElement root, JsonElement cycle, List<IReadOnlyDictionary<IsoDayOfWeek, DayWorkMode>> weeks, List<DefinitionError> errors)
    {
        foreach (var property in root.EnumerateObject().Where(static property => property.Name != "weeks"))
        {
            errors.Add(new DefinitionError(property.Name, "Un patrón con \"weeks\" no lleva días fuera de sus semanas."));
        }

        if (root.EnumerateObject().Count(static property => property.Name == "weeks") > 1)
        {
            errors.Add(new DefinitionError("weeks", "Campo repetido."));
        }

        if (cycle.ValueKind != JsonValueKind.Array || cycle.GetArrayLength() != CycleWeeks)
        {
            errors.Add(new DefinitionError("weeks", "\"weeks\" es un arreglo de dos semanas (A y B); una sola semana se escribe sin \"weeks\"."));
            return;
        }

        var index = 0;
        foreach (var element in cycle.EnumerateArray())
        {
            var path = $"weeks[{index++}]";
            if (element.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new DefinitionError(path, "Cada semana es un objeto con la modalidad de sus días (Mon a Sun)."));
            }
            else if (ReadWeek(element, path, errors) is { } week)
            {
                weeks.Add(week);
            }
        }
    }

    private static Dictionary<IsoDayOfWeek, DayWorkMode>? ReadWeek(JsonElement element, string path, List<DefinitionError> errors)
    {
        var before = errors.Count;
        Dictionary<IsoDayOfWeek, DayWorkMode> week = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var field = path.Length == 0 ? property.Name : $"{path}.{property.Name}";
            if (!seen.Add(property.Name))
            {
                errors.Add(new DefinitionError(field, "Campo repetido."));
            }
            else if (!DayNames.TryGetValue(property.Name, out var day))
            {
                errors.Add(new DefinitionError(field, "Los días son Mon, Tue, Wed, Thu, Fri, Sat y Sun."));
            }
            else if (property.Value.ValueKind == JsonValueKind.String && Enum.TryParse<DayWorkMode>(property.Value.GetString(), ignoreCase: false, out var mode)
                && Enum.IsDefined(mode) && property.Value.GetString() == mode.ToString())
            {
                week[day] = mode;
            }
            else
            {
                errors.Add(new DefinitionError(field, "La modalidad de un día es OnSite o Remote."));
            }
        }

        return errors.Count == before ? week : null;
    }

    private static void WriteWeek(Utf8JsonWriter writer, IReadOnlyDictionary<IsoDayOfWeek, DayWorkMode> week)
    {
        writer.WriteStartObject();
        foreach (var (day, mode) in week.OrderBy(static pair => pair.Key))
        {
            writer.WriteString(NamesOfDays[day], mode.ToString());
        }

        writer.WriteEndObject();
    }
}
