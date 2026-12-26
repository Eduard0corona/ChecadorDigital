using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Jornada.Modules.Integrity.Contracts.Ledger;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// Reads <c>items[i].envelope</c> of a batch (07 §4.2) into an <see cref="EnvelopeV1"/>, in three steps that never look at a value to decide where to
/// write it in a refusal:
/// <list type="number">
/// <item>the bytes are UTF-8 and one JSON value of at most 64 levels (else <see cref="EnvelopeErrorKind.InvalidJson"/>, whatever else is wrong);</item>
/// <item>the restricted profile of JCS (05 §5.3, ADR-021 §3), member by member in the order received: ASCII keys without repeats or lone surrogates,
/// integers only (no <c>1.0</c>, no <c>1E2</c>, no <c>-0</c>) within ±(2^53−1), strings without lone surrogates;</item>
/// <item>the schema of 07 §7 (<c>additionalProperties: false</c>, required members, types, enums, lengths, patterns and formats): <c>v</c> first, so an
/// envelope of another version says so; then, per object, a member the schema does not have, then the members in the order of 07.</item>
/// </list>
/// The canonical forms (<see cref="EnvelopeCanonicalForms"/>) come from the tree received, through the canonicalizer of the ledger
/// (<see cref="ICanonicalJson"/>, <c>Jornada.Verifier.Jcs</c>), never from the values parsed: the time the device claimed stays as it came (D50).
/// </summary>
/// <remarks>
/// The profile of step 2 is a superset of what <c>Jcs</c> refuses (it also refuses <c>-0</c>, which <c>Jcs</c> writes <c>0</c>), so the canonicalizer
/// does not refuse what this reader accepted; if it ever did, its exception propagates: a fault of the server is not a reason to reject a punch (D18).
/// </remarks>
internal static partial class EnvelopeV1Reader
{
    /// <summary>The deepest nesting accepted, the one of <c>Jornada.Verifier.Jcs</c>.</summary>
    public const int MaxDepth = 64;

    /// <summary>07 <c>Instant</c>: UTC with exactly three decimals and <c>Z</c>.</summary>
    public static InstantPattern InstantText { get; } = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private const long MaxSafeInteger = 9_007_199_254_740_991;

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = MaxDepth };

    private static readonly Shape LocationShape = new("lat", "lon", "accuracyM", "fixAt", "mocked", "approximate");

    private static readonly Shape KioskShape = new("method", "employeeNumber", "pinCipher", "cardToken");

    private static readonly Shape EvidenceShape = new(("location", LocationShape), ("qr", null), ("selfieSha256", null), ("kioskIdentification", KioskShape));

    private static readonly Shape LastSyncShape = new("serverInstant", "monotonicNs", "bootId", "timeToken");

    private static readonly Shape TimeShape = new(("deviceWallClock", null), ("monotonicNs", null), ("bootId", null), ("lastSync", LastSyncShape));

    private static readonly Shape EnvelopeShape = new(
        ("v", null),
        ("clientPunchId", null),
        ("employeeId", null),
        ("deviceId", null),
        ("deviceSeq", null),
        ("type", null),
        ("breakType", null),
        ("segmentKind", null),
        ("time", TimeShape),
        ("captureTz", null),
        ("evidence", EvidenceShape),
        ("comment", null),
        ("appVersion", null));

    /// <summary>Reads the envelope from the raw JSON of the element (<see cref="JsonMarshal.GetRawUtf8Value"/>), not from what the element parsed.</summary>
    public static bool TryRead(
        JsonElement envelope,
        ICanonicalJson canonicalJson,
        [NotNullWhen(true)] out EnvelopeV1? read,
        [NotNullWhen(false)] out EnvelopeRefusal? refusal) =>
        TryRead(JsonMarshal.GetRawUtf8Value(envelope).ToArray(), canonicalJson, out read, out refusal);

    /// <summary>Reads the envelope from its UTF-8 bytes.</summary>
    public static bool TryRead(
        ReadOnlyMemory<byte> utf8Json,
        ICanonicalJson canonicalJson,
        [NotNullWhen(true)] out EnvelopeV1? read,
        [NotNullWhen(false)] out EnvelopeRefusal? refusal)
    {
        ArgumentNullException.ThrowIfNull(canonicalJson);
        read = null;

        if (!Utf8.IsValid(utf8Json.Span))
        {
            refusal = new EnvelopeRefusal(EnvelopeErrorKind.InvalidJson, "$");
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, ParseOptions);
        }
        catch (JsonException)
        {
            // The message of the parser quotes the text around the error: it is dropped.
            refusal = new EnvelopeRefusal(EnvelopeErrorKind.InvalidJson, "$");
            return false;
        }

        JsonNode? tree;
        using (document)
        {
            var profile = new Profile();
            tree = profile.Build(document.RootElement, EnvelopeShape, "$");
            if (profile.Refusal is { } outOfProfile)
            {
                refusal = outOfProfile;
                return false;
            }
        }

        var schema = new Schema();
        read = schema.Envelope(tree, root => Canonical(root, canonicalJson));
        if (read is null)
        {
            refusal = schema.Refusal ?? throw new UnreachableException("The schema failed without a refusal.");
            return false;
        }

        refusal = null;
        return true;
    }

    // RN-007 step 0 and D50: the claimed time is the JCS of the block received, never rebuilt from what was parsed; RN-007 computes nothing here.
    private static EnvelopeCanonicalForms Canonical(JsonObject root, ICanonicalJson canonicalJson)
    {
        var claimedTimeJcs = canonicalJson.Canonicalize((JsonObject)root["time"]!);
        var envelopeJcs = canonicalJson.Canonicalize(root);
        return new EnvelopeCanonicalForms(envelopeJcs, SHA256.HashData(envelopeJcs), claimedTimeJcs, SHA256.HashData(claimedTimeJcs));
    }

    /// <summary>
    /// 07 <c>OffsetDateTime</c> (<c>format: date-time</c>): the <c>date-time</c> of RFC 3339 §5.6, with <c>T</c> and <c>Z</c> in either case, one to nine
    /// decimals (NodaTime holds nanoseconds; a longer fraction would not fit the claimed time in 06), an offset NodaTime can hold (±18:00) and no leap
    /// second. Null when <paramref name="text"/> is not one, with the kind of the failure.
    /// </summary>
    internal static OffsetDateTime? ParseDateTime(string text, out EnvelopeErrorKind failure)
    {
        failure = EnvelopeErrorKind.InvalidFormat;
        if (text.Length < 20
            || !Digits(text, 0, 4, out var year) || text[4] != '-' || !Digits(text, 5, 2, out var month) || text[7] != '-'
            || !Digits(text, 8, 2, out var day) || text[10] is not ('T' or 't')
            || !Digits(text, 11, 2, out var hour) || text[13] != ':' || !Digits(text, 14, 2, out var minute) || text[16] != ':'
            || !Digits(text, 17, 2, out var second))
        {
            return null;
        }

        var at = 19;
        var nanoseconds = 0;
        if (text[at] == '.')
        {
            var start = ++at;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                at++;
            }

            var count = at - start;
            if (count is < 1 or > 9)
            {
                return null;
            }

            nanoseconds = int.Parse(text.AsSpan(start, count), NumberStyles.None, CultureInfo.InvariantCulture);
            for (var i = count; i < 9; i++)
            {
                nanoseconds *= 10;
            }
        }

        int offsetSeconds;
        if (at == text.Length - 1 && text[at] is 'Z' or 'z')
        {
            offsetSeconds = 0;
        }
        else if (at == text.Length - 6 && text[at] is '+' or '-' && Digits(text, at + 1, 2, out var offsetHour) && text[at + 3] == ':'
            && Digits(text, at + 4, 2, out var offsetMinute) && offsetHour <= 23 && offsetMinute <= 59)
        {
            offsetSeconds = (text[at] == '-' ? -1 : 1) * ((offsetHour * 3600) + (offsetMinute * 60));
        }
        else
        {
            return null;
        }

        if (month is < 1 or > 12 || day < 1 || day > CalendarSystem.Iso.GetDaysInMonth(year, month) || hour > 23 || minute > 59 || second > 60)
        {
            return null;
        }

        failure = EnvelopeErrorKind.OutOfRange;
        if (second == 60 || Math.Abs(offsetSeconds) > Offset.MaxValue.Seconds)
        {
            return null;
        }

        var local = new LocalDate(year, month, day).At(LocalTime.FromHourMinuteSecondNanosecond(hour, minute, second, nanoseconds));
        var offset = Offset.FromSeconds(offsetSeconds);

        // 0000-01-01 east of UTC and 9999-12-31 west of it fall outside what an instant holds; RN-007 reads the instant.
        var fromMin = local.InUtc().ToInstant() - Instant.MinValue;
        var toMax = Instant.MaxValue - local.InUtc().ToInstant();
        if (Duration.FromSeconds(offsetSeconds) > fromMin || -Duration.FromSeconds(offsetSeconds) > toMax)
        {
            return null;
        }

        failure = default;
        return local.WithOffset(offset);
    }

    /// <summary>07 <c>Instant</c>: exactly <c>uuuu-MM-ddTHH:mm:ss.fffZ</c> and a real date and time. Null otherwise.</summary>
    internal static Instant? ParseInstant(string text)
    {
        if (text.Length != 24 || text[23] != 'Z' || text[19] != '.')
        {
            return null;
        }

        for (var i = 0; i < 23; i++)
        {
            var expected = i switch { 4 or 7 => '-', 10 => 'T', 13 or 16 => ':', 19 => '.', _ => '0' };
            if (expected == '0' ? !char.IsAsciiDigit(text[i]) : text[i] != expected)
            {
                return null;
            }
        }

        // NodaTime reads 24:00:00.000 as the next midnight; RFC 3339 has no hour 24, so the text must be the one the instant writes.
        var parsed = InstantText.Parse(text);
        return parsed.Success && string.Equals(InstantText.Format(parsed.Value), text, StringComparison.Ordinal) ? parsed.Value : null;
    }

    private static bool Digits(string text, int start, int count, out int value)
    {
        value = 0;
        if (start + count > text.Length)
        {
            return false;
        }

        for (var i = start; i < start + count; i++)
        {
            if (!char.IsAsciiDigit(text[i]))
            {
                return false;
            }

            value = (value * 10) + (text[i] - '0');
        }

        return true;
    }

    private static bool IsUuid(string text)
    {
        if (text.Length != 36)
        {
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var valid = i is 8 or 13 or 18 or 23 ? text[i] == '-' : char.IsAsciiDigit(text[i]) || text[i] is >= 'a' and <= 'f';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMonotonic(string text) => text.Length is >= 1 and <= 20 && text.All(char.IsAsciiDigit);

    // 07 Base64UrlSha256: ^[A-Za-z0-9_-]{43}$.
    private static bool IsSha256Text(string text) => text.Length == 43 && text.All(IsBase64UrlSymbol);

    // 07 EnvelopeEvidence.qr: ^(JQR1|JEQ1)\.[A-Za-z0-9._-]{8,120}$.
    private static bool IsQr(string text) =>
        text.Length is >= 13 and <= 125 && (text.StartsWith("JQR1.", StringComparison.Ordinal) || text.StartsWith("JEQ1.", StringComparison.Ordinal))
        && text[5..].All(static c => IsBase64UrlSymbol(c) || c == '.');

    // 07 LocationEvidence.lat: ^-?[0-9]{1,2}\.[0-9]{1,7}$ and lon: ^-?[0-9]{1,3}\.[0-9]{1,7}$.
    private static bool IsCoordinate(string text, int maxIntegerDigits)
    {
        var at = text.StartsWith('-') ? 1 : 0;
        var point = text.IndexOf('.', StringComparison.Ordinal);
        var integerDigits = point - at;
        var fractionDigits = text.Length - point - 1;
        return point > 0 && integerDigits >= 1 && integerDigits <= maxIntegerDigits && fractionDigits is >= 1 and <= 7
            && text.Substring(at, integerDigits).All(char.IsAsciiDigit) && text[(point + 1)..].All(char.IsAsciiDigit);
    }

    private static bool IsBase64UrlSymbol(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    // JSON Schema counts maxLength in code points (2020-12 §6.3.1); the profile already refused lone surrogates, so each pair is one.
    private static int CodePoints(string text) => text.Length - text.Count(char.IsHighSurrogate);

    /// <summary>The members the schema has at one place of the envelope, each with the shape of its value when it is an object.</summary>
    private sealed class Shape
    {
        private readonly Dictionary<string, Shape?> members;

        public Shape(params string[] names)
            : this([.. names.Select(static name => (name, (Shape?)null))])
        {
        }

        public Shape(params (string Name, Shape? Child)[] members) =>
            this.members = members.ToDictionary(static member => member.Name, static member => member.Child, StringComparer.Ordinal);

        public bool Has(string name) => members.ContainsKey(name);

        public Shape? Child(string name) => members.GetValueOrDefault(name);
    }
}
