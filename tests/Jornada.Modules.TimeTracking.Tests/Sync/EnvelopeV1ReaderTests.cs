using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Jornada.Modules.TimeTracking.Domain.Time;
using Jornada.Modules.TimeTracking.Punches;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>
/// The reader of the envelope of version 1 against 07 §7 and the restricted profile of 05 §5.3 (BLK-F1-013 part 13b): what it accepts, what it refuses with
/// <c>MalformedEnvelope</c> and where, and that no refusal repeats a value of the envelope.
/// </summary>
public sealed class EnvelopeV1ReaderTests
{
    [Fact]
    public void A_complete_envelope_is_read_member_by_member()
    {
        var envelope = Envelopes.Read(Envelopes.Full);

        envelope.ClientPunchId.ShouldBe(Guid.Parse("0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15"));
        envelope.EmployeeId.ShouldBe(Guid.Parse("0193f1c0-7a10-7c3e-8b21-5d4e9a6f1b02"));
        envelope.DeviceId.ShouldBe(Guid.Parse("0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13"));
        envelope.DeviceSeq.ShouldBe(311);
        envelope.Type.ShouldBe("BreakStart");
        envelope.BreakType.ShouldBe("Meal");
        envelope.SegmentKind.ShouldBe("OrderedTravel");
        envelope.Time.DeviceWallClock.ShouldBe(new LocalDateTime(2027, 1, 15, 10, 30).WithOffset(Offset.FromHours(-6)));
        envelope.Time.MonotonicNs.ShouldBe((Int128)8_200_000_000_000);
        envelope.Time.BootId.ShouldBe("57");
        var anchor = envelope.Time.LastSync.ShouldNotBeNull();
        anchor.ServerInstant.ShouldBe(Instant.FromUtc(2027, 1, 15, 14, 0));
        anchor.MonotonicNs.ShouldBe((Int128)1_000_000_000_000);
        anchor.BootId.ShouldBe("57");
        anchor.TimeToken.ShouldBe("q0ZrAAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxw");
        envelope.CaptureTz.ShouldBe("America/Mexico_City");
        var location = envelope.Evidence.Location.ShouldNotBeNull();
        location.ShouldBe(new EnvelopeV1Location("19.432608", "-99.133209", 12, Instant.FromUtc(2027, 1, 15, 16, 29, 58).PlusNanoseconds(120_000_000), false, true));
        envelope.Evidence.Qr.ShouldBe("JQR1.2XSV.88383192.FX9K");
        envelope.Evidence.SelfieSha256.ShouldBe("ufI8F7a1SGcmR6Cgqv7_HLsiRzDU2EpcdrUn6xcLhxA");
        envelope.Evidence.KioskIdentification.ShouldBe(new EnvelopeV1Kiosk("Pin", "E-1001", "AAEC", null));
        envelope.Comment.ShouldBe("Llegué \"temprano\" 🚀");
        envelope.AppVersion.ShouldBe("1.7.0-rc.1");
    }

    [Fact]
    public void An_envelope_with_only_the_required_members_is_read_with_the_rest_null()
    {
        var envelope = Envelopes.Read(Envelopes.Minimal);

        envelope.EmployeeId.ShouldBeNull();
        envelope.DeviceId.ShouldBeNull();
        envelope.DeviceSeq.ShouldBeNull();
        envelope.BreakType.ShouldBeNull();
        envelope.SegmentKind.ShouldBeNull();
        envelope.Time.MonotonicNs.ShouldBeNull();
        envelope.Time.BootId.ShouldBeNull();
        envelope.Time.LastSync.ShouldBeNull();
        envelope.Evidence.ShouldBe(new EnvelopeV1Evidence(null, null, null, null));
        envelope.Comment.ShouldBeNull();
        envelope.AppVersion.ShouldBeNull();
    }

    [Theory]
    [InlineData("employeeId")]
    [InlineData("deviceId")]
    [InlineData("deviceSeq")]
    [InlineData("breakType")]
    [InlineData("segmentKind")]
    [InlineData("comment")]
    [InlineData("appVersion")]
    [InlineData("time.monotonicNs")]
    [InlineData("time.bootId")]
    [InlineData("time.lastSync")]
    [InlineData("time.lastSync.timeToken")]
    [InlineData("evidence.location")]
    [InlineData("evidence.qr")]
    [InlineData("evidence.selfieSha256")]
    [InlineData("evidence.kioskIdentification")]
    [InlineData("evidence.kioskIdentification.employeeNumber")]
    [InlineData("evidence.kioskIdentification.pinCipher")]
    [InlineData("evidence.kioskIdentification.cardToken")]
    public void A_member_the_schema_lets_be_null_or_absent_is_read_both_ways(string path)
    {
        Envelopes.Read(Envelopes.FullWithRaw(path, "null")).ShouldNotBeNull();
        Envelopes.Read(Envelopes.FullWithout(path)).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("0", 0L)]
    [InlineData("9007199254740991", 9_007_199_254_740_991L)]
    public void The_sequence_of_the_device_takes_the_whole_range_of_07(string raw, long expected) =>
        Envelopes.Read(Envelopes.FullWithRaw("deviceSeq", raw)).DeviceSeq.ShouldBe(expected);

    [Fact]
    public void A_monotonic_counter_of_twenty_digits_is_read_beyond_a_ulong()
    {
        var envelope = Envelopes.Read(Envelopes.FullWithRaw("time.monotonicNs", "\"99999999999999999999\""));

        envelope.Time.MonotonicNs.ShouldBe(Int128.Parse("99999999999999999999", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("2027-01-15T09:02:30-06:00", 2027, 1, 15, 9, 2, 30, 0, -360)]
    [InlineData("2027-01-15T09:02:30.1-06:00", 2027, 1, 15, 9, 2, 30, 100_000_000, -360)]
    [InlineData("2027-01-15T09:02:30.123456789+05:45", 2027, 1, 15, 9, 2, 30, 123_456_789, 345)]
    [InlineData("2027-01-15t09:02:30.000z", 2027, 1, 15, 9, 2, 30, 0, 0)]
    [InlineData("2027-01-15T09:02:30.000-00:00", 2027, 1, 15, 9, 2, 30, 0, 0)]
    [InlineData("2027-01-15T09:02:30.000+18:00", 2027, 1, 15, 9, 2, 30, 0, 1080)]
    [InlineData("2027-01-15T09:02:30.000-18:00", 2027, 1, 15, 9, 2, 30, 0, -1080)]
    [InlineData("2028-02-29T23:59:59.999Z", 2028, 2, 29, 23, 59, 59, 999_000_000, 0)]
    [InlineData("0000-01-01T00:00:00.000+18:00", 0, 1, 1, 0, 0, 0, 0, 1080)]
    [InlineData("9999-12-31T23:59:59.999999999+00:00", 9999, 12, 31, 23, 59, 59, 999_999_999, 0)]
    public void The_clock_of_the_device_is_read_with_the_grammar_of_RFC_3339(
        string text, int year, int month, int day, int hour, int minute, int second, int nanoseconds, int offsetMinutes)
    {
        var envelope = Envelopes.Read(Envelopes.FullWithRaw("time.deviceWallClock", $"\"{text}\""));

        envelope.Time.DeviceWallClock.ShouldBe(
            new LocalDate(year, month, day).At(LocalTime.FromHourMinuteSecondNanosecond(hour, minute, second, nanoseconds))
                .WithOffset(Offset.FromSeconds(offsetMinutes * 60)));
    }

    [Theory]
    [InlineData("2027-01-15 09:02:30.000-06:00", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.000", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.-06:00", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.1234567891-06:00", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.000-0600", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.000-06", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.000+24:00", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.000+05:60", "InvalidFormat")]
    [InlineData("2027-1-15T09:02:30.000Z", "InvalidFormat")]
    [InlineData("27-01-15T09:02:30.000Z", "InvalidFormat")]
    [InlineData("+2027-01-15T09:02:30.000Z", "InvalidFormat")]
    [InlineData("2027-13-15T09:02:30.000Z", "InvalidFormat")]
    [InlineData("2027-02-29T09:02:30.000Z", "InvalidFormat")]
    [InlineData("2027-04-31T09:02:30.000Z", "InvalidFormat")]
    [InlineData("2027-01-00T09:02:30.000Z", "InvalidFormat")]
    [InlineData("2027-01-15T24:00:00.000Z", "InvalidFormat")]
    [InlineData("2027-01-15T09:60:30.000Z", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:61.000Z", "InvalidFormat")]
    [InlineData("2027-01-15T09:02:30.000Z ", "InvalidFormat")]
    [InlineData("２０２７-01-15T09:02:30.000Z", "InvalidFormat")]
    [InlineData("", "InvalidFormat")]
    [InlineData("2027-01-15T23:59:60.000Z", "OutOfRange")]
    [InlineData("2027-01-15T09:02:30.000+18:01", "OutOfRange")]
    [InlineData("2027-01-15T09:02:30.000-23:59", "OutOfRange")]
    [InlineData("9999-12-31T23:59:59.999-00:01", "OutOfRange")]
    public void A_clock_of_the_device_outside_that_grammar_is_a_malformed_envelope(string text, string kind) =>
        Envelopes.Refuse(Envelopes.FullWithRaw("time.deviceWallClock", JsonSerializer.Serialize(text)))
            .ShouldBe(new EnvelopeRefusal(Enum.Parse<EnvelopeErrorKind>(kind), "$.time.deviceWallClock"));

    [Theory]
    [InlineData("time.lastSync.serverInstant")]
    [InlineData("evidence.location.fixAt")]
    public void An_instant_of_07_has_exactly_milliseconds_and_Z(string path)
    {
        string[] invalid =
        [
            "2027-01-15T14:00:00Z", "2027-01-15T14:00:00.0Z", "2027-01-15T14:00:00.0000Z", "2027-01-15T14:00:00.000z", "2027-01-15t14:00:00.000Z",
            "2027-01-15T14:00:00.000+00:00", "2027-02-30T14:00:00.000Z", "2027-01-15T24:00:00.000Z", "2027-01-15T14:00:60.000Z", "2027-01-15 14:00:00.000Z",
        ];

        foreach (var text in invalid)
        {
            Envelopes.Refuse(Envelopes.FullWithRaw(path, $"\"{text}\"")).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.InvalidFormat, "$." + path), text);
        }

        Envelopes.Read(Envelopes.FullWithRaw(path, "\"0000-01-01T00:00:00.000Z\"")).ShouldNotBeNull();
        Envelopes.Read(Envelopes.FullWithRaw(path, "\"9999-12-31T23:59:59.999Z\"")).ShouldNotBeNull();
    }

    [Fact]
    public void A_comment_is_measured_in_code_points_as_JSON_Schema_counts_maxLength()
    {
        var rockets = string.Concat(Enumerable.Repeat("🚀", 280));
        rockets.Length.ShouldBe(560);

        Envelopes.Read(Envelopes.FullWith(tree => tree["comment"] = rockets)).Comment.ShouldBe(rockets);
        Envelopes.Refuse(Envelopes.FullWith(tree => tree["comment"] = rockets + "a")).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.TooLong, "$.comment"));
    }

    [Theory]
    [InlineData("captureTz", 64)]
    [InlineData("comment", 280)]
    [InlineData("appVersion", 32)]
    [InlineData("time.bootId", 64)]
    [InlineData("time.lastSync.bootId", 64)]
    [InlineData("time.lastSync.timeToken", 128)]
    [InlineData("evidence.kioskIdentification.employeeNumber", 32)]
    [InlineData("evidence.kioskIdentification.cardToken", 512)]
    public void A_string_of_the_maximum_length_is_read_and_one_more_is_too_long(string path, int maxLength)
    {
        Envelopes.Read(Envelopes.FullWithRaw(path, $"\"{new string('a', maxLength)}\"")).ShouldNotBeNull();
        Envelopes.Refuse(Envelopes.FullWithRaw(path, $"\"{new string('a', maxLength + 1)}\"")).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.TooLong, "$." + path));
    }

    [Theory]
    [InlineData("clientPunchId", "\"0193F2A9-5C3E-7B1A-8D4F-2E6A9C0B7D15\"")]
    [InlineData("clientPunchId", "\"{0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15}\"")]
    [InlineData("clientPunchId", "\"0193f2a95c3e7b1a8d4f2e6a9c0b7d15\"")]
    [InlineData("clientPunchId", "\"0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d1g\"")]
    [InlineData("employeeId", "\"0193f1c0_7a10-7c3e-8b21-5d4e9a6f1b02\"")]
    [InlineData("deviceId", "\"\"")]
    [InlineData("time.monotonicNs", "\"\"")]
    [InlineData("time.monotonicNs", "\"123456789012345678901\"")]
    [InlineData("time.monotonicNs", "\"-1\"")]
    [InlineData("time.monotonicNs", "\"1.5\"")]
    [InlineData("time.monotonicNs", "\" 1\"")]
    [InlineData("time.lastSync.monotonicNs", "\"1e3\"")]
    [InlineData("evidence.qr", "\"JQR1.short\"")]
    [InlineData("evidence.qr", "\"XQR1.abcdefgh\"")]
    [InlineData("evidence.qr", "\"JQR1.abc defgh\"")]
    [InlineData("evidence.selfieSha256", "\"ufI8F7a1SGcmR6Cgqv7_HLsiRzDU2EpcdrUn6xcLhx\"")]
    [InlineData("evidence.selfieSha256", "\"ufI8F7a1SGcmR6Cgqv7/HLsiRzDU2EpcdrUn6xcLhxA\"")]
    [InlineData("evidence.selfieSha256", "\"ufI8F7a1SGcmR6Cgqv7_HLsiRzDU2EpcdrUn6xcLhx=\"")]
    [InlineData("evidence.location.lat", "\"19.43260812\"")]
    [InlineData("evidence.location.lat", "\"190.4\"")]
    [InlineData("evidence.location.lat", "\"19\"")]
    [InlineData("evidence.location.lat", "\"+19.4\"")]
    [InlineData("evidence.location.lat", "\"19.4.1\"")]
    [InlineData("evidence.location.lon", "\"-1000.1\"")]
    [InlineData("evidence.location.lon", "\"-99.\"")]
    public void A_string_that_does_not_match_its_pattern_or_format_is_a_malformed_envelope(string path, string raw) =>
        Envelopes.Refuse(Envelopes.FullWithRaw(path, raw)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.InvalidFormat, "$." + path));

    [Theory]
    [InlineData("evidence.qr", "\"JEQ1.abcdefgh\"")]
    [InlineData("evidence.location.lat", "\"99.9999999\"")]
    [InlineData("evidence.location.lat", "\"-0.0\"")]
    [InlineData("evidence.location.lon", "\"-999.1\"")]
    [InlineData("time.monotonicNs", "\"00000000000000000001\"")]
    [InlineData("captureTz", "\"Not/A_Zone\"")]
    public void What_the_schema_does_not_bound_is_read_as_it_came(string path, string raw) =>
        Envelopes.Read(Envelopes.FullWithRaw(path, raw)).ShouldNotBeNull();

    [Theory]
    [InlineData("type", "\"clockIn\"")]
    [InlineData("type", "\"Lunch\"")]
    [InlineData("breakType", "\"Lunch\"")]
    [InlineData("segmentKind", "\"work\"")]
    [InlineData("evidence.kioskIdentification.method", "\"Face\"")]
    public void A_string_outside_its_enum_is_a_malformed_envelope(string path, string raw) =>
        Envelopes.Refuse(Envelopes.FullWithRaw(path, raw)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.NotInEnum, "$." + path));

    [Theory]
    [InlineData("deviceSeq", "-1")]
    [InlineData("evidence.location.accuracyM", "-1")]
    [InlineData("evidence.location.accuracyM", "100001")]
    public void An_integer_outside_its_range_is_a_malformed_envelope(string path, string raw) =>
        Envelopes.Refuse(Envelopes.FullWithRaw(path, raw)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.OutOfRange, "$." + path));

    [Theory]
    [InlineData("v", "\"1\"")]
    [InlineData("v", "null")]
    [InlineData("v", "true")]
    [InlineData("clientPunchId", "null")]
    [InlineData("clientPunchId", "7")]
    [InlineData("deviceSeq", "\"311\"")]
    [InlineData("type", "null")]
    [InlineData("time", "null")]
    [InlineData("time", "\"2027-01-15T10:30:00.000-06:00\"")]
    [InlineData("time", "[]")]
    [InlineData("time.deviceWallClock", "null")]
    [InlineData("time.monotonicNs", "8200000000000")]
    [InlineData("time.lastSync", "\"x\"")]
    [InlineData("time.lastSync.serverInstant", "null")]
    [InlineData("time.lastSync.monotonicNs", "null")]
    [InlineData("time.lastSync.bootId", "null")]
    [InlineData("time.lastSync.bootId", "57")]
    [InlineData("captureTz", "null")]
    [InlineData("evidence", "null")]
    [InlineData("evidence", "[]")]
    [InlineData("evidence.location.lat", "19")]
    [InlineData("evidence.location.accuracyM", "null")]
    [InlineData("evidence.location.accuracyM", "\"12\"")]
    [InlineData("evidence.location.mocked", "\"false\"")]
    [InlineData("evidence.location.mocked", "null")]
    [InlineData("evidence.location.approximate", "0")]
    [InlineData("evidence.kioskIdentification.method", "null")]
    [InlineData("comment", "{}")]
    public void A_member_of_another_JSON_type_is_a_malformed_envelope(string path, string raw) =>
        Envelopes.Refuse(Envelopes.FullWithRaw(path, raw)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.WrongType, "$." + path));

    [Theory]
    [InlineData("v")]
    [InlineData("clientPunchId")]
    [InlineData("type")]
    [InlineData("time")]
    [InlineData("captureTz")]
    [InlineData("evidence")]
    [InlineData("time.deviceWallClock")]
    [InlineData("time.lastSync.serverInstant")]
    [InlineData("time.lastSync.monotonicNs")]
    [InlineData("time.lastSync.bootId")]
    [InlineData("evidence.location.lat")]
    [InlineData("evidence.location.lon")]
    [InlineData("evidence.location.accuracyM")]
    [InlineData("evidence.location.fixAt")]
    [InlineData("evidence.location.mocked")]
    [InlineData("evidence.location.approximate")]
    [InlineData("evidence.kioskIdentification.method")]
    public void A_required_member_that_is_absent_is_a_malformed_envelope(string path) =>
        Envelopes.Refuse(Envelopes.FullWithout(path)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.MissingMember, "$." + path));

    [Theory]
    [InlineData("", "$")]
    [InlineData("time", "$.time")]
    [InlineData("time.lastSync", "$.time.lastSync")]
    [InlineData("evidence", "$.evidence")]
    [InlineData("evidence.location", "$.evidence.location")]
    [InlineData("evidence.kioskIdentification", "$.evidence.kioskIdentification")]
    public void A_member_the_schema_does_not_have_is_a_malformed_envelope_without_its_name(string objectPath, string expectedPath)
    {
        var json = Envelopes.FullWith(tree =>
        {
            var target = tree;
            foreach (var name in objectPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                target = target[name]!.AsObject();
            }

            target["JuanPerez"] = "x";
        });

        var refusal = Envelopes.Refuse(json);

        refusal.ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.UnknownMember, expectedPath));
        refusal.ToString().ShouldNotContain("JuanPerez");
    }

    [Theory]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("-1")]
    public void Another_version_says_so_before_anything_else(string version)
    {
        // An envelope of version 2 would have members this reader does not know: the version is what to report.
        var json = Envelopes.FullWith(tree => tree["futureMember"] = "x").Replace("\"v\":1", $"\"v\":{version}", StringComparison.Ordinal);

        Envelopes.Refuse(json).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.UnsupportedVersion, "$.v"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"envelope\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void An_envelope_that_is_not_an_object_is_of_the_wrong_type(string json) =>
        Envelopes.Refuse(json).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.WrongType, "$"));

    [Theory]
    [InlineData("v", "1.0", "FloatingPointNumber")]
    [InlineData("v", "1E0", "FloatingPointNumber")]
    [InlineData("deviceSeq", "1E2", "FloatingPointNumber")]
    [InlineData("deviceSeq", "3.11e2", "FloatingPointNumber")]
    [InlineData("deviceSeq", "-0", "NegativeZero")]
    [InlineData("deviceSeq", "-0.0", "FloatingPointNumber")]
    [InlineData("deviceSeq", "9007199254740992", "IntegerOutOfSafeRange")]
    [InlineData("deviceSeq", "-9007199254740992", "IntegerOutOfSafeRange")]
    [InlineData("deviceSeq", "123456789012345678901234567890", "IntegerOutOfSafeRange")]
    [InlineData("evidence.location.accuracyM", "12.5", "FloatingPointNumber")]
    [InlineData("evidence.location.accuracyM", "12.0", "FloatingPointNumber")]
    public void A_number_outside_the_profile_is_refused_where_it_is_before_the_schema_looks(string path, string raw, string kind) =>
        Envelopes.Refuse(Envelopes.FullWithRaw(path, raw)).ShouldBe(new EnvelopeRefusal(Enum.Parse<EnvelopeErrorKind>(kind), "$." + path));

    [Fact]
    public void The_profile_is_checked_over_the_whole_envelope_before_the_schema()
    {
        // The unknown member comes first and the float sits under it, inside a value of the wrong type: the profile still speaks first.
        const string Json = """{"zz":{"a":[1,{"b":2.5}]},"v":2}""";

        Envelopes.Refuse(Json).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.FloatingPointNumber, "$.<key>.<key>[1].<key>"));
    }

    [Fact]
    public void A_negative_zero_is_refused_here_because_the_canonicalizer_of_the_ledger_would_write_it_as_zero()
    {
        // Jornada.Verifier.Jcs (frozen) writes -0 as 0; the device signed "-0", so the two would never agree on the bytes.
        Envelopes.JcsOf("""{"n":-0}""").ShouldBe(Envelopes.Utf8("""{"n":0}"""));

        Envelopes.Refuse(Envelopes.FullWithRaw("deviceSeq", "-0")).Kind.ShouldBe(EnvelopeErrorKind.NegativeZero);
    }

    [Fact]
    public void Bytes_that_are_not_UTF_8_or_not_one_JSON_value_are_invalid_JSON_at_the_root()
    {
        var full = Envelopes.Utf8(Envelopes.Full);
        byte[][] invalid =
        [
            [.. full[..20], 0xC3, 0x28, .. full[20..]],
            [.. full[..^1]],
            [.. full, .. "{}"u8],
            [.. full, .. "x"u8],
            [],
            "  "u8.ToArray(),
            Envelopes.Utf8(Envelopes.Full.Replace("\"v\": 1,", "\"v\": 1,,", StringComparison.Ordinal)),
            Envelopes.Utf8(Envelopes.Full.Replace("\"v\": 1,", "\"v\": 01,", StringComparison.Ordinal)),
            Envelopes.Utf8(Envelopes.Full.Replace("\"v\": 1,", "// comment\n\"v\": 1,", StringComparison.Ordinal)),
            Envelopes.Utf8(Envelopes.Full.Replace("\"v\": 1,", "'v': 1,", StringComparison.Ordinal)),
            Envelopes.Utf8(Envelopes.Full.Replace("\"57\"", "\"5\\x37\"", StringComparison.Ordinal)),
            Envelopes.Utf8(Envelopes.Full.Replace("\"57\"", "\"5\t7\"", StringComparison.Ordinal)),
            Envelopes.Utf8(Envelopes.Full.Replace("\"v\": 1", "\"v\": NaN", StringComparison.Ordinal)),
        ];

        foreach (var bytes in invalid)
        {
            Envelopes.Refuse(bytes).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.InvalidJson, "$"));
        }
    }

    [Fact]
    public void A_nesting_deeper_than_the_canonicalizer_takes_is_invalid_JSON()
    {
        // The envelope is the first level: 63 arrays under a member reach the limit, 64 pass it.
        var atTheLimit = new string('[', EnvelopeV1Reader.MaxDepth - 1) + new string(']', EnvelopeV1Reader.MaxDepth - 1);
        var beyond = new string('[', EnvelopeV1Reader.MaxDepth) + new string(']', EnvelopeV1Reader.MaxDepth);

        Envelopes.Refuse(Envelopes.FullWithRaw("comment", atTheLimit)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.WrongType, "$.comment"));
        Envelopes.Refuse(Envelopes.FullWithRaw("comment", beyond)).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.InvalidJson, "$"));
    }

    [Theory]
    [InlineData("""{"v":1,"v":1}""", "$")]
    [InlineData("""{"v":1,"\u0076":1}""", "$")]
    [InlineData("""{"v":1,"time":{"bootId":"1","boot\u0049d":"2"}}""", "$.time")]
    public void A_repeated_key_is_refused_however_it_is_spelled(string json, string path) =>
        Envelopes.Refuse(json).ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.DuplicateKey, path));

    [Theory]
    [InlineData("""{"v":1,"señal":"x"}""", "NonAsciiKey", "$")]
    [InlineData("""{"v":1,"se\u00f1al":"x"}""", "NonAsciiKey", "$")]
    [InlineData("""{"v":1,"evidence":{"ubicación":1}}""", "NonAsciiKey", "$.evidence")]
    [InlineData("""{"v":1,"key\ud800":1}""", "LoneSurrogate", "$")]
    [InlineData("""{"v":1,"comment":"a\ud800"}""", "LoneSurrogate", "$.comment")]
    [InlineData("""{"v":1,"comment":"\udc00a"}""", "LoneSurrogate", "$.comment")]
    [InlineData("""{"v":1,"comment":"\ud83d\ud83d"}""", "LoneSurrogate", "$.comment")]
    public void A_key_or_a_string_outside_the_profile_is_refused(string json, string kind, string path) =>
        Envelopes.Refuse(json).ShouldBe(new EnvelopeRefusal(Enum.Parse<EnvelopeErrorKind>(kind), path));

    [Fact]
    public void A_surrogate_pair_written_as_escapes_is_one_character()
    {
        var envelope = Envelopes.Read(Envelopes.Full.Replace("🚀", "\\ud83d\\ude80", StringComparison.Ordinal));

        envelope.Comment.ShouldBe("Llegué \"temprano\" 🚀");
        envelope.Canonical.EnvelopeJcs.ToArray().ShouldBe(Envelopes.Read(Envelopes.Full).Canonical.EnvelopeJcs.ToArray());
    }

    public static TheoryData<string, string, string, string[]> HostileEnvelopes() => new()
    {
        { """{"v":1,"evidence":{"location":{"lat":19.432608,"lon":-99.133209}}}""", "$.evidence.location.lat", "FloatingPointNumber", ["19.432608", "432608", "99.133209"] },
        { """{"v":1,"evidence":{"location":{"accuracyM":1.2345e2}}}""", "$.evidence.location.accuracyM", "FloatingPointNumber", ["1.2345", "2345e2"] },
        { """{"v":1,"employeeNumber":123456789012345678901234567890}""", "$.<key>", "IntegerOutOfSafeRange", ["123456789012345678901234567890", "1234567890", "employeeNumber"] },
        { """{"v":1,"Juan P\u00e9rez":1}""", "$", "NonAsciiKey", ["Juan", "rez"] },
        { """{"v":1,"José García":{"lat":1}}""", "$", "NonAsciiKey", ["Jos", "Garc"] },
        { """{"v":1,"Juan Perez":{"lat":19.432608}}""", "$.<key>.<key>", "FloatingPointNumber", ["Juan", "Perez", "19.432608", "lat"] },
        { """{"v":1,"JuanPerez":{"lat":19.4}}""", "$.<key>.<key>", "FloatingPointNumber", ["JuanPerez", "19.4"] },
        { """{"v":1,"a\nb":{"x":1.5}}""", "$.<key>.<key>", "FloatingPointNumber", ["1.5", "a\nb"] },
        { """{"v":1,"evidence":{"JuanPerez":1,"JuanPerez":2}}""", "$.evidence", "DuplicateKey", ["JuanPerez"] },
        { """{"v":1,"Juan Perez":1,"Juan\u0020Perez":2}""", "$", "DuplicateKey", ["Juan", "Perez"] },
        { """{"v":1,"comment":"SECRETCOMMENT\ud800"}""", "$.comment", "LoneSurrogate", ["SECRETCOMMENT"] },
        { """{"v":1,"JuanPerez\ud800":1}""", "$", "LoneSurrogate", ["JuanPerez"] },
        { """{"JuanPerez":"x" Zq}""", "$", "InvalidJson", ["JuanPerez", "Zq"] },
        { """{"comment":"SECRETCOMMENT\x41"}""", "$", "InvalidJson", ["SECRETCOMMENT", "comment"] },
        { """{"v":1,"clientPunchId":"0193F2A9-SECRET"}""", "$.clientPunchId", "InvalidFormat", ["0193F2A9", "SECRET"] },
        { """{"v":1,"JuanPerez":"x"}""", "$", "UnknownMember", ["JuanPerez"] },
        { """{"v":7,"JuanPerez":"x"}""", "$.v", "UnsupportedVersion", ["JuanPerez", "7"] },
    };

    [Theory]
    [MemberData(nameof(HostileEnvelopes))]
    public void A_refusal_carries_only_the_kind_and_a_path_of_names_of_the_schema(string json, string path, string kind, string[] secrets)
    {
        var refusal = Envelopes.Refuse(json);

        refusal.ShouldBe(new EnvelopeRefusal(Enum.Parse<EnvelopeErrorKind>(kind), path));
        foreach (var secret in secrets)
        {
            refusal.ToString().ShouldNotContain(secret, Case.Sensitive);
        }
    }

    [Fact]
    public void Every_path_of_a_refusal_is_made_of_names_of_the_schema_the_mask_and_indexes()
    {
        // A deterministic sweep: every member of the complete envelope replaced, one at a time, by values of every JSON type and by an object with an
        // unknown key holding a float. Whatever the refusal, its path uses only the names 07 has at that place.
        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            "v", "clientPunchId", "employeeId", "deviceId", "deviceSeq", "type", "breakType", "segmentKind", "time", "captureTz", "evidence", "comment",
            "appVersion", "deviceWallClock", "monotonicNs", "bootId", "lastSync", "serverInstant", "timeToken", "location", "qr", "selfieSha256",
            "kioskIdentification", "lat", "lon", "accuracyM", "fixAt", "mocked", "approximate", "method", "employeeNumber", "pinCipher", "cardToken",
        };
        string[] values = ["null", "true", "-1", "0", "1.5", "\"SECRET\"", "[]", "[1.5]", "{}", """{"SECRET":1.5}""", """{"SECRET":"x"}"""];
        var paths = new List<string>();
        Collect(Envelopes.FullTree(), string.Empty, paths);
        paths.Count.ShouldBe(35);

        foreach (var path in paths)
        {
            foreach (var value in values)
            {
                if (EnvelopeV1Reader.TryRead(Envelopes.Utf8(Envelopes.FullWithRaw(path, value)), JcsCanonicalJson.Instance, out _, out var refusal))
                {
                    continue;
                }

                refusal.ToString().ShouldNotContain("SECRET");
                refusal.Path.ShouldStartWith("$");
                foreach (var segment in refusal.Path[1..].Split('.', StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = segment.Split('[')[0];
                    (names.Contains(name) || name == EnvelopeRefusal.MaskedKey).ShouldBeTrue($"{path} = {value}: {refusal}");
                }
            }
        }

        static void Collect(JsonObject value, string prefix, List<string> into)
        {
            foreach (var (name, node) in value)
            {
                into.Add(prefix + name);
                if (node is JsonObject child)
                {
                    Collect(child, prefix + name + ".", into);
                }
            }
        }
    }

    [Fact]
    public void The_canonical_forms_are_the_JCS_of_the_JSON_received_and_their_SHA_256()
    {
        var envelope = Envelopes.Read(Envelopes.Full);
        var tree = Envelopes.FullTree();

        envelope.Canonical.EnvelopeJcs.ToArray().ShouldBe(Envelopes.JcsOf(Envelopes.Full));
        envelope.Canonical.EnvelopeSha256.ToArray().ShouldBe(System.Security.Cryptography.SHA256.HashData(Envelopes.JcsOf(Envelopes.Full)));
        envelope.Canonical.ClaimedTimeJcs.ToArray().ShouldBe(Envelopes.JcsOf(tree["time"]!.ToJsonString()));
        envelope.Canonical.ClaimedTimeJcsSha256.ToArray().ShouldBe(System.Security.Cryptography.SHA256.HashData(Envelopes.JcsOf(tree["time"]!.ToJsonString())));
        Encoding.UTF8.GetString(envelope.Canonical.ClaimedTimeJcs.Span).ShouldBe(
            """{"bootId":"57","deviceWallClock":"2027-01-15T10:30:00.000-06:00","lastSync":{"bootId":"57","monotonicNs":"1000000000000","serverInstant":"2027-01-15T14:00:00.000Z","timeToken":"q0ZrAAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxw"},"monotonicNs":"8200000000000"}""");
    }

    [Fact]
    public void The_claimed_time_keeps_the_text_the_device_wrote_even_where_the_parsed_clock_normalizes_it()
    {
        // D50: lowercase t and z, -00:00 and nine decimals parse to an OffsetDateTime that formats otherwise; the claimed time keeps the text received.
        const string Text = "2027-01-15t10:30:00.123456789-00:00";
        var envelope = Envelopes.Read(Envelopes.FullWithRaw("time.deviceWallClock", $"\"{Text}\""));

        envelope.Time.DeviceWallClock.Offset.ShouldBe(Offset.Zero);
        Encoding.UTF8.GetString(envelope.Canonical.ClaimedTimeJcs.Span).ShouldContain($"\"deviceWallClock\":\"{Text}\"");
    }

    [Fact]
    public void The_same_time_block_in_another_spelling_has_the_same_claimed_time_and_one_changed_value_does_not()
    {
        // TST-096 (e), the pure part: whitespace, order of members and \u00e1 against á do not change the claimed time nor its hash; one value does.
        const string Time = """{"deviceWallClock":"2027-01-15T10:30:00.000-06:00","monotonicNs":"8200000000000","bootId":"á57","lastSync":null}""";
        const string Respelled = """{ "lastSync" : null , "bootId" : "\u00e157" ,"monotonicNs":"8200000000000",  "deviceWallClock" : "2027-01-15T10:30:00.000-06:00" }""";
        const string Changed = """{"deviceWallClock":"2027-01-15T10:30:00.001-06:00","monotonicNs":"8200000000000","bootId":"á57","lastSync":null}""";

        var original = Envelopes.Read(Envelopes.FullWithRaw("time", Time)).Canonical;
        var respelled = Envelopes.Read(Envelopes.FullWithRaw("time", Respelled)).Canonical;
        var changed = Envelopes.Read(Envelopes.FullWithRaw("time", Changed)).Canonical;

        respelled.ClaimedTimeJcs.ToArray().ShouldBe(original.ClaimedTimeJcs.ToArray());
        respelled.ClaimedTimeJcsSha256.ToArray().ShouldBe(original.ClaimedTimeJcsSha256.ToArray());
        changed.ClaimedTimeJcsSha256.ToArray().ShouldNotBe(original.ClaimedTimeJcsSha256.ToArray());
    }

    [Fact]
    public void The_claimed_time_comes_from_the_time_block_alone_and_the_envelope_hash_from_everything()
    {
        var original = Envelopes.Read(Envelopes.Full).Canonical;
        var otherComment = Envelopes.Read(Envelopes.FullWith(tree => tree["comment"] = "otro")).Canonical;

        otherComment.ClaimedTimeJcs.ToArray().ShouldBe(original.ClaimedTimeJcs.ToArray());
        otherComment.EnvelopeSha256.ToArray().ShouldNotBe(original.EnvelopeSha256.ToArray());
    }

    [Fact]
    public void The_longest_time_block_the_schema_allows_fits_the_claimed_time_of_06()
    {
        // 06 ENT-Punch ClaimedTimeJcs is varbinary(2000). The worst case: every free string at its maxLength of control characters (six bytes each in JCS,
        // the most any code point takes), the longest clock this reader takes and twenty-digit counters.
        var control = new string('\u0001', 64);
        var time = new JsonObject
        {
            ["deviceWallClock"] = "2027-01-15T10:30:00.123456789-06:00",
            ["monotonicNs"] = new string('9', 20),
            ["bootId"] = control,
            ["lastSync"] = new JsonObject
            {
                ["serverInstant"] = "2027-01-15T14:00:00.000Z",
                ["monotonicNs"] = new string('9', 20),
                ["bootId"] = control,
                ["timeToken"] = new string('\u0001', 128),
            },
        };

        var envelope = Envelopes.Read(Envelopes.FullWith(tree => tree["time"] = time));

        envelope.Canonical.ClaimedTimeJcs.Length.ShouldBeLessThanOrEqualTo(2000);
        envelope.Canonical.ClaimedTimeJcs.Length.ShouldBeGreaterThan(1700, "the case is the worst one: every free string escaped");
    }

    [Fact]
    public void An_envelope_read_from_an_element_of_the_batch_is_the_one_read_from_its_bytes()
    {
        var batch = $$"""{"batchId":"0193f2d0-0000-7000-8000-00000000aa01","items":[{"envelope":{{Envelopes.Full}},"signature":null}]}""";
        using var document = JsonDocument.Parse(batch);
        var element = document.RootElement.GetProperty("items")[0].GetProperty("envelope");

        EnvelopeV1Reader.TryRead(element, JcsCanonicalJson.Instance, out var fromElement, out var refusal).ShouldBeTrue(refusal?.ToString());

        fromElement.Canonical.EnvelopeJcs.ToArray().ShouldBe(Envelopes.Read(Envelopes.Full).Canonical.EnvelopeJcs.ToArray());
    }

    [Fact]
    public void An_element_of_the_batch_is_read_from_its_raw_text_so_a_repeated_key_is_still_seen()
    {
        // JsonDocument keeps both members of a repeated key; reading the element's raw text keeps the refusal.
        using var document = JsonDocument.Parse("""{"envelope":{"v":1,"v":1}}""");

        EnvelopeV1Reader.TryRead(document.RootElement.GetProperty("envelope"), JcsCanonicalJson.Instance, out _, out var refusal).ShouldBeFalse();

        refusal.ShouldBe(new EnvelopeRefusal(EnvelopeErrorKind.DuplicateKey, "$"));
    }

    [Fact]
    public void The_envelope_and_its_parts_never_write_their_values()
    {
        var envelope = Envelopes.Read(Envelopes.Full);

        envelope.ToString().ShouldBe(nameof(EnvelopeV1));
        envelope.Time.ToString().ShouldBe(nameof(EnvelopeV1Time));
        envelope.Time.LastSync!.ToString().ShouldBe(nameof(EnvelopeV1LastSync));
        envelope.Evidence.ToString().ShouldBe(nameof(EnvelopeV1Evidence));
        envelope.Evidence.Location!.ToString().ShouldBe(nameof(EnvelopeV1Location));
        envelope.Evidence.KioskIdentification!.ToString().ShouldBe(nameof(EnvelopeV1Kiosk));
        envelope.Canonical.ToString().ShouldBe(nameof(EnvelopeCanonicalForms));
    }

    [Fact]
    public void The_envelope_gives_RN_007_its_clocks_and_its_anchor_with_what_the_caller_knows()
    {
        var envelope = Envelopes.Read(Envelopes.Full);
        var received = Instant.FromUtc(2027, 1, 15, 18, 0);

        var input = envelope.ToTrustedTimeInput(capturedOffline: true, TimeTokenVerdict.Valid, lastClockOffsetMs: -1500, received);

        input.ShouldBe(new TrustedTimeInput(
            CapturedOffline: true,
            DeviceWallClock: envelope.Time.DeviceWallClock,
            MonotonicNs: 8_200_000_000_000,
            BootId: "57",
            LastSync: new LastSyncClaim(Instant.FromUtc(2027, 1, 15, 14, 0), 1_000_000_000_000, "57", TimeTokenVerdict.Valid),
            LastClockOffsetMs: -1500,
            ServerReceivedAt: received));
    }

    [Fact]
    public void Without_lastSync_the_verdict_on_a_seal_is_ignored_and_RN_007_has_no_anchor()
    {
        var envelope = Envelopes.Read(Envelopes.Minimal);

        envelope.ToTrustedTimeInput(capturedOffline: true, TimeTokenVerdict.Valid, null, Instant.FromUtc(2027, 1, 15, 18, 0)).LastSync.ShouldBeNull();
        envelope.ToTrustedTimeInput(capturedOffline: false, TimeTokenVerdict.Missing, null, Instant.FromUtc(2027, 1, 15, 18, 0)).CapturedOffline.ShouldBeFalse();
    }

    [Fact]
    public void A_verdict_that_contradicts_the_presence_of_the_timeToken_is_a_fault_of_the_caller()
    {
        var withToken = Envelopes.Read(Envelopes.Full);
        var withoutToken = Envelopes.Read(Envelopes.FullWithRaw("time.lastSync.timeToken", "null"));
        var received = Instant.FromUtc(2027, 1, 15, 18, 0);

        Should.Throw<ArgumentException>(() => withToken.ToTrustedTimeInput(true, TimeTokenVerdict.Missing, null, received));
        Should.Throw<ArgumentException>(() => withoutToken.ToTrustedTimeInput(true, TimeTokenVerdict.Valid, null, received));
        Should.Throw<ArgumentException>(() => withoutToken.ToTrustedTimeInput(true, TimeTokenVerdict.Invalid, null, received));
        withoutToken.ToTrustedTimeInput(true, TimeTokenVerdict.Missing, null, received).LastSync!.Token.ShouldBe(TimeTokenVerdict.Missing);
        withToken.ToTrustedTimeInput(true, TimeTokenVerdict.Invalid, null, received).LastSync!.Token.ShouldBe(TimeTokenVerdict.Invalid);
    }

    [Theory]
    [InlineData("0000-01-01T00:00:00.000+18:00")]
    [InlineData("9999-12-31T23:59:59.999999999Z")]
    [InlineData("9999-12-31T23:59:59.999-00:00")]
    [InlineData("0000-01-01T00:00:00-00:00")]
    public void The_extreme_clocks_this_reader_accepts_go_through_the_core_of_RN_007_without_a_fault(string clock)
    {
        var envelope = Envelopes.Read(Envelopes.FullWithRaw("time.deviceWallClock", $"\"{clock}\""));
        var received = Instant.FromUtc(2027, 1, 15, 18, 0);

        foreach (var offset in new int?[] { null, int.MinValue, int.MaxValue })
        {
            foreach (var verdict in new[] { TimeTokenVerdict.Valid, TimeTokenVerdict.Invalid })
            {
                var input = envelope.ToTrustedTimeInput(capturedOffline: true, verdict, offset, received);

                var result = TrustedTimeCalculator.Compute(input, Duration.FromDays(14), Duration.FromSeconds(300));

                result.TrustedAt.ShouldBeLessThanOrEqualTo(received);
            }
        }
    }

    [Fact]
    public void The_enums_of_the_envelope_are_the_vocabulary_of_the_punch()
    {
        // The reader lives in Domain and keeps the lists of 07; the columns of time.Punch keep theirs in PunchVocabulary: the two must not drift.
        EnvelopeV1.PunchTypes.ShouldBe(PunchVocabulary.PunchTypes);
        EnvelopeV1.BreakTypes.ShouldBe(PunchVocabulary.BreakTypes);
    }
}
