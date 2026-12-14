using System.Globalization;
using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The flexible schedule that was read, or the reasons why it was refused (never both).</summary>
/// <param name="Schedule">The schedule, or null when it was refused.</param>
/// <param name="Errors">The reasons, empty when it was read.</param>
internal sealed record FlexibleScheduleReading(FlexibleSchedule? Schedule, IReadOnlyList<DefinitionError> Errors);

/// <summary>
/// Reads <c>DefinitionJson</c> of a flexible schedule (06 ENT-WorkScheduleVersion, whose example names <c>flex</c> with <c>bandStart</c>, <c>bandEnd</c>,
/// <c>coreStart</c> and <c>targetDailyMinutes</c>; RN-043): <c>{"flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":"10:00","coreEnd":"15:00",
/// "targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"],"breaks":[{"type":"Meal","window":["13:00","16:00"],"expectedMinutes":60,
/// "punchRequired":true,"computable":false}]}}</c>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 10, 22 and 23 of the note of the block (<c>PREGUNTA ABIERTA PA-F2-003-3</c>):
/// <list type="bullet">
/// <item>The definition has <c>flex</c>; <c>days</c> with segments is for a fixed or weekly schedule (<see cref="ScheduleDefinitionJson"/>), so here it is left
/// out, null or empty.</item>
/// <item><c>bandStart</c> and <c>bandEnd</c> are required. <c>coreStart</c> and <c>coreEnd</c> go together or not at all (null is not given).</item>
/// <item>Exactly one of <c>targetDailyMinutes</c> (06) and <c>targetWeeklyMinutes</c> (the same name for the week), a whole number of minutes.</item>
/// <item><c>days</c> lists the days of the week worked (<c>Mon</c> to <c>Sun</c>, each once), with either target.</item>
/// <item><c>breaks</c> is optional: the breaks of a day of a template (RN-026), the same every day worked, each window at its occurrence (the evening
/// before, the same day or the next one) that overlaps the 24 hours from <c>bandStart</c>.</item>
/// <item>Hours are <c>HH:mm</c>, each at its first occurrence after the one it follows: <c>bandEnd</c> after <c>bandStart</c>, <c>coreStart</c> at or after
/// <c>bandStart</c> and <c>coreEnd</c> after <c>coreStart</c>. The other rules are those of <see cref="FlexibleSchedule"/>.</item>
/// <item>Unknown or repeated fields are refused, as is any value of another type.</item>
/// </list>
/// </remarks>
internal static class FlexibleScheduleJson
{
    private static readonly string[] FlexFields = ["bandStart", "bandEnd", "coreStart", "coreEnd", "targetDailyMinutes", "targetWeeklyMinutes", "days", "breaks"];

    /// <summary>Reads a flexible schedule, or says every reason why it is refused.</summary>
    public static FlexibleScheduleReading Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 6 });
        }
        catch (JsonException)
        {
            return new FlexibleScheduleReading(null, [new DefinitionError(string.Empty, "La definición no es un JSON válido.")]);
        }

        using (document)
        {
            List<DefinitionError> errors = [];
            FlexibleSchedule? schedule = null;
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errors.Add(new DefinitionError(string.Empty, "La definición es un objeto con \"flex\"."));
            }
            else
            {
                var fields = ScheduleDefinitionJson.Fields(root, string.Empty, errors);
                if (!fields.TryGetValue("flex", out var flex))
                {
                    errors.Add(new DefinitionError("flex", "Falta \"flex\": la banda de entrada, el objetivo y los días de un horario flexible."));
                }
                else
                {
                    schedule = ReadFlex(flex, errors);
                }

                if (fields.TryGetValue("days", out var days) && !(days.ValueKind == JsonValueKind.Null || (days.ValueKind == JsonValueKind.Object && !days.EnumerateObject().Any())))
                {
                    errors.Add(new DefinitionError("days", "Un horario flexible no lleva tramos por día: sus días van en \"flex.days\"."));
                }

                foreach (var name in fields.Keys.Where(static name => name is not "flex" and not "days"))
                {
                    errors.Add(new DefinitionError(name, "Campo desconocido."));
                }
            }

            return errors.Count > 0 ? new FlexibleScheduleReading(null, errors) : new FlexibleScheduleReading(schedule, []);
        }
    }

    /// <summary>
    /// The text of a flexible schedule as it is stored: <c>{"flex":{"bandStart","bandEnd","coreStart","coreEnd",target,"days","breaks"}}</c> in that order,
    /// the core hours null without them, only the target it has, the days from Monday and every field of each break.
    /// </summary>
    public static string Canonical(FlexibleSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("flex");
            writer.WriteString("bandStart", Hour(schedule.Band.Start));
            writer.WriteString("bandEnd", Hour(schedule.Band.End));
            if (schedule.Core is { } core)
            {
                writer.WriteString("coreStart", Hour(core.Start));
                writer.WriteString("coreEnd", Hour(core.End));
            }
            else
            {
                writer.WriteNull("coreStart");
                writer.WriteNull("coreEnd");
            }

            if (schedule.DailyTarget is { } daily)
            {
                writer.WriteNumber("targetDailyMinutes", (long)daily.TotalMinutes);
            }
            else
            {
                writer.WriteNumber("targetWeeklyMinutes", (long)schedule.WeeklyTarget!.Value.TotalMinutes);
            }

            writer.WriteStartArray("days");
            foreach (var day in schedule.Days.Order())
            {
                writer.WriteStringValue(ScheduleWarnings.Code(day));
            }

            writer.WriteEndArray();
            writer.WriteStartArray("breaks");
            foreach (var scheduledBreak in schedule.Breaks)
            {
                writer.WriteStartObject();
                writer.WriteString("type", scheduledBreak.Type.ToString());
                writer.WriteStartArray("window");
                writer.WriteStringValue(Hour(scheduledBreak.Window.Start));
                writer.WriteStringValue(Hour(scheduledBreak.Window.End));
                writer.WriteEndArray();
                writer.WriteNumber("expectedMinutes", scheduledBreak.ExpectedMinutes);
                writer.WriteBoolean("punchRequired", scheduledBreak.PunchRequired);
                writer.WriteBoolean("computable", scheduledBreak.Computable);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static FlexibleSchedule? ReadFlex(JsonElement element, List<DefinitionError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new DefinitionError("flex", "\"flex\" es un objeto con la banda de entrada, el objetivo y los días."));
            return null;
        }

        var before = errors.Count;
        var fields = ScheduleDefinitionJson.Fields(element, "flex", errors);
        foreach (var name in fields.Keys.Where(static name => !FlexFields.Contains(name, StringComparer.Ordinal)))
        {
            errors.Add(new DefinitionError($"flex.{name}", "Campo desconocido."));
        }

        var band = ReadBand(fields, errors);
        var core = ReadCore(fields, band, errors);
        var daily = ReadTarget(fields, "targetDailyMinutes", FlexibleSchedule.MaxDailyTarget, "diario", errors);
        var weekly = ReadTarget(fields, "targetWeeklyMinutes", FlexibleSchedule.MaxWeeklyTarget, "semanal", errors);
        if (daily.Given && weekly.Given)
        {
            errors.Add(new DefinitionError("flex", "Lleva un solo objetivo: \"targetDailyMinutes\" (diario) o \"targetWeeklyMinutes\" (semanal), no los dos."));
        }
        else if (!daily.Given && !weekly.Given)
        {
            errors.Add(new DefinitionError("flex", "Falta el objetivo: \"targetDailyMinutes\" (diario) o \"targetWeeklyMinutes\" (semanal)."));
        }

        var days = ReadDays(fields, errors);
        var breaks = ReadBreaks(fields, band, errors);
        var notCounted = breaks?.Where(static scheduledBreak => !scheduledBreak.Computable).Sum(static scheduledBreak => scheduledBreak.ExpectedMinutes) ?? 0;
        if (errors.Count == before && (daily.Minutes ?? 0) + notCounted > ScheduleDefinitionJson.MinutesPerDay)
        {
            errors.Add(new DefinitionError("flex.breaks", "Las pausas que no computan, más el objetivo diario si lo hay, duran a lo más 24 horas."));
        }

        return errors.Count == before && band is { } bandSpan && days is not null && breaks is not null
            ? new FlexibleSchedule(bandSpan, core, Minutes(daily.Minutes), Minutes(weekly.Minutes), days, breaks)
            : null;
    }

    /// <summary>The band of entry: <c>bandEnd</c> at its first occurrence after <c>bandStart</c>.</summary>
    private static WallSpan? ReadBand(Dictionary<string, JsonElement> fields, List<DefinitionError> errors)
    {
        var start = fields.TryGetValue("bandStart", out var startElement)
            ? ScheduleDefinitionJson.Minute(startElement, "flex.bandStart", errors)
            : Missing(errors, "flex.bandStart", "Falta \"bandStart\": la hora en que se abre la banda de entrada.");
        var end = fields.TryGetValue("bandEnd", out var endElement)
            ? ScheduleDefinitionJson.Minute(endElement, "flex.bandEnd", errors)
            : Missing(errors, "flex.bandEnd", "Falta \"bandEnd\": la hora en que se cierra la banda de entrada.");
        if (start is null || end is null)
        {
            return null;
        }

        if (start == end)
        {
            errors.Add(new DefinitionError("flex.bandEnd", "La banda de entrada se cierra a una hora distinta de la que se abre."));
            return null;
        }

        return new WallSpan(start.Value, ScheduleDefinitionJson.After(end.Value, start.Value));
    }

    /// <summary>The core hours: both or neither, starting within the band, <c>coreEnd</c> at its first occurrence after <c>coreStart</c>.</summary>
    private static WallSpan? ReadCore(Dictionary<string, JsonElement> fields, WallSpan? band, List<DefinitionError> errors)
    {
        var (startGiven, start) = OptionalHour(fields, "coreStart", errors);
        var (endGiven, end) = OptionalHour(fields, "coreEnd", errors);
        if (startGiven != endGiven)
        {
            errors.Add(new DefinitionError(
                startGiven ? "flex.coreEnd" : "flex.coreStart", "Las horas núcleo llevan \"coreStart\" y \"coreEnd\", o ninguna de las dos."));
            return null;
        }

        if (start is null || end is null || band is not { } bandSpan)
        {
            return null;
        }

        var startsAt = ScheduleDefinitionJson.AtOrAfter(start.Value, bandSpan.Start);
        if (startsAt > bandSpan.End)
        {
            errors.Add(new DefinitionError("flex.coreStart", "Las horas núcleo empiezan dentro de la banda de entrada (de \"bandStart\" a \"bandEnd\")."));
            return null;
        }

        if (start == end)
        {
            errors.Add(new DefinitionError("flex.coreEnd", "Las horas núcleo terminan a una hora distinta de la que empiezan."));
            return null;
        }

        return new WallSpan(startsAt, ScheduleDefinitionJson.After(end.Value, startsAt));
    }

    /// <summary>A target: whether it is given (not left out and not null) and its minutes when they are valid.</summary>
    private static (bool Given, int? Minutes) ReadTarget(
        Dictionary<string, JsonElement> fields, string name, Duration max, string kind, List<DefinitionError> errors)
    {
        if (!fields.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return (false, null);
        }

        var maxMinutes = (int)max.TotalMinutes;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var minutes) && minutes >= 1 && minutes <= maxMinutes)
        {
            return (true, minutes);
        }

        errors.Add(new DefinitionError(
            $"flex.{name}", $"El objetivo {kind} es un número entero de minutos, de 1 a {maxMinutes.ToString("N0", CultureInfo.InvariantCulture)}."));
        return (true, null);
    }

    private static List<IsoDayOfWeek>? ReadDays(Dictionary<string, JsonElement> fields, List<DefinitionError> errors)
    {
        if (!fields.TryGetValue("days", out var element))
        {
            errors.Add(new DefinitionError("flex.days", "Falta \"days\": los días de la semana que se trabajan."));
            return null;
        }

        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() is 0 or > 7)
        {
            errors.Add(new DefinitionError("flex.days", "\"days\" es una lista de 1 a 7 días de la semana (Mon a Sun)."));
            return null;
        }

        var before = errors.Count;
        List<IsoDayOfWeek> days = [];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var path = $"flex.days[{(index++).ToString(CultureInfo.InvariantCulture)}]";
            if (item.ValueKind != JsonValueKind.String || !ScheduleDefinitionJson.DayNames.TryGetValue(item.GetString()!, out var day))
            {
                errors.Add(new DefinitionError(path, "Los días son Mon, Tue, Wed, Thu, Fri, Sat y Sun."));
            }
            else if (days.Contains(day))
            {
                errors.Add(new DefinitionError(path, "Día repetido."));
            }
            else
            {
                days.Add(day);
            }
        }

        return errors.Count == before ? days : null;
    }

    /// <summary>The breaks, read only with a valid band: each window goes at its occurrence that overlaps the 24 hours from <c>bandStart</c>.</summary>
    private static List<ScheduledBreak>? ReadBreaks(Dictionary<string, JsonElement> fields, WallSpan? band, List<DefinitionError> errors)
    {
        if (!fields.TryGetValue("breaks", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > ScheduleDefinitionJson.MaxBreaksPerDay)
        {
            errors.Add(new DefinitionError("flex.breaks", $"\"breaks\" es una lista de a lo más {ScheduleDefinitionJson.MaxBreaksPerDay} pausas."));
            return null;
        }

        if (band is not { } bandSpan)
        {
            return null;
        }

        var before = errors.Count;
        var day = new WallSpan(bandSpan.Start, bandSpan.Start + ScheduleDefinitionJson.MinutesPerDay);
        List<ScheduledBreak> breaks = [];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            if (ScheduleDefinitionJson.ReadBreak(item, $"flex.breaks[{(index++).ToString(CultureInfo.InvariantCulture)}]", day, errors) is { } scheduledBreak)
            {
                breaks.Add(scheduledBreak);
            }
        }

        return errors.Count == before ? breaks : null;
    }

    /// <summary>An optional hour: whether it is given (not left out and not null) and its minute when it is valid.</summary>
    private static (bool Given, int? Minute) OptionalHour(Dictionary<string, JsonElement> fields, string name, List<DefinitionError> errors) =>
        !fields.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null
            ? (false, null)
            : (true, ScheduleDefinitionJson.Minute(element, $"flex.{name}", errors));

    private static int? Missing(List<DefinitionError> errors, string path, string message)
    {
        errors.Add(new DefinitionError(path, message));
        return null;
    }

    private static Duration? Minutes(int? minutes) => minutes is { } value ? Duration.FromMinutes(value) : null;

    /// <summary>A wall-clock minute as <c>HH:mm</c>, whatever day it falls on.</summary>
    private static string Hour(int minute)
    {
        var ofDay = ((minute % ScheduleDefinitionJson.MinutesPerDay) + ScheduleDefinitionJson.MinutesPerDay) % ScheduleDefinitionJson.MinutesPerDay;
        return new LocalTime(ofDay / 60, ofDay % 60).ToString("HH':'mm", CultureInfo.InvariantCulture);
    }
}
