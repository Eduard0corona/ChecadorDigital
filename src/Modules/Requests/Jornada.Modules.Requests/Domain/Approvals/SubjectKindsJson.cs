using System.Collections.Frozen;
using System.Text;
using System.Text.Json;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// The canonical text of <c>SubjectKindsJson</c> (06 ENT-ApprovalDelegation): the kinds a delegation covers (RN-202) as a JSON array of the names of
/// <see cref="RouteSubjectKind"/> (the values of <c>SubjectKind</c> of 06 ENT-ApprovalRoute), each once, in ordinal order, exactly as written in the enum
/// and with nothing else: <c>["LateArrivalPermission","Vacation"]</c>. Pure: no clock, no database (BLK-F2-004 part 4b).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 4b): the order is the ordinal order of the names, not the order of the enum, so a kind added anywhere in the enum leaves every
/// stored text as it was. Reading is strict: only the text <see cref="Write"/> gives is read, so two texts never mean the same kinds and a row edited
/// by hand (another order, case, spacing, an escape, a repeated or unknown kind, a number, a lone surrogate) is refused instead of read as something close
/// to it; reading never throws on what a column holds.
/// </remarks>
internal static class SubjectKindsJson
{
    private static readonly FrozenDictionary<string, RouteSubjectKind> KindsByName =
        Enum.GetValues<RouteSubjectKind>().ToFrozenDictionary(static kind => kind.ToString(), StringComparer.Ordinal);

    /// <summary>The canonical text of <paramref name="kinds"/>, with each kind once whatever the order or the repetitions it comes in.</summary>
    /// <exception cref="ArgumentException">No kind (a delegation covers at least one, RN-202), or a value that is not a kind of the enum.</exception>
    public static string Write(IEnumerable<RouteSubjectKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var kind in kinds)
        {
            if (!Enum.IsDefined(kind))
            {
                throw new ArgumentException($"{(int)kind} is not a kind of a route (06 ENT-ApprovalRoute SubjectKind).", nameof(kinds));
            }

            names.Add(kind.ToString());
        }

        if (names.Count == 0)
        {
            throw new ArgumentException("A delegation covers at least one kind (RN-202).", nameof(kinds));
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var name in names)
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>The kinds of a canonical text, or null when <paramref name="json"/> is not exactly the text <see cref="Write"/> gives for some kinds.</summary>
    public static IReadOnlySet<RouteSubjectKind>? Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            // ArgumentException: a text that is not well-formed UTF-16 (a lone surrogate written by hand in the nvarchar column) cannot be parsed.
            return null;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var kinds = new HashSet<RouteSubjectKind>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String || KindOf(element) is not { } kind || !kinds.Add(kind))
                {
                    return null;
                }
            }

            return kinds.Count > 0 && string.Equals(Write(kinds), json, StringComparison.Ordinal) ? kinds.ToFrozenSet() : null;
        }
    }

    // The kind the string names, or null: a lone surrogate, escaped (["\uD800"]), is valid JSON whose string has no UTF-16 form, and decoding it throws
    // instead of giving a text (MINOR of the review of #472).
    private static RouteSubjectKind? KindOf(JsonElement element)
    {
        string name;
        try
        {
            name = element.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        return KindsByName.TryGetValue(name, out var kind) ? kind : null;
    }
}
