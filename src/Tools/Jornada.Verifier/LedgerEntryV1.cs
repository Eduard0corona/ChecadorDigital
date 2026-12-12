using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// The envelope of an entry of <c>jornada-ledger/v1</c> (05 §5.3, 06 §5.3):
/// <c>{"v":1,"tenant","employer","employee","seq","type","source","recordedAt","body"}</c>. The body depends on the type (06 §5.3) and is never read
/// here: the chain proves the bytes, whatever they say.
/// </summary>
/// <param name="Tenant">The tenant.</param>
/// <param name="Employer">The employer in force for the employee when the fact was recorded (the leaf of the daily root, 05 §5.6).</param>
/// <param name="Employee">The owner of the chain.</param>
/// <param name="Seq">1..n without gaps: the order in which the server recorded the facts, not the hour of each fact (05 §5.5).</param>
/// <param name="Type">The kind of fact (<c>PunchRecorded</c>…, <see cref="LedgerEntryTypes"/>).</param>
/// <param name="Source">The id of the fact (<c>Punch.Id</c>, the id of the event…).</param>
/// <param name="RecordedAt">When the server recorded it, as the canonical form writes it.</param>
public sealed partial record LedgerEntryV1(Guid Tenant, Guid Employer, Guid Employee, long Seq, string Type, Guid Source, string RecordedAt)
{
    private static readonly string[] Keys = ["body", "employee", "employer", "recordedAt", "seq", "source", "tenant", "type", "v"];

    /// <summary>
    /// The canonical bytes of a new entry with its <paramref name="body"/>. The body holds no personal data in clear (05 §5.3): free text,
    /// coordinates and IPs go only as salted commitments.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seq"/> is below 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="type"/> is not a name of a type, or the body wraps a .NET object (<see cref="Jcs.Canonicalize(JsonNode)"/>).</exception>
    /// <exception cref="CanonicalJsonException">The body holds something the canonical form refuses.</exception>
    public static byte[] Canonicalize(
        Guid tenant, Guid employer, Guid employee, long seq, string type, Guid source, DateTimeOffset recordedAt, JsonObject body)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(seq, 1);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(body);
        if (!TypeName().IsMatch(type))
        {
            throw new ArgumentException("A type is a name of ASCII letters and digits of at most 32 characters.", nameof(type));
        }

        // Before the clone: cloning writes a wrapped .NET object to JSON, so what the check refuses would reach it already rewritten. The body is level 2.
        Jcs.RefuseWhatWritingWouldChange(body, depth: 2);
        var entry = new JsonObject
        {
            ["v"] = LedgerV1.Version,
            ["tenant"] = LedgerV1.FormatId(tenant),
            ["employer"] = LedgerV1.FormatId(employer),
            ["employee"] = LedgerV1.FormatId(employee),
            ["seq"] = seq,
            ["type"] = type,
            ["source"] = LedgerV1.FormatId(source),
            ["recordedAt"] = LedgerV1.FormatInstant(recordedAt),
            ["body"] = body.DeepClone(),
        };
        return Jcs.Canonicalize(entry);
    }

    /// <summary>The envelope of an entry, read from its canonical bytes.</summary>
    /// <exception cref="LedgerFormatException">The bytes are not an entry of version 1: other keys, another version, an id that is not a lowercase UUID,
    /// a <c>seq</c> below 1, a type that is not a name, an instant not in the canonical format or a body that is not an object.</exception>
    public static LedgerEntryV1 Parse(ReadOnlyMemory<byte> canonicalBytes)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(canonicalBytes);
        }
        catch (JsonException exception)
        {
            throw new LedgerFormatException("The entry is not JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new LedgerFormatException("An entry is a JSON object.");
            }

            var names = root.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).ToArray();
            if (!names.SequenceEqual(Keys, StringComparer.Ordinal))
            {
                throw new LedgerFormatException("An entry has exactly the keys v, tenant, employer, employee, seq, type, source, recordedAt and body.");
            }

            if (Integer(root, "v") != LedgerV1.Version)
            {
                throw new LedgerFormatException("The entry is not of version 1.");
            }

            var seq = Integer(root, "seq");
            if (seq < 1)
            {
                throw new LedgerFormatException("The seq of an entry starts at 1.");
            }

            var type = Text(root, "type");
            if (!TypeName().IsMatch(type))
            {
                throw new LedgerFormatException("The type of an entry is a name of ASCII letters and digits.");
            }

            var recordedAt = Text(root, "recordedAt");
            if (!IsInstant(recordedAt))
            {
                throw new LedgerFormatException("The recordedAt of an entry is RFC 3339 in UTC with milliseconds.");
            }

            if (root.GetProperty("body").ValueKind != JsonValueKind.Object)
            {
                throw new LedgerFormatException("The body of an entry is an object.");
            }

            return new LedgerEntryV1(Id(root, "tenant"), Id(root, "employer"), Id(root, "employee"), seq, type, Id(root, "source"), recordedAt);
        }
    }

    /// <summary>Whether a text is an instant as the canonical form writes it (<see cref="LedgerV1.FormatInstant"/>), on a day that exists.</summary>
    internal static bool IsInstant(string text) =>
        Instant().IsMatch(text)
        && DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _);

    private static long Integer(JsonElement root, string name)
    {
        var value = root.GetProperty(name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : throw new LedgerFormatException($"The {name} of an entry is an integer.");
    }

    private static string Text(JsonElement root, string name)
    {
        var value = root.GetProperty(name);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new LedgerFormatException($"The {name} of an entry is a string.");
    }

    private static Guid Id(JsonElement root, string name)
    {
        var text = Text(root, name);
        return LowercaseUuid().IsMatch(text)
            ? Guid.ParseExact(text, "D")
            : throw new LedgerFormatException($"The {name} of an entry is a UUID in lowercase.");
    }

    // \z and never $: in .NET, $ also matches before a final \n, so "X\n" would pass for "X" (and Guid.ParseExact trims it), while the reference
    // verifier (re.fullmatch) refuses it. Two verifiers must give the same verdict on the same bytes (TST-044).
    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z", RegexOptions.CultureInvariant)]
    internal static partial Regex LowercaseUuid();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TypeName();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}Z\z", RegexOptions.CultureInvariant)]
    internal static partial Regex Instant();
}

/// <summary>
/// The types of entry of version 1 (05 §5.2, 06 §5.3). A new type is compatible with <c>v:1</c> (the type is a string of the canonical body, as
/// <c>PunchAnnotationAdded</c> was), so a verifier never refuses an entry for its type; the database is what keeps the list closed
/// (<c>CK_LedgerEntry_EntryType</c>).
/// </summary>
public static class LedgerEntryTypes
{
    /// <summary>A punch was recorded.</summary>
    public const string PunchRecorded = "PunchRecorded";

    /// <summary>An attempt that was not recorded as a punch (RF-MAR-001 CA3).</summary>
    public const string PunchAttemptRecorded = "PunchAttemptRecorded";

    /// <summary>The status of a punch changed (an added event, never an edit).</summary>
    public const string PunchStatusChanged = "PunchStatusChanged";

    /// <summary>A risk signal was added to a punch.</summary>
    public const string PunchSignalAdded = "PunchSignalAdded";

    /// <summary>The worker annotated a punch without changing it (D30).</summary>
    public const string PunchAnnotationAdded = "PunchAnnotationAdded";

    /// <summary>A correction was proposed.</summary>
    public const string CorrectionProposed = "CorrectionProposed";

    /// <summary>Someone responded to a correction.</summary>
    public const string CorrectionResponded = "CorrectionResponded";

    /// <summary>The employer resolved a correction.</summary>
    public const string CorrectionResolved = "CorrectionResolved";

    /// <summary>The worker answered a weekly summary.</summary>
    public const string TimesheetAcknowledged = "TimesheetAcknowledged";

    /// <summary>The worker accepted an agreement.</summary>
    public const string AgreementAccepted = "AgreementAccepted";

    /// <summary>A consent was recorded.</summary>
    public const string ConsentRecorded = "ConsentRecorded";

    /// <summary>The eleven types of version 1, in the order of 06.</summary>
    public static IReadOnlyList<string> V1 { get; } =
    [
        PunchRecorded, PunchAttemptRecorded, PunchStatusChanged, PunchSignalAdded, PunchAnnotationAdded, CorrectionProposed, CorrectionResponded,
        CorrectionResolved, TimesheetAcknowledged, AgreementAccepted, ConsentRecorded,
    ];
}

/// <summary>Bytes that are not an entry of <c>jornada-ledger/v1</c>.</summary>
public sealed class LedgerFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public LedgerFormatException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public LedgerFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public LedgerFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
