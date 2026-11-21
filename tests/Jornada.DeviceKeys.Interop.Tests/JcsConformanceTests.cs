using System.Text;
using System.Text.Json;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// Conformance of the restricted JCS profile (05 section 5.3). Expected literals marked "Python" were produced with
/// <c>json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)</c>, the independent oracle the spec names.
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class JcsConformanceTests
{
    // Section 6.2 of 05 with the elided values filled in (100% fictitious).
    private const string SpecEnvelope = """
        {"v":1,"clientPunchId":"0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15","employeeId":"0193c1d0-2b4a-7c6e-9f01-3a5b7d9e1f20",
         "deviceId":"0193c1e2-4d6f-7a8b-b012-4c6e8a0b2d3f","deviceSeq":311,"type":"ClockIn",
         "time":{"deviceWallClock":"2027-01-15T09:02:30.000-06:00","monotonicNs":"812345678901234","bootId":"57",
                 "lastSync":{"serverInstant":"2027-01-15T13:00:04.210Z","monotonicNs":"805145600000000","bootId":"57",
                             "timeToken":"q0Zr7Hk2Yw1sT9uVbN3mXc5dEfGhJkLpQrStUvWxYz0"}},
         "captureTz":"America/Mexico_City",
         "evidence":{"location":{"lat":"19.432608","lon":"-99.133209","accuracyM":12,"fixAt":"2027-01-15T15:01:55.000Z",
                                 "mocked":false,"approximate":false},
                     "qr":"JQR1.K7Q3.56912340.AB3D","selfieSha256":"q1w2e3r4t5y6u7i8o9p0q1w2e3r4t5y6u7i8o9p0Q1w"},
         "comment":null,"appVersion":"1.6.0"}
        """;

    // Python.
    private const string SpecEnvelopeJcs =
        "{\"appVersion\":\"1.6.0\",\"captureTz\":\"America/Mexico_City\",\"clientPunchId\":\"0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15\","
        + "\"comment\":null,\"deviceId\":\"0193c1e2-4d6f-7a8b-b012-4c6e8a0b2d3f\",\"deviceSeq\":311,"
        + "\"employeeId\":\"0193c1d0-2b4a-7c6e-9f01-3a5b7d9e1f20\",\"evidence\":{\"location\":{\"accuracyM\":12,\"approximate\":false,"
        + "\"fixAt\":\"2027-01-15T15:01:55.000Z\",\"lat\":\"19.432608\",\"lon\":\"-99.133209\",\"mocked\":false},"
        + "\"qr\":\"JQR1.K7Q3.56912340.AB3D\",\"selfieSha256\":\"q1w2e3r4t5y6u7i8o9p0q1w2e3r4t5y6u7i8o9p0Q1w\"},"
        + "\"time\":{\"bootId\":\"57\",\"deviceWallClock\":\"2027-01-15T09:02:30.000-06:00\",\"lastSync\":{\"bootId\":\"57\","
        + "\"monotonicNs\":\"805145600000000\",\"serverInstant\":\"2027-01-15T13:00:04.210Z\","
        + "\"timeToken\":\"q0Zr7Hk2Yw1sT9uVbN3mXc5dEfGhJkLpQrStUvWxYz0\"},\"monotonicNs\":\"812345678901234\"},\"type\":\"ClockIn\",\"v\":1}";

    private const string SpecEnvelopeJcsSha256 = "94631f0c16bb516fde19799dad6f54bfde63ffef28395c13641c23fe01f08866";

    [Fact]
    public void RFC_8785_section_3_2_2_string_and_literal_example_canonicalizes_to_the_published_output()
    {
        // The numbers member of the RFC example is floating point and therefore outside the profile; the rest is verbatim.
        const string input = """
            {
              "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
              "literals": [null, true, false]
            }
            """;

        RestrictedJcs.Canonicalize(input).ShouldBe("{\"literals\":[null,true,false],\"string\":\"€$\\u000f\\nA'B\\\"\\\\\\\\\\\"/\"}");
    }

    [Fact]
    public void Spec_envelope_of_05_section_6_2_canonicalizes_to_the_literal_computed_with_Python()
    {
        RestrictedJcs.Canonicalize(SpecEnvelope).ShouldBe(SpecEnvelopeJcs);
    }

    [Fact]
    public void Spec_envelope_hash_is_the_SHA256_of_the_UTF8_of_its_JCS()
    {
        RestrictedJcs.Sha256Hex(SpecEnvelopeJcs).ShouldBe(SpecEnvelopeJcsSha256);
    }

    [Fact]
    public void Canonicalizing_text_and_canonicalizing_the_parsed_element_give_the_same_result()
    {
        using var document = JsonDocument.Parse(SpecEnvelope);

        RestrictedJcs.Canonicalize(document.RootElement).ShouldBe(RestrictedJcs.Canonicalize(SpecEnvelope));
    }

    [Fact]
    public void Canonicalization_is_idempotent()
    {
        var once = RestrictedJcs.Canonicalize(SpecEnvelope);

        RestrictedJcs.Canonicalize(once).ShouldBe(once);
    }

    [Fact]
    public void Whitespace_between_tokens_is_removed()
    {
        RestrictedJcs.Canonicalize(" {\r\n \"b\" :\t[ 1 , 2 ] ,\n \"a\" : { } } ").ShouldBe("{\"a\":{},\"b\":[1,2]}");
    }

    [Fact]
    public void Empty_object_and_empty_array_are_preserved()
    {
        RestrictedJcs.Canonicalize("{\"a\":[],\"b\":{}}").ShouldBe("{\"a\":[],\"b\":{}}");
    }

    [Fact]
    public void Keys_are_sorted_by_UTF16_code_unit_which_puts_uppercase_before_lowercase_and_shorter_prefixes_first()
    {
        // Python.
        RestrictedJcs.Canonicalize("{\"B\":1,\"a\":2,\"aa\":3,\"a1\":4,\"a_\":5,\"1\":6,\"\\r\":7,\"A\":0,\"\":9}")
            .ShouldBe("{\"\":9,\"\\r\":7,\"1\":6,\"A\":0,\"B\":1,\"a\":2,\"a1\":4,\"a_\":5,\"aa\":3}");
    }

    [Fact]
    public void Nested_objects_are_sorted_recursively_and_array_order_is_preserved()
    {
        RestrictedJcs.Canonicalize("{\"z\":[{\"y\":1,\"x\":2},3,\"a\"],\"a\":{\"d\":1,\"c\":{\"f\":1,\"e\":2}}}")
            .ShouldBe("{\"a\":{\"c\":{\"e\":2,\"f\":1},\"d\":1},\"z\":[{\"x\":2,\"y\":1},3,\"a\"]}");
    }

    [Fact]
    public void Member_order_of_the_input_does_not_change_the_output()
    {
        RestrictedJcs.Canonicalize("{\"a\":1,\"b\":{\"x\":1,\"y\":2}}")
            .ShouldBe(RestrictedJcs.Canonicalize("{\"b\":{\"y\":2,\"x\":1},\"a\":1}"));
    }

    [Fact]
    public void String_escaping_uses_only_the_minimal_set_and_writes_everything_else_literally()
    {
        // Input has the characters themselves (as JSON escapes where JSON requires them). Expected: Python.
        const string input = "[\"q\\\"b\\\\s\\b\\t\\n\\f\\r\\u0000\\u0001\\u000b\\u001f\u007f<>&/\u2028\u2029\u00e9\ud83d\ude00\uffff\"]";

        RestrictedJcs.Canonicalize(input).ShouldBe(
            "[\"q\\\"b\\\\s\\b\\t\\n\\f\\r\\u0000\\u0001\\u000b\\u001f\u007f<>&/\u2028\u2029\u00e9\ud83d\ude00\uffff\"]");
    }

    [Theory]
    [InlineData("\\u0000", "\\u0000")]
    [InlineData("\\u0001", "\\u0001")]
    [InlineData("\\u0007", "\\u0007")]
    [InlineData("\\u0008", "\\b")]
    [InlineData("\\u0009", "\\t")]
    [InlineData("\\u000a", "\\n")]
    [InlineData("\\u000b", "\\u000b")]
    [InlineData("\\u000c", "\\f")]
    [InlineData("\\u000d", "\\r")]
    [InlineData("\\u001F", "\\u001f")]
    [InlineData("\\u0022", "\\\"")]
    [InlineData("\\u005C", "\\\\")]
    public void Control_characters_quote_and_backslash_use_the_short_form_or_lowercase_hex(string jsonEscape, string expectedInOutput)
    {
        RestrictedJcs.Canonicalize($"\"{jsonEscape}\"").ShouldBe($"\"{expectedInOutput}\"");
    }

    [Theory]
    [InlineData("\\u007f", "\u007f")]
    [InlineData("\\u2028", "\u2028")]
    [InlineData("\\u2029", "\u2029")]
    [InlineData("\\u003c", "<")]
    [InlineData("\\u003e", ">")]
    [InlineData("\\u0026", "&")]
    [InlineData("\\u0027", "'")]
    [InlineData("\\/", "/")]
    [InlineData("\\u00e9", "\u00e9")]
    [InlineData("\\u20ac", "\u20ac")]
    [InlineData("\\uffff", "\uffff")]
    [InlineData("\\ud83d\\ude00", "\ud83d\ude00")]
    [InlineData("\\ud834\\udd1e", "\ud834\udd1e")]
    public void Every_other_character_is_written_literally_even_when_the_input_escaped_it(string jsonEscape, string expectedInOutput)
    {
        RestrictedJcs.Canonicalize($"\"{jsonEscape}\"").ShouldBe($"\"{expectedInOutput}\"");
    }

    [Fact]
    public void RFC_8785_section_3_2_3_sorting_example_is_outside_the_profile_because_most_of_its_keys_are_not_ASCII()
    {
        // The RFC example sorts "\r" < "1" < U+0080 < U+00F6 < U+20AC < U+1F600 < U+FB33. The profile only admits ASCII keys,
        // so the full example must be rejected, and its ASCII subset must keep the RFC's relative order.
        const string full = "{\"\\u20ac\":\"Euro\",\"\\r\":\"CR\",\"\\ufb33\":\"Dalet\",\"1\":\"One\",\"\\ud83d\\ude00\":\"Emoji\",\"\\u0080\":\"C1\",\"\\u00f6\":\"o\"}";
        const string asciiSubset = "{\"1\":\"One\",\"\\r\":\"CR\"}";

        Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(full)).Kind.ShouldBe(JcsErrorKind.NonAsciiKey);
        RestrictedJcs.Canonicalize(asciiSubset).ShouldBe("{\"\\r\":\"CR\",\"1\":\"One\"}");
    }

    [Fact]
    public void Control_characters_in_keys_are_escaped_like_in_values()
    {
        RestrictedJcs.Canonicalize("{\"a\\tb\":1}").ShouldBe("{\"a\\tb\":1}");
    }

    [Fact]
    public void Output_bytes_are_UTF8_without_byte_order_mark_and_non_ASCII_is_not_escaped()
    {
        var jcs = RestrictedJcs.Canonicalize("{\"a\":\"\u00e9\ud83d\ude00\"}");

        var bytes = RestrictedJcs.ToUtf8(jcs);

        Convert.ToHexString(bytes).ShouldBe(
            Convert.ToHexString(Encoding.UTF8.GetBytes("{\"a\":\"\u00e9\ud83d\ude00\"}")),
            "plain UTF-8: 0xC3 0xA9 for the accented e and 4 bytes for the emoji");
        bytes[0].ShouldBe((byte)'{', "no byte order mark");
        bytes.Length.ShouldBe(14, "{\"a\":\" is 6 bytes, the accented e 2, the emoji 4 and \"} another 2");
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("-1", "-1")]
    [InlineData("311", "311")]
    [InlineData("9007199254740991", "9007199254740991")]
    [InlineData("-9007199254740991", "-9007199254740991")]
    public void Integers_inside_the_safe_range_are_written_as_plain_decimal(string input, string expected)
    {
        RestrictedJcs.Canonicalize($"[{input}]").ShouldBe($"[{expected}]");
    }

    [Fact]
    public void Booleans_and_null_are_written_as_lowercase_literals()
    {
        RestrictedJcs.Canonicalize("[true,false,null]").ShouldBe("[true,false,null]");
    }

    [Fact]
    public void Large_nanosecond_counters_are_strings_and_survive_unchanged()
    {
        RestrictedJcs.Canonicalize("{\"monotonicNs\":\"9100000000000000\"}").ShouldBe("{\"monotonicNs\":\"9100000000000000\"}");
    }

    [Theory]
    [InlineData("{\"a\":1.0}", JcsErrorKind.FloatingPointNumber)]
    [InlineData("{\"a\":12.5}", JcsErrorKind.FloatingPointNumber)]
    [InlineData("{\"a\":1e3}", JcsErrorKind.FloatingPointNumber)]
    [InlineData("{\"a\":1E3}", JcsErrorKind.FloatingPointNumber)]
    [InlineData("{\"a\":-0.0}", JcsErrorKind.FloatingPointNumber)]
    [InlineData("{\"a\":-0}", JcsErrorKind.NegativeZero)]
    [InlineData("{\"a\":9007199254740992}", JcsErrorKind.IntegerOutOfSafeRange)]
    [InlineData("{\"a\":-9007199254740992}", JcsErrorKind.IntegerOutOfSafeRange)]
    [InlineData("{\"a\":9223372036854775808}", JcsErrorKind.IntegerOutOfSafeRange)]
    [InlineData("{\"a\":123456789012345678901234567890}", JcsErrorKind.IntegerOutOfSafeRange)]
    [InlineData("{\"\\u00e9\":1}", JcsErrorKind.NonAsciiKey)]
    [InlineData("{\"se\\u00f1al\":1}", JcsErrorKind.NonAsciiKey)]
    [InlineData("{\"\\ud83d\\ude00\":1}", JcsErrorKind.NonAsciiKey)]
    [InlineData("{\"a\":1,\"a\":2}", JcsErrorKind.DuplicateKey)]
    [InlineData("{\"a\":1,\"\\u0061\":2}", JcsErrorKind.DuplicateKey)]
    [InlineData("{\"x\":{\"a\":1,\"b\":2,\"a\":3}}", JcsErrorKind.DuplicateKey)]
    [InlineData("{\"a\":\"\\ud800\"}", JcsErrorKind.LoneSurrogate)]
    [InlineData("{\"a\":\"\\udc00\"}", JcsErrorKind.LoneSurrogate)]
    [InlineData("{\"a\":\"\\ud800x\"}", JcsErrorKind.LoneSurrogate)]
    [InlineData("{\"a\":\"\\ude00\\ud83d\"}", JcsErrorKind.LoneSurrogate)]
    [InlineData("{\"\\ud800\":1}", JcsErrorKind.LoneSurrogate)]
    [InlineData("", JcsErrorKind.InvalidJson)]
    [InlineData("{", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":1,}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":1} x", JcsErrorKind.InvalidJson)]
    [InlineData("{'a':1}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":NaN}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":Infinity}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":01}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":+1}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":1 /* c */}", JcsErrorKind.InvalidJson)]
    [InlineData("{\"a\":\"\\x41\"}", JcsErrorKind.InvalidJson)]
    public void Input_outside_the_profile_is_rejected_with_a_clear_error_kind(string json, JcsErrorKind expected)
    {
        var error = Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(json));

        error.Kind.ShouldBe(expected, error.Message);
        error.Message.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void An_unpaired_surrogate_in_the_input_string_itself_is_rejected()
    {
        var json = "{\"a\":\"" + "\ud800" + "\"}";

        var error = Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(json));

        error.Kind.ShouldBe(JcsErrorKind.LoneSurrogate);
    }

    [Fact]
    public void The_error_names_the_json_path_of_the_offending_value()
    {
        var error = Should.Throw<JcsException>(
            () => RestrictedJcs.Canonicalize("{\"evidence\":{\"location\":{\"accuracyM\":12.5}},\"v\":1}"));

        error.Path.ShouldBe("$.evidence.location.accuracyM");
        error.Message.ShouldContain("$.evidence.location.accuracyM");
    }

    [Fact]
    public void Errors_carry_only_the_kind_and_the_path_and_never_a_value_of_the_envelope()
    {
        // Mirror of "reports the path of the problem and never the value" in packages/device-keys/src/__tests__/jcs.test.ts:
        // an envelope carries personal data, so a message that is logged must not repeat any of it.
        var failures = new List<string>();

        foreach (var hostile in HostileEnvelope.All)
        {
            var error = Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(hostile.Json), hostile.Name);

            if (error.Kind != hostile.Kind)
            {
                failures.Add($"{hostile.Name}: expected kind {hostile.Kind} but got {error.Kind}");
            }

            if (!string.Equals(error.Path, hostile.Path, StringComparison.Ordinal))
            {
                failures.Add($"{hostile.Name}: expected path {hostile.Path} but got {error.Path}");
            }

            if (error.InnerException is not null)
            {
                failures.Add($"{hostile.Name}: an inner exception was kept, and its message can quote the input");
            }

            if (!error.Message.EndsWith($"(at {hostile.Path})", StringComparison.Ordinal))
            {
                failures.Add($"{hostile.Name}: the message must end with the path, but is: {error.Message}");
            }

            if (error.Message.Any(char.IsControl))
            {
                failures.Add($"{hostile.Name}: the message contains a control character (log forging)");
            }

            // ToString() is what most loggers write: it must be as clean as Message.
            foreach (var secret in hostile.Secrets)
            {
                if (error.Message.Contains(secret, StringComparison.Ordinal) || error.ToString().Contains(secret, StringComparison.Ordinal))
                {
                    failures.Add($"{hostile.Name}: the error repeats the value fragment '{Truncate(secret)}'");
                }
            }
        }

        failures.ShouldBeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Errors_of_a_parsed_element_follow_the_same_policy_as_errors_of_the_text()
    {
        var checkedCases = 0;

        foreach (var hostile in HostileEnvelope.All)
        {
            JsonElement element;
            try
            {
                element = TestKey.ParseDetached(hostile.Json);
            }
            catch (JsonException)
            {
                continue; // not parseable as a JsonElement (malformed JSON): only the text overload applies
            }

            var error = Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(element), hostile.Name);

            error.Kind.ShouldBe(hostile.Kind, hostile.Name);
            error.Path.ShouldBe(hostile.Path, hostile.Name);
            foreach (var secret in hostile.Secrets)
            {
                error.Message.ShouldNotContain(secret, Case.Sensitive, hostile.Name);
            }

            checkedCases++;
        }

        checkedCases.ShouldBeGreaterThanOrEqualTo(10, "the element overload must be exercised by most hostile envelopes");
    }

    [Theory]
    [InlineData("{\"evidence\":{\"location\":{\"lat\":12.5}}}", "$.evidence.location.lat")]
    [InlineData("{\"a\":[{\"b_1\":1.5}]}", "$.a[0].b_1")]
    [InlineData("{\"A9_z\":{\"x\":1e2}}", "$.A9_z.x")]
    public void Identifier_shaped_key_names_are_kept_in_the_path_like_in_the_TypeScript_canonicalizer(string json, string expectedPath)
    {
        Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(json)).Path.ShouldBe(expectedPath);
    }

    [Theory]
    [InlineData("{\"a b\":{\"x\":1.5}}", "$.<key>.x")]
    [InlineData("{\"a.b\":{\"x\":1.5}}", "$.<key>.x")]
    [InlineData("{\"a[0]\":{\"x\":1.5}}", "$.<key>.x")]
    [InlineData("{\"\":{\"x\":1.5}}", "$.<key>.x")]
    [InlineData("{\"a-b\":{\"x\":1.5}}", "$.<key>.x")]
    [InlineData("{\"a\\u007fb\":{\"x\":1.5}}", "$.<key>.x")]
    public void Key_names_that_are_not_identifier_shaped_never_reach_the_path(string json, string expectedPath)
    {
        Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(json)).Path.ShouldBe(expectedPath);
    }

    [Fact]
    public void A_key_of_exactly_64_characters_is_kept_and_one_of_65_is_redacted()
    {
        var sixtyFour = new string('k', 64);
        var sixtyFive = new string('k', 65);

        Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize($"{{\"{sixtyFour}\":1.5}}")).Path.ShouldBe($"$.{sixtyFour}");
        Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize($"{{\"{sixtyFive}\":1.5}}")).Path.ShouldBe("$.<key>");
    }

    [Fact]
    public void An_array_element_error_names_its_index()
    {
        var error = Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize("{\"a\":[1,2,3.5]}"));

        error.Path.ShouldBe("$.a[2]");
    }

    [Fact]
    public void Nesting_beyond_64_levels_is_rejected_instead_of_exhausting_the_stack()
    {
        var json = new string('[', 70) + new string(']', 70);

        Should.Throw<JcsException>(() => RestrictedJcs.Canonicalize(json)).Kind.ShouldBe(JcsErrorKind.InvalidJson);
    }

    private static string Truncate(string text) => text.Length <= 24 ? text : string.Concat(text.AsSpan(0, 24), "...");
}
