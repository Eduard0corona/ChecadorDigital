using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

// The restricted profile of JCS (05 §5.3, ADR-021 §3): step 2 of EnvelopeV1Reader.
internal static partial class EnvelopeV1Reader
{
    /// <summary>
    /// Step 2: the restricted profile, member by member in the order received, building the tree of what was received. A key goes into a path only when the
    /// shape has it at that place; any other key, and everything under it, is <see cref="EnvelopeRefusal.MaskedKey"/>.
    /// </summary>
    private sealed class Profile
    {
        public EnvelopeRefusal? Refusal { get; private set; }

        public JsonNode? Build(JsonElement element, Shape? shape, string path)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    return Object(element, shape, path);
                case JsonValueKind.Array:
                    var items = new JsonArray();
                    var index = 0;
                    foreach (var item in element.EnumerateArray())
                    {
                        var node = Build(item, null, $"{path}[{index++}]");
                        if (Refusal is not null)
                        {
                            return null;
                        }

                        items.Add(node);
                    }

                    return items;
                case JsonValueKind.String:
                    var raw = JsonMarshal.GetRawUtf8Value(element);
                    var text = Unescape(raw[1..^1], out var lone);
                    if (lone)
                    {
                        Fail(EnvelopeErrorKind.LoneSurrogate, path);
                        return null;
                    }

                    return JsonValue.Create(text);
                case JsonValueKind.Number:
                    return Integer(element.GetRawText(), path);
                case JsonValueKind.True:
                    return JsonValue.Create(true);
                case JsonValueKind.False:
                    return JsonValue.Create(false);
                default:
                    return null;
            }
        }

        private JsonObject? Object(JsonElement element, Shape? shape, string path)
        {
            var result = new JsonObject();
            foreach (var property in element.EnumerateObject())
            {
                var name = Unescape(JsonMarshal.GetRawUtf8PropertyName(property), out var lone);
                if (lone)
                {
                    Fail(EnvelopeErrorKind.LoneSurrogate, path);
                    return null;
                }

                if (!Ascii.IsValid(name))
                {
                    Fail(EnvelopeErrorKind.NonAsciiKey, path);
                    return null;
                }

                if (result.ContainsKey(name))
                {
                    Fail(EnvelopeErrorKind.DuplicateKey, path);
                    return null;
                }

                var known = shape is not null && shape.Has(name);
                var value = Build(property.Value, known ? shape!.Child(name) : null, known ? $"{path}.{name}" : $"{path}.{EnvelopeRefusal.MaskedKey}");
                if (Refusal is not null)
                {
                    return null;
                }

                result.Add(name, value);
            }

            return result;
        }

        private JsonValue? Integer(string text, string path)
        {
            if (text.AsSpan().IndexOfAny('.', 'e', 'E') >= 0)
            {
                Fail(EnvelopeErrorKind.FloatingPointNumber, path);
                return null;
            }

            if (text == "-0")
            {
                Fail(EnvelopeErrorKind.NegativeZero, path);
                return null;
            }

            // At most 16 digits (2^53−1 has 16); the text is a JSON integer, so it parses.
            var digits = text.Length - (text.StartsWith('-') ? 1 : 0);
            if (digits > 16 || Math.Abs(long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)) > MaxSafeInteger)
            {
                Fail(EnvelopeErrorKind.IntegerOutOfSafeRange, path);
                return null;
            }

            return JsonValue.Create(long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        }

        private void Fail(EnvelopeErrorKind kind, string path) => Refusal ??= new EnvelopeRefusal(kind, path);

        // The text between the quotes as the parser checked it (valid UTF-8, valid escapes): the escapes are undone here, not by the parser, so a \uD800
        // without its pair is seen instead of being replaced or thrown about with the text in the message.
        private static string Unescape(ReadOnlySpan<byte> raw, out bool loneSurrogate)
        {
            var builder = new StringBuilder(raw.Length);
            var literal = 0;
            var at = 0;
            while (at < raw.Length)
            {
                if (raw[at] != (byte)'\\')
                {
                    at++;
                    continue;
                }

                builder.Append(Encoding.UTF8.GetString(raw[literal..at]));
                var escape = (char)raw[at + 1];
                builder.Append(escape switch
                {
                    'b' => '\b',
                    'f' => '\f',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    'u' => (char)int.Parse(Encoding.ASCII.GetString(raw.Slice(at + 2, 4)), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
                    _ => escape,
                });
                at += escape == 'u' ? 6 : 2;
                literal = at;
            }

            builder.Append(Encoding.UTF8.GetString(raw[literal..]));
            var text = builder.ToString();
            loneSurrogate = false;
            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    i++;
                }
                else if (char.IsSurrogate(text[i]))
                {
                    loneSurrogate = true;
                }
            }

            return text;
        }
    }
}
