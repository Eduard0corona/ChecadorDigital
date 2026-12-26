using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// The canonical text of <c>LevelsJson</c> and <c>EscalationJson</c> (06 ENT-ApprovalRoute), as <see cref="SubjectKindsJson"/> does for the kinds of a
/// delegation: <see cref="WriteLevels"/> and <see cref="WriteEscalation"/> give one text for each value, and the readers take only that text, so two texts
/// never mean the same route. Reading checks the shape and the vocabularies; whether the route is valid for its kind is <see cref="RouteRules"/>.
/// </summary>
/// <remarks>
/// <para>
/// Levels: <c>[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]</c>, with <c>"userId"</c> after the
/// assignee of a <c>SpecificUser</c> and <c>"policy"</c> after the one of a <c>PolicyReference</c>. Escalation:
/// <c>{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}</c> or
/// <c>{"mode":"NoticeOnly","notify":"HrOfScope"}</c>.
/// </para>
/// <para>
/// Each duration has the form 06 gives its field: the window in hours (<c>PT48H</c>; <c>SUPUESTO</c> (part 4h-1): a window that is not whole hours adds
/// its minutes after them, <c>PT1H30M</c>, which 06 does not fix) and the lead in whole minutes (<c>PT60M</c>, 06 ENT-ApprovalRoute; <c>PT0M</c> for
/// none). A threshold is a whole number, never negative; a user is its id in lowercase with hyphens. A reader never throws on what a column holds.
/// </para>
/// </remarks>
internal static partial class RouteJson
{
    /// <summary>
    /// The largest number of each component of a duration: six digits, what <see cref="DurationText"/> reads. A window is at most this many hours (and the
    /// minutes left), a lead at most this many minutes, so every duration <see cref="RouteRules.Validate"/> accepts is written and read back.
    /// </summary>
    public const long MaxDurationComponent = 999_999;

    private static readonly ApproverKind[] DestinationKinds = [ApproverKind.ManagerOfManager, ApproverKind.HrOfScope];

    /// <summary>Whether <see cref="WriteLevels"/> writes a threshold: a whole number from zero to <see cref="int.MaxValue"/>.</summary>
    public static bool IsWritableThreshold(decimal value) => value >= 0 && decimal.Truncate(value) == value && value <= int.MaxValue;

    /// <summary>Whether <see cref="WriteWindow"/> writes a window that the reader reads back: whole minutes, never negative, at most six digits of hours.</summary>
    public static bool IsWritableWindow(Duration duration) => IsWholeMinutes(duration) && (long)duration.TotalMinutes / 60 <= MaxDurationComponent;

    /// <summary>Whether <see cref="WriteLead"/> writes a lead that the reader reads back: whole minutes, never negative, at most six digits.</summary>
    public static bool IsWritableLead(Duration duration) => IsWholeMinutes(duration) && (long)duration.TotalMinutes <= MaxDurationComponent;

    /// <summary>The canonical text of the levels.</summary>
    /// <exception cref="ArgumentException">No level, or a threshold that is not a whole number at least zero.</exception>
    public static string WriteLevels(IReadOnlyList<ConfiguredLevel> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (levels.Count == 0)
        {
            throw new ArgumentException("A route has at least one level (06 ENT-ApprovalRoute).", nameof(levels));
        }

        return Write(writer =>
        {
            writer.WriteStartArray();
            foreach (var level in levels)
            {
                writer.WriteStartObject();
                writer.WriteNumber("level", level.Level);
                writer.WriteString("assignee", level.Assignee.ToString());
                if (level.User is { } user)
                {
                    writer.WriteString("userId", user.Value.ToString("D", CultureInfo.InvariantCulture));
                }

                if (level.Policy is { } policy)
                {
                    writer.WriteString("policy", policy);
                }

                if (level.When is { } when)
                {
                    if (!IsWritableThreshold(when.GreaterThan))
                    {
                        throw new ArgumentException("A threshold is a whole number, never negative.", nameof(levels));
                    }

                    writer.WriteStartObject("when");
                    writer.WriteStartObject(when.Fact);
                    writer.WriteNumber("gt", (long)when.GreaterThan);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        });
    }

    /// <summary>The canonical text of an escalation or a notice.</summary>
    /// <exception cref="ArgumentException">A destination or a notice that the text cannot name (a specific user, the direct manager).</exception>
    public static string WriteEscalation(EscalationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("mode", rule.Mode.ToString());
            if (rule.Mode == EscalationMode.NoticeOnly)
            {
                writer.WriteString("notify", Named(rule.Notify!, [ApproverKind.HrOfScope]));
            }
            else
            {
                writer.WriteString("window", WriteWindow(rule.Window));
                writer.WriteString("clock", rule.Clock.ToString());
                writer.WriteStartArray("destinations");
                foreach (var destination in rule.Destinations)
                {
                    writer.WriteStringValue(Named(destination, DestinationKinds));
                }

                writer.WriteEndArray();
                if (rule.LeadBeforeStart is { } lead)
                {
                    writer.WriteString("leadBeforeStart", WriteLead(lead));
                }
                else
                {
                    writer.WriteNull("leadBeforeStart");
                }
            }

            writer.WriteEndObject();
        });
    }

    /// <summary>The levels of a canonical text, or null when <paramref name="json"/> is not exactly the text <see cref="WriteLevels"/> gives for some.</summary>
    public static IReadOnlyList<ConfiguredLevel>? ReadLevels(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return ReadCanonical(json, WriteLevels, static root =>
        {
            if (root.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            List<ConfiguredLevel> levels = [];
            foreach (var element in root.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("level", out var number) || !number.TryGetByte(out var level)
                    || !Enum.TryParse<LevelAssignee>(Text(element, "assignee"), ignoreCase: false, out var assignee) || !Enum.IsDefined(assignee))
                {
                    return null;
                }

                UserId? user = Guid.TryParse(Text(element, "userId"), out var id) && id != Guid.Empty ? UserId.From(id) : null;
                RouteThreshold? when = null;
                if (element.TryGetProperty("when", out var condition))
                {
                    if (condition.ValueKind != JsonValueKind.Object || condition.EnumerateObject().SingleOrDefault() is not { Value.ValueKind: JsonValueKind.Object } fact
                        || !fact.Value.TryGetProperty("gt", out var gt) || !gt.TryGetInt64(out var value))
                    {
                        return null;
                    }

                    when = new RouteThreshold(fact.Name, value);
                }

                levels.Add(new ConfiguredLevel(level, assignee, user, Text(element, "policy"), when));
            }

            return levels;
        });
    }

    /// <summary>The escalation of a canonical text, or null when <paramref name="json"/> is not exactly the text <see cref="WriteEscalation"/> gives for one.</summary>
    public static EscalationRule? ReadEscalation(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return ReadCanonical(json, WriteEscalation, static root =>
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (Text(root, "mode") == nameof(EscalationMode.NoticeOnly))
            {
                return Text(root, "notify") == nameof(ApproverKind.HrOfScope) ? EscalationRule.NoticeOnly(new ApproverSpec(ApproverKind.HrOfScope)) : null;
            }

            if (ReadWindow(Text(root, "window")) is not { } window
                || !Enum.TryParse<EscalationClock>(Text(root, "clock"), ignoreCase: false, out var clock)
                || !root.TryGetProperty("destinations", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            List<ApproverSpec> destinations = [];
            foreach (var destination in list.EnumerateArray())
            {
                if (!Enum.TryParse<ApproverKind>(destination.ValueKind == JsonValueKind.String ? destination.GetString() : null, ignoreCase: false, out var kind)
                    || !DestinationKinds.Contains(kind))
                {
                    return null;
                }

                destinations.Add(new ApproverSpec(kind));
            }

            var lead = root.TryGetProperty("leadBeforeStart", out var leadText) && leadText.ValueKind == JsonValueKind.String ? ReadLead(leadText.GetString()) : null;
            return new EscalationRule(window, clock, destinations, lead);
        });
    }

    /// <summary>A window in its canonical form: hours, then the minutes that are left (<c>PT48H</c>, <c>PT1H30M</c>, <c>PT0M</c>).</summary>
    /// <exception cref="ArgumentException">A negative duration, one that is not whole minutes, or more than six digits of hours.</exception>
    public static string WriteWindow(Duration duration)
    {
        if (!IsWritableWindow(duration))
        {
            throw new ArgumentException("A window of a route is whole minutes, never negative, and at most six digits of hours.", nameof(duration));
        }

        var minutes = WholeMinutes(duration);
        var (hours, rest) = (minutes / 60, minutes % 60);
        var text = new StringBuilder("PT");
        if (hours > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{hours}H");
        }

        if (rest > 0 || hours == 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{rest}M");
        }

        return text.ToString();
    }

    /// <summary>A lead before the start in its canonical form: whole minutes (<c>PT60M</c>, as 06 writes it; <c>PT0M</c>).</summary>
    /// <exception cref="ArgumentException">A negative duration, one that is not whole minutes, or more than six digits.</exception>
    public static string WriteLead(Duration duration) =>
        IsWritableLead(duration)
            ? string.Create(CultureInfo.InvariantCulture, $"PT{WholeMinutes(duration)}M")
            : throw new ArgumentException("A lead of a route is whole minutes, never negative, and at most six digits.", nameof(duration));

    private static bool IsWholeMinutes(Duration duration) => duration >= Duration.Zero && duration.SubsecondNanoseconds == 0 && duration.Seconds == 0;

    private static long WholeMinutes(Duration duration)
    {
        if (!IsWholeMinutes(duration))
        {
            throw new ArgumentException("A duration of a route is whole minutes, never negative.", nameof(duration));
        }

        return (long)duration.TotalMinutes;
    }

    private static Duration? ReadWindow(string? text) => ReadDuration(text, WriteWindow);

    private static Duration? ReadLead(string? text) => ReadDuration(text, WriteLead);

    private static Duration? ReadDuration(string? text, Func<Duration, string> canonical)
    {
        if (text is null || DurationText().Match(text) is not { Success: true } match)
        {
            return null;
        }

        var hours = match.Groups["h"].Success ? long.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture) : 0;
        var minutes = match.Groups["m"].Success ? long.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        var duration = Duration.FromMinutes((hours * 60) + minutes);
        return canonical(duration) == text ? duration : null;
    }

    // At most six digits each: anything longer is not a duration of a route, and it never overflows.
    [GeneratedRegex(@"^PT(?:(?<h>[0-9]{1,6})H)?(?:(?<m>[0-9]{1,6})M)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex DurationText();

    private static string Named(ApproverSpec spec, ApproverKind[] allowed) =>
        allowed.Contains(spec.Kind) ? spec.Kind.ToString() : throw new ArgumentException($"{spec.Kind} is not named in EscalationJson.", nameof(spec));

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // Reads what the text says and keeps it only when writing it again gives the same text: another order, spacing, escapes, case, repeated or unknown
    // properties all fail the comparison. Any exception of the reading (a text that is not JSON, a lone surrogate, a value the types refuse) is null.
    private static T? ReadCanonical<T>(string json, Func<T, string> write, Func<JsonElement, T?> read)
        where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement) is { } value && string.Equals(write(value), json, StringComparison.Ordinal) ? value : null;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
