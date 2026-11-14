using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>Why a JSON document cannot be canonicalized by the restricted JCS profile.</summary>
public enum JcsErrorKind
{
    /// <summary>The text is not well-formed JSON (RFC 8259) or exceeds the maximum depth.</summary>
    InvalidJson,

    /// <summary>A number with a fraction or an exponent (floating point is not part of the profile).</summary>
    FloatingPointNumber,

    /// <summary>The literal <c>-0</c>.</summary>
    NegativeZero,

    /// <summary>An integer outside +/-(2^53 - 1).</summary>
    IntegerOutOfSafeRange,

    /// <summary>An object key with a character above U+007F.</summary>
    NonAsciiKey,

    /// <summary>Two members with the same (unescaped) name in one object.</summary>
    DuplicateKey,

    /// <summary>An unpaired UTF-16 surrogate in a string or a key.</summary>
    LoneSurrogate,

    /// <summary>A JSON value kind the profile does not know (for example an undefined element).</summary>
    UnsupportedValue,
}

/// <summary>
/// Raised when a document is outside the restricted JCS profile. <see cref="Kind"/> says why and <see cref="Path"/> where.
/// </summary>
/// <remarks>
/// Privacy (invariant 9 of CLAUDE.md): a punch envelope carries personal data (coordinates, comments, identifiers), so an
/// error NEVER repeats a value of the document. <see cref="Exception.Message"/> is built only from a fixed text per
/// <see cref="Kind"/> and from <see cref="Path"/>; no inner exception is kept either (the one of System.Text.Json quotes the
/// offending character and the key names, and would resurface in a <c>ToString()</c> written to a log). Same principle as
/// <c>JcsError</c> in <c>packages/device-keys/src/jcs.ts</c> (only <see cref="Kind"/> and <see cref="Path"/>); the path of this
/// reference is STRICTER, because the TypeScript one writes every ASCII key name as it is.
/// <para>
/// What <see cref="Path"/> contains: the path of the offending VALUE (<c>$.evidence.location.accuracyM</c>, <c>$.list[2]</c>).
/// Key names that appear in it are only those that look like schema identifiers (ASCII letters, digits and <c>_</c>, at most
/// 64 characters); any other key name is replaced by <c>&lt;key&gt;</c>. When the KEY is the problem
/// (<see cref="JcsErrorKind.NonAsciiKey"/>, <see cref="JcsErrorKind.DuplicateKey"/>, a lone surrogate in a key) the path is
/// that of the object that contains it, so the key is never echoed. Limit that remains: a hostile client can still choose
/// an identifier-shaped key name, so a consumer that logs <see cref="Path"/> of an envelope it has not validated against
/// the schema should validate first. The definitive verifier (BLK-F1-003) should compare each key with the key names of the
/// envelope schema instead of using their shape, before it writes a <see cref="Path"/> into <c>RejectedSubmission</c>.
/// </para>
/// </remarks>
public sealed class JcsException : Exception
{
    internal JcsException(JcsErrorKind kind, string path)
        : base($"{Describe(kind)} (at {path})")
    {
        Kind = kind;
        Path = path;
    }

    /// <summary>Classification of the failure.</summary>
    public JcsErrorKind Kind { get; }

    /// <summary>JSON path of the offending value, for example <c>$.evidence.location.accuracyM</c>. Never contains values.</summary>
    public string Path { get; }

    private static string Describe(JcsErrorKind kind) =>
        kind switch
        {
            JcsErrorKind.InvalidJson => "The input is not well-formed JSON or is nested too deeply.",
            JcsErrorKind.FloatingPointNumber => "A number with a fraction or an exponent is outside the profile; send it as a string.",
            JcsErrorKind.NegativeZero => "The literal -0 is outside the profile.",
            JcsErrorKind.IntegerOutOfSafeRange => "An integer outside +/-(2^53 - 1) is outside the profile; send it as a string.",
            JcsErrorKind.NonAsciiKey => "An object key is not ASCII.",
            JcsErrorKind.DuplicateKey => "An object has two members with the same name.",
            JcsErrorKind.LoneSurrogate => "A string or an object key contains an unpaired UTF-16 surrogate.",
            JcsErrorKind.UnsupportedValue => "A JSON value of an unsupported kind.",
            _ => "The input is outside the restricted JCS profile.",
        };
}

/// <summary>
/// Restricted RFC 8785 (JCS) canonicalizer of 05 section 5.3, as used for the signed punch envelope (07 section 4.3).
/// </summary>
/// <remarks>
/// SUPUESTO: this is the spike-local reference implementation. BLK-F1-003 contributes the definitive
/// <c>Jornada.Verifier.Jcs.Canonicalize</c> and BLK-F1-006 the <c>EnvelopeSignatureVerifier</c>; both must pass the same
/// golden vectors in <c>tests/vectors/envelope-v1/</c>.
/// <para>
/// Domain: ASCII keys; string, safe integer (|n| &lt;= 2^53-1), boolean, null, object and array values. No floating point,
/// no <c>-0</c>, no duplicate keys, no unpaired surrogates. Keys are sorted by UTF-16 code unit (identical to ASCII order).
/// Strings use the minimal escape set: <c>"</c>, <c>\</c> and U+0000..U+001F (short forms for backspace, tab, line feed,
/// form feed and carriage return; lowercase <c>\u00xx</c> for the rest). Everything else, including <c>&lt; &gt; &amp;</c>,
/// U+007F, U+2028, U+2029 and every non-ASCII character, is written literally. Inside that domain the output equals
/// Python's <c>json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)</c>.
/// </para>
/// <para>
/// The default System.Text.Json encoder is deliberately NOT used to write strings: it escapes non-ASCII characters.
/// </para>
/// </remarks>
public static class RestrictedJcs
{
    /// <summary>Largest integer that survives a round trip through an IEEE 754 double: 2^53 - 1.</summary>
    public const long MaxSafeInteger = 9_007_199_254_740_991;

    private const string LowerHex = "0123456789abcdef";

    /// <summary>Longest key name that is written in an error path; longer names are replaced by <see cref="RedactedKey"/>.</summary>
    private const int MaxPathKeyLength = 64;

    /// <summary>What an error path shows instead of a key name that is not identifier-shaped.</summary>
    private const string RedactedKey = "<key>";

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        MaxDepth = 64,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Canonicalizes JSON text.</summary>
    /// <exception cref="JcsException">The text is outside the restricted profile.</exception>
    public static string Canonicalize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, ParseOptions);
        }
        catch (JsonException)
        {
            // Neither the parser message nor the exception is kept: both quote the offending character and key names.
            throw new JcsException(JcsErrorKind.InvalidJson, "$");
        }
        catch (ArgumentException)
        {
            // A .NET string with an unpaired surrogate cannot be transcoded to UTF-8, which is what the parser needs.
            throw new JcsException(JcsErrorKind.LoneSurrogate, "$");
        }

        using (document)
        {
            return Canonicalize(document.RootElement);
        }
    }

    /// <summary>Canonicalizes an already parsed JSON value.</summary>
    /// <exception cref="JcsException">The value is outside the restricted profile.</exception>
    public static string Canonicalize(JsonElement element)
    {
        var builder = new StringBuilder();
        WriteValue(builder, element, "$");
        return builder.ToString();
    }

    /// <summary>The bytes that are signed and hashed: UTF-8 of the canonical text, without byte order mark.</summary>
    public static byte[] ToUtf8(string canonicalJson)
    {
        ArgumentNullException.ThrowIfNull(canonicalJson);
        return StrictUtf8.GetBytes(canonicalJson);
    }

    /// <summary>Lowercase hexadecimal SHA-256 of the UTF-8 bytes of the canonical text (the <c>jcsSha256</c> of the vectors).</summary>
    public static string Sha256Hex(string canonicalJson) =>
        Convert.ToHexStringLower(SHA256.HashData(ToUtf8(canonicalJson)));

    private static void WriteValue(StringBuilder builder, JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(builder, element, path);
                break;
            case JsonValueKind.Array:
                WriteArray(builder, element, path);
                break;
            case JsonValueKind.String:
                WriteString(builder, ReadString(element, path), path);
                break;
            case JsonValueKind.Number:
                WriteInteger(builder, element.GetRawText(), path);
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
                builder.Append("null");
                break;
            default:
                throw new JcsException(JcsErrorKind.UnsupportedValue, path);
        }
    }

    private static void WriteObject(StringBuilder builder, JsonElement element, string path)
    {
        var members = new List<KeyValuePair<string, JsonElement>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var property in element.EnumerateObject())
        {
            var name = ReadName(property, path);

            // When the KEY is the problem the error carries the path of the object that holds it, never the key itself.
            foreach (var c in name)
            {
                if (c > 0x7F)
                {
                    throw new JcsException(JcsErrorKind.NonAsciiKey, path);
                }
            }

            if (!seen.Add(name))
            {
                throw new JcsException(JcsErrorKind.DuplicateKey, path);
            }

            members.Add(new KeyValuePair<string, JsonElement>(name, property.Value));
        }

        // Ordinal comparison compares UTF-16 code units, which is the order RFC 8785 requires (and ASCII order here).
        members.Sort(static (left, right) => string.CompareOrdinal(left.Key, right.Key));

        builder.Append('{');
        for (var i = 0; i < members.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            WriteString(builder, members[i].Key, path);
            builder.Append(':');
            WriteValue(builder, members[i].Value, MemberPath(path, members[i].Key));
        }

        builder.Append('}');
    }

    private static void WriteArray(StringBuilder builder, JsonElement element, string path)
    {
        builder.Append('[');
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            WriteValue(builder, item, $"{path}[{index.ToString(CultureInfo.InvariantCulture)}]");
            index++;
        }

        builder.Append(']');
    }

    private static void WriteInteger(StringBuilder builder, string raw, string path)
    {
        if (raw.AsSpan().IndexOfAny('.', 'e', 'E') >= 0)
        {
            throw new JcsException(JcsErrorKind.FloatingPointNumber, path);
        }

        if (string.Equals(raw, "-0", StringComparison.Ordinal))
        {
            throw new JcsException(JcsErrorKind.NegativeZero, path);
        }

        if (!long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            || value > MaxSafeInteger
            || value < -MaxSafeInteger)
        {
            throw new JcsException(JcsErrorKind.IntegerOutOfSafeRange, path);
        }

        builder.Append(value.ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteString(StringBuilder builder, string value, string path)
    {
        builder.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case < ' ':
                    builder.Append("\\u00").Append(LowerHex[c >> 4]).Append(LowerHex[c & 0xF]);
                    break;
                default:
                    if (char.IsHighSurrogate(c))
                    {
                        if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                        {
                            throw LoneSurrogateAt(path);
                        }

                        builder.Append(c).Append(value[i + 1]);
                        i++;
                    }
                    else if (char.IsLowSurrogate(c))
                    {
                        throw LoneSurrogateAt(path);
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }

    private static string ReadString(JsonElement element, string path)
    {
        try
        {
            return element.GetString() ?? throw new JcsException(JcsErrorKind.UnsupportedValue, path);
        }
        catch (InvalidOperationException)
        {
            // For a string token this is only thrown when the escapes decode to an unpaired surrogate.
            throw new JcsException(JcsErrorKind.LoneSurrogate, path);
        }
    }

    private static string ReadName(JsonProperty property, string path)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            // The key is the problem, so the path is the one of the object that holds it.
            throw new JcsException(JcsErrorKind.LoneSurrogate, path);
        }
    }

    private static JcsException LoneSurrogateAt(string path) => new(JcsErrorKind.LoneSurrogate, path);

    /// <summary>
    /// Path of the member <paramref name="name"/> of the object at <paramref name="parentPath"/>. The name is written only when
    /// it looks like a schema identifier; anything else (spaces, punctuation, control characters, non-ASCII, empty or longer
    /// than <see cref="MaxPathKeyLength"/>) becomes <see cref="RedactedKey"/>, so an unexpected key name never reaches a message.
    /// </summary>
    private static string MemberPath(string parentPath, string name) =>
        string.Concat(parentPath, ".", IsIdentifierShaped(name) ? name : RedactedKey);

    private static bool IsIdentifierShaped(string name)
    {
        if (name.Length is 0 or > MaxPathKeyLength)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
