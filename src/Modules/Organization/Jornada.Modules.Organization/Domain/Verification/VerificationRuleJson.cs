using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.Organization.Domain.Verification;

/// <summary>A reason why a rule was refused, with the path of the field (<c>byWorkMode.OnSite.default.allOf[0].anyOf[1]</c>).</summary>
/// <param name="Path">The path of the field inside the rule; empty for the whole text.</param>
/// <param name="Message">What is wrong, for the person who wrote it.</param>
internal sealed record RuleError(string Path, string Message);

/// <summary>The rule that was read, or the reasons why it was refused (never both).</summary>
/// <param name="Definition">The rule, or null when it was refused.</param>
/// <param name="Errors">The reasons, empty when it was read.</param>
internal sealed record VerificationRuleReading(VerificationRuleDefinition? Definition, IReadOnlyList<RuleError> Errors);

/// <summary>
/// Reads and writes <c>ExpressionJson</c> of a rule of verification (06 ENT-VerificationRule, RF-VER-010, RN-141):
/// <c>{"byWorkMode":{"OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]},
/// "ClockOut":{"allOf":[{"anyOf":["RotatingQr","Geofence"]}]}},"Remote":{…},"Field":{…}}}</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The three effective modes (RN-140) are required: a rule says what it asks on any day, since a hybrid worker takes the variant of the kind of
/// their day (RF-VER-010 CA2). <c>Hybrid</c> is not an effective mode and is refused.</item>
/// <item>Each mode has its <c>allowedChannels</c> (one at least, each once), its <c>default</c> and, optionally, a variant for <c>ClockIn</c>,
/// <c>ClockOut</c>, <c>BreakStart</c> or <c>BreakEnd</c> (RN-141). 06 puts <c>allowedChannels</c> next to <c>byWorkMode</c>; see the <c>SUPUESTO</c> of
/// <see cref="VerificationRuleDefinition"/>.</item>
/// <item>A requirement is <c>{"allOf":[{"anyOf":[…]}]}</c>: each group names one method at least, each once, and <c>allOf</c> may be empty (no method).</item>
/// <item>Phase 2 is refused with its reason: the face verification (D11; PRV-037, biometrics off and not available) and the punch assisted by a supervisor
/// (06 ENT-Punch).</item>
/// <item>Unknown or repeated fields are refused, as is any value of another type.</item>
/// </list>
/// </remarks>
internal static class VerificationRuleJson
{
    /// <summary>The most groups of a requirement.</summary>
    public const int MaxGroups = 5;

    private const string ByWorkMode = "byWorkMode";

    private const string AllowedChannels = "allowedChannels";

    private const string Default = "default";

    private const string AllOf = "allOf";

    private const string AnyOf = "anyOf";

    private static readonly FrozenDictionary<string, RuleWorkMode> Modes =
        Enum.GetValues<RuleWorkMode>().ToFrozenDictionary(static mode => mode.ToString(), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, RulePunchType> PunchTypes =
        Enum.GetValues<RulePunchType>().ToFrozenDictionary(static type => type.ToString(), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, PunchChannel> Channels =
        Enum.GetValues<PunchChannel>().ToFrozenDictionary(static channel => channel.ToString(), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, VerificationMethod> Methods =
        Enum.GetValues<VerificationMethod>().ToFrozenDictionary(static method => method.ToString(), StringComparer.Ordinal);

    /// <summary>Reads a rule from its text, or says every reason why it is refused.</summary>
    public static VerificationRuleReading Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 10 });
        }
        catch (JsonException)
        {
            return new VerificationRuleReading(null, [new RuleError(string.Empty, "La regla no es un JSON válido.")]);
        }

        using (document)
        {
            return Read(document.RootElement);
        }
    }

    /// <summary>Reads a rule, or says every reason why it is refused.</summary>
    public static VerificationRuleReading Read(JsonElement root)
    {
        List<RuleError> errors = [];
        Dictionary<RuleWorkMode, ModeRequirement> modes = [];
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new VerificationRuleReading(null, [new RuleError(string.Empty, "La regla es un objeto con \"byWorkMode\".")]);
        }

        var fields = Fields(root, string.Empty, errors);
        foreach (var name in fields.Keys.Where(static name => name != ByWorkMode))
        {
            errors.Add(new RuleError(name, "Campo desconocido."));
        }

        if (!fields.TryGetValue(ByWorkMode, out var byWorkMode))
        {
            errors.Add(new RuleError(ByWorkMode, "Falta \"byWorkMode\": lo que pide la regla en cada modalidad del día (OnSite, Remote y Field)."));
        }
        else if (byWorkMode.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new RuleError(ByWorkMode, "\"byWorkMode\" es un objeto con OnSite, Remote y Field."));
        }
        else
        {
            foreach (var (name, element) in Fields(byWorkMode, ByWorkMode, errors))
            {
                var path = $"{ByWorkMode}.{name}";
                if (!Modes.TryGetValue(name, out var mode))
                {
                    errors.Add(new RuleError(path, name == "Hybrid"
                        ? "Hybrid no es una modalidad del día: un híbrido toma la variante del tipo de su día (OnSite o Remote)."
                        : "La modalidad es OnSite, Remote o Field."));
                }
                else if (ReadMode(element, path, errors) is { } requirement)
                {
                    modes[mode] = requirement;
                }
            }

            foreach (var mode in Enum.GetValues<RuleWorkMode>().Where(mode => !modes.ContainsKey(mode) && !fields[ByWorkMode].TryGetProperty(mode.ToString(), out _)))
            {
                errors.Add(new RuleError($"{ByWorkMode}.{mode}", "Falta la modalidad: la regla dice qué pide en OnSite, Remote y Field."));
            }
        }

        return errors.Count > 0
            ? new VerificationRuleReading(null, errors)
            : new VerificationRuleReading(new VerificationRuleDefinition(modes[RuleWorkMode.OnSite], modes[RuleWorkMode.Remote], modes[RuleWorkMode.Field]), []);
    }

    /// <summary>The text of a rule, always in the same order (modes, then channels, default and the variants by type), so equal rules write equal text.</summary>
    public static string Write(VerificationRuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartObject(ByWorkMode);
            foreach (var mode in Enum.GetValues<RuleWorkMode>())
            {
                var requirement = definition.For(mode);
                writer.WriteStartObject(mode.ToString());
                writer.WriteStartArray(AllowedChannels);
                foreach (var channel in requirement.Channels)
                {
                    writer.WriteStringValue(channel.ToString());
                }

                writer.WriteEndArray();
                WriteRequirement(writer, Default, requirement.Default);
                foreach (var type in Enum.GetValues<RulePunchType>().Where(requirement.ByPunchType.ContainsKey))
                {
                    WriteRequirement(writer, type.ToString(), requirement.ByPunchType[type]);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteRequirement(Utf8JsonWriter writer, string name, MethodRequirement requirement)
    {
        writer.WriteStartObject(name);
        writer.WriteStartArray(AllOf);
        foreach (var group in requirement.AllOf)
        {
            writer.WriteStartObject();
            writer.WriteStartArray(AnyOf);
            foreach (var method in group)
            {
                writer.WriteStringValue(method.ToString());
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static ModeRequirement? ReadMode(JsonElement element, string path, List<RuleError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new RuleError(path, "Una modalidad es un objeto con \"allowedChannels\" y \"default\"."));
            return null;
        }

        var before = errors.Count;
        var fields = Fields(element, path, errors);
        IReadOnlyList<PunchChannel>? channels = null;
        MethodRequirement? fallback = null;
        Dictionary<RulePunchType, MethodRequirement> byType = [];
        foreach (var (name, value) in fields)
        {
            var field = $"{path}.{name}";
            if (name == AllowedChannels)
            {
                channels = ReadChannels(value, field, errors);
            }
            else if (name == Default)
            {
                fallback = ReadRequirement(value, field, errors);
            }
            else if (PunchTypes.TryGetValue(name, out var type))
            {
                if (ReadRequirement(value, field, errors) is { } variant)
                {
                    byType[type] = variant;
                }
            }
            else
            {
                errors.Add(new RuleError(field, "Campo desconocido: una modalidad lleva allowedChannels, default y, si hace falta, ClockIn, ClockOut, BreakStart o BreakEnd."));
            }
        }

        if (!fields.ContainsKey(AllowedChannels))
        {
            errors.Add(new RuleError($"{path}.{AllowedChannels}", "Faltan los canales permitidos."));
        }

        if (!fields.ContainsKey(Default))
        {
            errors.Add(new RuleError($"{path}.{Default}", "Faltan los métodos de los marcajes sin variante propia (\"default\")."));
        }

        return errors.Count == before && channels is not null && fallback is not null ? new ModeRequirement(channels, fallback, byType.ToFrozenDictionary()) : null;
    }

    private static List<PunchChannel>? ReadChannels(JsonElement element, string path, List<RuleError> errors)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new RuleError(path, "Los canales van en una lista: App, Kiosk o Web."));
            return null;
        }

        var before = errors.Count;
        List<PunchChannel> channels = [];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var itemPath = $"{path}[{index++}]";
            if (item.ValueKind != JsonValueKind.String || !Channels.TryGetValue(item.GetString()!, out var channel))
            {
                errors.Add(new RuleError(itemPath, "El canal es App, Kiosk o Web."));
            }
            else if (channel == PunchChannel.SupervisorAssisted)
            {
                errors.Add(new RuleError(itemPath, "El marcaje asistido por un supervisor llega en la fase 2: el canal es App, Kiosk o Web."));
            }
            else if (channels.Contains(channel))
            {
                errors.Add(new RuleError(itemPath, "El canal está repetido."));
            }
            else
            {
                channels.Add(channel);
            }
        }

        if (index == 0)
        {
            errors.Add(new RuleError(path, "Permite al menos un canal: sin canales nadie podría marcar en esa modalidad."));
        }

        return errors.Count == before ? channels : null;
    }

    private static MethodRequirement? ReadRequirement(JsonElement element, string path, List<RuleError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new RuleError(path, "Los métodos van como {\"allOf\":[{\"anyOf\":[…]}]}."));
            return null;
        }

        var before = errors.Count;
        var fields = Fields(element, path, errors);
        foreach (var name in fields.Keys.Where(static name => name != AllOf))
        {
            errors.Add(new RuleError($"{path}.{name}", "Campo desconocido."));
        }

        if (!fields.TryGetValue(AllOf, out var allOf))
        {
            errors.Add(new RuleError($"{path}.{AllOf}", "Falta \"allOf\": los grupos de métodos (una lista vacía si no pide ninguno)."));
            return null;
        }

        if (allOf.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new RuleError($"{path}.{AllOf}", "\"allOf\" es una lista de grupos {\"anyOf\":[…]}."));
            return null;
        }

        if (allOf.GetArrayLength() > MaxGroups)
        {
            errors.Add(new RuleError($"{path}.{AllOf}", $"Una regla lleva a lo más {MaxGroups} grupos de métodos."));
            return null;
        }

        List<IReadOnlyList<VerificationMethod>> groups = [];
        var index = 0;
        foreach (var group in allOf.EnumerateArray())
        {
            if (ReadGroup(group, $"{path}.{AllOf}[{index++}]", errors) is { } methods)
            {
                groups.Add(methods);
            }
        }

        return errors.Count == before ? new MethodRequirement(groups) : null;
    }

    private static List<VerificationMethod>? ReadGroup(JsonElement element, string path, List<RuleError> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new RuleError(path, "Un grupo es {\"anyOf\":[…]}: basta con que pase uno de sus métodos."));
            return null;
        }

        var before = errors.Count;
        var fields = Fields(element, path, errors);
        foreach (var name in fields.Keys.Where(static name => name != AnyOf))
        {
            errors.Add(new RuleError($"{path}.{name}", "Campo desconocido."));
        }

        if (!fields.TryGetValue(AnyOf, out var anyOf) || anyOf.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new RuleError($"{path}.{AnyOf}", "Un grupo lleva \"anyOf\": la lista de sus métodos."));
            return null;
        }

        List<VerificationMethod> methods = [];
        var index = 0;
        foreach (var item in anyOf.EnumerateArray())
        {
            var itemPath = $"{path}.{AnyOf}[{index++}]";
            if (item.ValueKind != JsonValueKind.String || !Methods.TryGetValue(item.GetString()!, out var method))
            {
                errors.Add(new RuleError(itemPath, "El método es RotatingQr, Geofence, FreeLocation, WebIp o SelfieEvidence."));
            }
            else if (method == VerificationMethod.FaceVerification)
            {
                errors.Add(new RuleError(itemPath, "La verificación facial llega en la fase 2 (D11): en el MVP la foto es solo evidencia (SelfieEvidence)."));
            }
            else if (methods.Contains(method))
            {
                errors.Add(new RuleError(itemPath, "El método está repetido en el grupo."));
            }
            else
            {
                methods.Add(method);
            }
        }

        if (index == 0)
        {
            errors.Add(new RuleError($"{path}.{AnyOf}", "Un grupo nombra al menos un método; para no pedir ninguno, deja \"allOf\" vacía."));
        }

        return errors.Count == before ? methods : null;
    }

    private static Dictionary<string, JsonElement> Fields(JsonElement element, string path, List<RuleError> errors)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!fields.TryAdd(property.Name, property.Value))
            {
                errors.Add(new RuleError(path.Length == 0 ? property.Name : $"{path}.{property.Name}", "Campo repetido."));
            }
        }

        return fields;
    }
}
