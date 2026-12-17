using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The positions that were read, or the reasons why they were refused (never both).</summary>
/// <param name="Positions">The positions from position 0, or null when they were refused.</param>
/// <param name="Errors">The reasons, empty when they were read.</param>
internal sealed record ShiftRotationReading(IReadOnlyList<RotationPosition>? Positions, IReadOnlyList<DefinitionError> Errors);

/// <summary>
/// Reads <c>PositionsJson</c> of a rotation (06 ENT-ShiftRotation: "posición → <c>WorkScheduleVersionId</c> + día o <c>Rest</c>"):
/// <c>[{"workScheduleVersionId":"0193c2a4-…","day":"Mon"},"Rest",…]</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>SUPUESTO:</c> an array with one entry per position, from position 0 (RN-042 counts from index 0), so <c>CycleLengthDays</c> is its length;
/// from <see cref="ShiftRotationCycle.MinLength"/> to <see cref="ShiftRotationCycle.MaxLength"/> entries, at least one of them a shift.</item>
/// <item>An entry is <c>"Rest"</c>, or an object with exactly <c>workScheduleVersionId</c> (a UUID in its usual form, not the empty one) and <c>day</c>
/// (<c>Mon</c> to <c>Sun</c>). That the version exists in the tenant and works that day is checked against the database when the rotation is saved
/// (part 3e), not here.</item>
/// <item>Unknown or repeated fields are refused, as is any value of another type.</item>
/// </list>
/// </remarks>
internal static class ShiftRotationJson
{
    /// <summary>The text of a rest position.</summary>
    public const string Rest = "Rest";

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

    /// <summary>Reads the positions of a rotation, or says every reason why they are refused.</summary>
    public static ShiftRotationReading Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException)
        {
            return new ShiftRotationReading(null, [new DefinitionError(string.Empty, "Las posiciones no son un JSON válido.")]);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
            {
                return new ShiftRotationReading(null, [new DefinitionError(string.Empty, "Las posiciones son un arreglo con un turno o \"Rest\" por día del ciclo.")]);
            }

            List<DefinitionError> errors = [];
            var length = root.GetArrayLength();
            if (length is < ShiftRotationCycle.MinLength or > ShiftRotationCycle.MaxLength)
            {
                errors.Add(new DefinitionError(
                    string.Empty,
                    $"Un ciclo tiene de {ShiftRotationCycle.MinLength.ToString(CultureInfo.InvariantCulture)} a "
                    + $"{ShiftRotationCycle.MaxLength.ToString(CultureInfo.InvariantCulture)} días."));
            }

            List<RotationPosition> positions = [];
            var index = 0;
            foreach (var element in root.EnumerateArray())
            {
                if (ReadPosition(element, $"[{(index++).ToString(CultureInfo.InvariantCulture)}]", errors) is { } position)
                {
                    positions.Add(position);
                }
            }

            if (errors.Count == 0 && positions.All(static position => position.IsRest))
            {
                errors.Add(new DefinitionError(string.Empty, "Un ciclo tiene al menos un turno; uno sin turnos no programa nada."));
            }

            return errors.Count > 0 ? new ShiftRotationReading(null, errors) : new ShiftRotationReading(positions, []);
        }
    }

    /// <summary>
    /// The text of the positions as they are stored: one entry per position, <c>"Rest"</c> or <c>{"workScheduleVersionId","day"}</c> in that order, with
    /// the UUID in lowercase.
    /// </summary>
    public static string Canonical(IReadOnlyList<RotationPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var position in positions)
            {
                if (position.Shift is { } shift)
                {
                    writer.WriteStartObject();
                    writer.WriteString("workScheduleVersionId", shift.WorkScheduleVersionId.ToString("D", CultureInfo.InvariantCulture));
                    writer.WriteString("day", NamesOfDays[shift.Day]);
                    writer.WriteEndObject();
                }
                else
                {
                    writer.WriteStringValue(Rest);
                }
            }

            writer.WriteEndArray();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// One position, <c>"Rest"</c> or <c>{"workScheduleVersionId","day"}</c>, with its errors under <paramref name="path"/>; also the day of a change of shift
    /// (<see cref="ShiftOverrideJson"/>, BLK-F2-003 part 3f).
    /// </summary>
    internal static RotationPosition? ReadPosition(JsonElement element, string path, List<DefinitionError> errors)
    {
        if (element.ValueKind == JsonValueKind.String && element.GetString() == Rest)
        {
            return RotationPosition.Rest;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new DefinitionError(path, "Cada posición es \"Rest\" o un turno con \"workScheduleVersionId\" y \"day\"."));
            return null;
        }

        var before = errors.Count;
        Guid? version = null;
        IsoDayOfWeek? day = null;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var field = $"{path}.{property.Name}";
            if (!seen.Add(property.Name))
            {
                errors.Add(new DefinitionError(field, "Campo repetido."));
            }
            else if (property.Name == "workScheduleVersionId")
            {
                version = ReadVersion(property.Value, field, errors);
            }
            else if (property.Name == "day")
            {
                day = ReadDay(property.Value, field, errors);
            }
            else
            {
                errors.Add(new DefinitionError(field, "Campo desconocido."));
            }
        }

        if (!seen.Contains("workScheduleVersionId"))
        {
            errors.Add(new DefinitionError($"{path}.workScheduleVersionId", "Falta la versión de la plantilla cuyo turno se trabaja."));
        }

        if (!seen.Contains("day"))
        {
            errors.Add(new DefinitionError($"{path}.day", "Falta el día de la versión cuyo turno se trabaja (Mon a Sun)."));
        }

        return errors.Count == before && version is { } id && day is { } weekday ? RotationPosition.Of(id, weekday) : null;
    }

    private static Guid? ReadVersion(JsonElement value, string field, List<DefinitionError> errors)
    {
        if (value.ValueKind == JsonValueKind.String
            && Guid.TryParseExact(value.GetString(), "D", out var id)
            && id != Guid.Empty)
        {
            return id;
        }

        errors.Add(new DefinitionError(field, "La versión es un UUID (8-4-4-4-12)."));
        return null;
    }

    private static IsoDayOfWeek? ReadDay(JsonElement value, string field, List<DefinitionError> errors)
    {
        if (value.ValueKind == JsonValueKind.String && DayNames.TryGetValue(value.GetString()!, out var day))
        {
            return day;
        }

        errors.Add(new DefinitionError(field, "Los días son Mon, Tue, Wed, Thu, Fri, Sat y Sun."));
        return null;
    }
}
