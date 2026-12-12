using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace Jornada.Verifier;

/// <summary>
/// The canonical JSON of <c>jornada-ledger/v1</c> (05 §5.3): RFC 8785 (JCS) restricted to ASCII keys and to strings, integers in the safe range
/// ±(2⁵³−1), booleans, null, objects and arrays. Without floating-point numbers, JCS gives the same bytes as Python's
/// <c>json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)</c>, which is what lets a verifier of a few lines check the chain
/// without this library (the reference verifier of <c>tests/Jornada.Verifier.Tests/python</c>).
/// </summary>
/// <remarks>
/// What JCS fixes and this writes: no whitespace; the members of an object sorted by their keys (ordinal, which for ASCII keys is the order of UTF-16
/// code units that RFC 8785 §3.2.3 asks for); strings escaped only where JSON requires it (<c>"</c>, <c>\</c> and the control characters, with the short
/// forms <c>\b \t \n \f \r</c> and <c>\u00xx</c> in lowercase hex for the rest), everything else as UTF-8; integers in decimal without a sign for zero.
/// What the restriction refuses, so that two implementations can never disagree: any number with a fraction or an exponent (even <c>1.0</c>), an
/// integer outside the safe range, a key that is not ASCII, a key repeated in one object, a string with a lone surrogate and a nesting deeper than
/// <see cref="MaxDepth"/>.
/// </remarks>
public static class Jcs
{
    /// <summary>The largest integer the canonical form admits, 2⁵³−1 (larger values, such as monotonic nanoseconds, travel as strings).</summary>
    public const long MaxSafeInteger = 9_007_199_254_740_991;

    /// <summary>
    /// The deepest nesting the canonical form admits: 64 objects or arrays one inside the other, counting the outermost (the envelope of an entry is
    /// level 1 and its body level 2). A deeper text is refused as <see cref="CanonicalJsonError.InvalidJson"/>, as the reference verifier does.
    /// </summary>
    public const int MaxDepth = 64;

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxDepth,
    };

    /// <summary>The canonical UTF-8 bytes of a JSON text.</summary>
    /// <exception cref="CanonicalJsonException">The text is not JSON, or it holds a value the restricted form refuses.</exception>
    public static byte[] Canonicalize(ReadOnlyMemory<byte> utf8Json)
    {
        // The reader leaves invalid UTF-8 inside a string for later; the text is refused here as a whole, as the reference verifier does.
        if (!Utf8.IsValid(utf8Json.Span))
        {
            throw new CanonicalJsonException(CanonicalJsonError.InvalidJson, "The text is not UTF-8.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, ParseOptions);
        }
        catch (JsonException exception)
        {
            throw new CanonicalJsonException(CanonicalJsonError.InvalidJson, "The text is not JSON.", exception);
        }

        using (document)
        {
            var builder = new StringBuilder(utf8Json.Length);
            Write(document.RootElement, builder);
            return Encoding.UTF8.GetBytes(builder.ToString());
        }
    }

    /// <summary>
    /// The canonical UTF-8 bytes of a JSON value built in memory with <see cref="JsonObject"/>, <see cref="JsonArray"/> and values that are a
    /// <see cref="string"/>, a <see cref="char"/>, a <see cref="bool"/>, an integer type (<see cref="long"/>, <see cref="int"/>…) or a
    /// <see cref="JsonElement"/>. A <see cref="double"/>, <see cref="float"/>, <see cref="decimal"/> or <see cref="Half"/> is refused even when it is
    /// whole, because <c>1.0</c> would be written <c>1</c> and the value would silently stop being what the caller built; any other .NET object (a DTO, a
    /// collection, a <see cref="Guid"/>…) is refused because its text would be whatever the serializer makes of it.
    /// </summary>
    /// <exception cref="CanonicalJsonException">The value holds something the restricted form refuses.</exception>
    /// <exception cref="ArgumentException">A value wraps a .NET object that is not one of the admitted primitives.</exception>
    public static byte[] Canonicalize(JsonNode? value)
    {
        RefuseWhatWritingWouldChange(value, depth: 1);
        return Canonicalize(Encoding.UTF8.GetBytes(value is null ? "null" : value.ToJsonString()));
    }

    /// <summary>Whether <paramref name="utf8Json"/> is already exactly its canonical form (what a verifier asks of the stored bytes of an entry).</summary>
    public static bool IsCanonical(ReadOnlyMemory<byte> utf8Json)
    {
        try
        {
            return Canonicalize(utf8Json).AsSpan().SequenceEqual(utf8Json.Span);
        }
        catch (CanonicalJsonException)
        {
            return false;
        }
    }

    // A value built in memory is written to text and the text is canonicalized, so what writing would silently change is refused before, from a closed
    // list of what is admitted: a number of a floating-point type (1.0 would come back as 1), a string with a lone surrogate (the default encoder writes
    // U+FFFD instead, and the entry would seal another text), any other .NET object (written however the serializer writes it) and a nesting deeper than
    // MaxDepth (the reason a parse of its text gives, InvalidJson). Values read from a JsonElement are written as they were read, and the parse of their
    // text checks them.
    internal static void RefuseWhatWritingWouldChange(JsonNode? node, int depth)
    {
        if (node is JsonObject or JsonArray && depth > MaxDepth)
        {
            throw new CanonicalJsonException(CanonicalJsonError.InvalidJson, $"The value is nested deeper than {MaxDepth} levels.");
        }

        switch (node)
        {
            case JsonObject members:
                foreach (var member in members)
                {
                    RefuseWhatWritingWouldChange(member.Value, depth + 1);
                }

                break;
            case JsonArray items:
                foreach (var item in items)
                {
                    RefuseWhatWritingWouldChange(item, depth + 1);
                }

                break;
            case JsonValue value when !value.TryGetValue<JsonElement>(out _):
                RefuseWhatWritingWouldChange(value);
                break;
        }
    }

    private static void RefuseWhatWritingWouldChange(JsonValue value)
    {
        if (value.TryGetValue<string>(out var text))
        {
            RefuseLoneSurrogates(text);
            return;
        }

        if (value.TryGetValue<char>(out var character))
        {
            if (char.IsSurrogate(character))
            {
                throw new CanonicalJsonException(CanonicalJsonError.LoneSurrogate, "A string holds a lone surrogate.");
            }

            return;
        }

        if (value.TryGetValue<bool>(out _) || value.TryGetValue<long>(out _) || value.TryGetValue<int>(out _) || value.TryGetValue<short>(out _)
            || value.TryGetValue<sbyte>(out _) || value.TryGetValue<ulong>(out _) || value.TryGetValue<uint>(out _) || value.TryGetValue<ushort>(out _)
            || value.TryGetValue<byte>(out _))
        {
            return;
        }

        if (value.GetValueKind() == JsonValueKind.Number)
        {
            throw new CanonicalJsonException(CanonicalJsonError.NotAnInteger, "A number is not of an integer type.");
        }

        var type = value.GetType().GenericTypeArguments.FirstOrDefault()?.Name ?? value.GetType().Name;
        throw new ArgumentException(
            $"A value built in memory is a JsonObject, a JsonArray, a string, a char, a bool or an integer, never a {type}: its text would be whatever the "
            + "serializer makes of it, not what the chain seals.",
            nameof(value));
    }

    private static void Write(JsonElement element, StringBuilder builder)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(element, builder);
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                var first = true;
                foreach (var item in element.EnumerateArray())
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    Write(item, builder);
                }

                builder.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(ReadString(element), builder);
                break;
            case JsonValueKind.Number:
                WriteInteger(element, builder);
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
                throw new CanonicalJsonException(CanonicalJsonError.InvalidJson, "The text is not JSON.");
        }
    }

    private static void WriteObject(JsonElement element, StringBuilder builder)
    {
        var members = new List<(string Key, JsonElement Value)>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            string key;
            try
            {
                key = property.Name;
            }
            catch (InvalidOperationException exception)
            {
                throw new CanonicalJsonException(CanonicalJsonError.NonAsciiKey, "A key is not ASCII.", exception);
            }

            if (!Ascii.IsValid(key))
            {
                throw new CanonicalJsonException(CanonicalJsonError.NonAsciiKey, "A key is not ASCII.");
            }

            if (!keys.Add(key))
            {
                throw new CanonicalJsonException(CanonicalJsonError.DuplicateKey, "A key is repeated in one object.");
            }

            members.Add((key, property.Value));
        }

        members.Sort(static (left, right) => string.CompareOrdinal(left.Key, right.Key));
        builder.Append('{');
        for (var index = 0; index < members.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            WriteString(members[index].Key, builder);
            builder.Append(':');
            Write(members[index].Value, builder);
        }

        builder.Append('}');
    }

    private static string ReadString(JsonElement element)
    {
        string value;
        try
        {
            value = element.GetString()!;
        }
        catch (InvalidOperationException exception)
        {
            throw new CanonicalJsonException(CanonicalJsonError.LoneSurrogate, "A string holds a lone surrogate.", exception);
        }

        RefuseLoneSurrogates(value);
        return value;
    }

    private static void RefuseLoneSurrogates(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (char.IsHighSurrogate(value[index]) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                index++;
            }
            else if (char.IsSurrogate(value[index]))
            {
                throw new CanonicalJsonException(CanonicalJsonError.LoneSurrogate, "A string holds a lone surrogate.");
            }
        }
    }

    private static void WriteInteger(JsonElement element, StringBuilder builder)
    {
        var raw = element.GetRawText();
        if (raw.AsSpan().IndexOfAny('.', 'e', 'E') >= 0)
        {
            throw new CanonicalJsonException(CanonicalJsonError.NotAnInteger, "A number has a fraction or an exponent.");
        }

        if (!element.TryGetInt64(out var value) || value is > MaxSafeInteger or < -MaxSafeInteger)
        {
            throw new CanonicalJsonException(CanonicalJsonError.UnsafeInteger, "An integer is outside ±(2^53-1).");
        }

        builder.Append(value.ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteString(string value, StringBuilder builder)
    {
        builder.Append('"');
        foreach (var character in value)
        {
            switch (character)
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
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case < ' ':
                    builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        builder.Append('"');
    }
}

/// <summary>Why a JSON text has no canonical form under <c>jornada-ledger/v1</c>. The names are those of the vectors (<c>jcs.json</c>).</summary>
public enum CanonicalJsonError
{
    /// <summary>The text is not JSON (RFC 8259), or not UTF-8.</summary>
    InvalidJson,

    /// <summary>A number has a fraction or an exponent: the canonical form has no floating point.</summary>
    NotAnInteger,

    /// <summary>An integer is outside ±(2⁵³−1).</summary>
    UnsafeInteger,

    /// <summary>A key is not ASCII.</summary>
    NonAsciiKey,

    /// <summary>A key is repeated in one object.</summary>
    DuplicateKey,

    /// <summary>A string holds a lone surrogate, which has no UTF-8.</summary>
    LoneSurrogate,
}

/// <summary>A JSON text without a canonical form under <c>jornada-ledger/v1</c>.</summary>
public sealed class CanonicalJsonException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public CanonicalJsonException()
        : this(CanonicalJsonError.InvalidJson, "The text has no canonical form.")
    {
    }

    /// <summary>Creates the exception.</summary>
    public CanonicalJsonException(string message)
        : this(CanonicalJsonError.InvalidJson, message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public CanonicalJsonException(string message, Exception innerException)
        : this(CanonicalJsonError.InvalidJson, message, innerException)
    {
    }

    /// <summary>Creates the exception.</summary>
    public CanonicalJsonException(CanonicalJsonError error, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
    }

    /// <summary>Why the text has no canonical form.</summary>
    public CanonicalJsonError Error { get; }
}
