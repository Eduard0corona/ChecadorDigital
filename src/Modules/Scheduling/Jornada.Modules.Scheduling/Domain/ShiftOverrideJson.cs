using System.Globalization;
using System.Text.Json;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The day of a change of shift that was read, or the reasons why it was refused (never both).</summary>
/// <param name="Day">What the day schedules: a shift or rest; null when it was refused.</param>
/// <param name="Errors">The reasons, empty when it was read.</param>
internal sealed record ShiftOverrideReading(RotationPosition? Day, IReadOnlyList<DefinitionError> Errors);

/// <summary>
/// Reads and writes <c>DefinitionJson</c> of a change of shift (06 ENT-ShiftOverride: "tramos y pausas del día o <c>Rest</c>"; BLK-F2-003 part 3f): the
/// JSON string <c>"Rest"</c>, or the shift of a day of a version of a template, <c>{"workScheduleVersionId":"…","day":"Mon"}</c>, as a position of a
/// rotation (<see cref="ShiftRotationJson"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> of part 3f: the day names a day of an immutable version instead of copying its segments and breaks, as a position of a rotation does
/// (<c>SUPUESTO</c> 32 of the block). The version and its day are checked against the database when the change is saved, not here; unknown or repeated
/// fields are refused, as is any value of another type.
/// </remarks>
internal static class ShiftOverrideJson
{
    /// <summary>Reads the day of a change of shift from the body of a request; the errors go under <paramref name="path"/>.</summary>
    /// <param name="element">The value of the body.</param>
    /// <param name="path">The name of its member, the prefix of each error.</param>
    public static ShiftOverrideReading Read(JsonElement element, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (element.ValueKind != JsonValueKind.Object && !(element.ValueKind == JsonValueKind.String && element.GetString() == ShiftRotationJson.Rest))
        {
            return new ShiftOverrideReading(null, [new DefinitionError(path, "El día es \"Rest\" o un turno con \"workScheduleVersionId\" y \"day\".")]);
        }

        List<DefinitionError> errors = [];
        var day = ShiftRotationJson.ReadPosition(element, path, errors);
        return errors.Count > 0 || day is not { } read ? new ShiftOverrideReading(null, errors) : new ShiftOverrideReading(read, []);
    }

    /// <summary>Reads a stored <c>DefinitionJson</c>; it was written by <see cref="Canonical"/>, so a value it does not read is a broken row.</summary>
    /// <exception cref="InvalidOperationException">The value is not a day of a change of shift.</exception>
    public static RotationPosition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
        return Read(document.RootElement, "DefinitionJson").Day
            ?? throw new InvalidOperationException("A change of shift has a DefinitionJson the module does not read: it was validated when saved (part 3f).");
    }

    /// <summary>
    /// The text of the day as it is stored: <c>"Rest"</c>, or <c>{"workScheduleVersionId","day"}</c> in that order with the UUID in lowercase, as a position
    /// of a rotation (<see cref="ShiftRotationJson.Canonical"/>).
    /// </summary>
    public static string Canonical(RotationPosition day)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            if (day.Shift is { } shift)
            {
                writer.WriteStartObject();
                writer.WriteString("workScheduleVersionId", shift.WorkScheduleVersionId.ToString("D", CultureInfo.InvariantCulture));
                writer.WriteString("day", ScheduleWarnings.Code(shift.Day));
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteStringValue(ShiftRotationJson.Rest);
            }
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}
