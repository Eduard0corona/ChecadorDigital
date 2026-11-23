using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>The contract every strongly typed id must meet. One concrete subclass per id type runs all of it.</summary>
public abstract class StronglyTypedIdContractTests<TId>
    where TId : struct, IStronglyTypedId<TId>
{
    private static readonly DateTimeOffset Start = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private const string Canonical = "0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b";

    [Fact]
    public void New_creates_a_uuid_v7_whose_timestamp_comes_from_the_time_provider()
    {
        var time = new FakeTimeProvider(Start);

        var id = TId.New(time);

        id.Value.Version.ShouldBe(7);
        UnixMilliseconds(id.Value).ShouldBe(Start.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void Ids_created_later_sort_after_ids_created_earlier()
    {
        var time = new FakeTimeProvider(Start);
        var ids = new List<TId>();
        for (var i = 0; i < 20; i++)
        {
            ids.Add(TId.New(time));
            time.Advance(TimeSpan.FromMilliseconds(3));
        }

        var asBytes = ids.Select(id => Convert.ToHexString(id.Value.ToByteArray(bigEndian: true))).ToList();
        asBytes.ShouldBe(asBytes.Order(StringComparer.Ordinal).ToList());
        ids.Distinct().Count().ShouldBe(ids.Count);
    }

    [Fact]
    public void New_rejects_a_null_time_provider()
    {
        Should.Throw<ArgumentNullException>(() => TId.New(null!));
    }

    [Fact]
    public void New_never_returns_the_empty_id()
    {
        TId.New(new FakeTimeProvider(Start)).Value.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public void From_wraps_a_guid_and_rejects_the_empty_one()
    {
        var guid = Guid.Parse(Canonical);

        TId.From(guid).Value.ShouldBe(guid);
        Should.Throw<ArgumentException>(() => TId.From(Guid.Empty));
    }

    [Fact]
    public void The_default_value_is_the_empty_uuid_and_differs_from_any_real_id()
    {
        default(TId).Value.ShouldBe(Guid.Empty);
        default(TId).ShouldNotBe(TId.From(Guid.Parse(Canonical)));
    }

    [Fact]
    public void ToString_is_the_lower_case_canonical_uuid()
    {
        var id = TId.From(Guid.Parse(Canonical.ToUpperInvariant()));

        id.ToString().ShouldBe(Canonical);
    }

    [Fact]
    public void Parse_round_trips_ToString()
    {
        var id = TId.New(new FakeTimeProvider(Start));

        TId.Parse(id.ToString()!, null).ShouldBe(id);
        TId.TryParse(id.ToString(), null, out var parsed).ShouldBeTrue();
        parsed.ShouldBe(id);
    }

    [Fact]
    public void Parse_accepts_upper_case_hexadecimal_and_normalises_it_to_lower_case()
    {
        TId.TryParse(Canonical.ToUpperInvariant(), null, out var parsed).ShouldBeTrue();

        parsed.ToString().ShouldBe(Canonical);
    }

    [Theory]
    [MemberData(nameof(InvalidIdTexts.All), MemberType = typeof(InvalidIdTexts))]
    public void TryParse_rejects_anything_that_is_not_the_canonical_non_empty_uuid(string text)
    {
        TId.TryParse(text, null, out var parsed).ShouldBeFalse();

        parsed.ShouldBe(default);
    }

    [Theory]
    [MemberData(nameof(InvalidIdTexts.All), MemberType = typeof(InvalidIdTexts))]
    public void Parse_throws_for_invalid_text_without_echoing_it(string text)
    {
        var exception = Should.Throw<FormatException>(() => TId.Parse(text, null));

        if (text.Trim().Length > 3)
        {
            exception.Message.ShouldNotContain(text.Trim());
        }
    }

    [Fact]
    public void A_null_text_is_never_a_valid_id()
    {
        TId.TryParse(null, null, out var parsed).ShouldBeFalse();
        parsed.ShouldBe(default);
        Should.Throw<ArgumentNullException>(() => TId.Parse(null!, null));
    }

    [Fact]
    public void Json_serialises_as_a_lower_case_string_and_reads_it_back()
    {
        var id = TId.From(Guid.Parse(Canonical));

        var json = JsonSerializer.Serialize(id);

        json.ShouldBe($"\"{Canonical}\"");
        JsonSerializer.Deserialize<TId>(json).ShouldBe(id);
    }

    [Fact]
    public void Json_works_inside_objects_and_as_a_dictionary_key()
    {
        var id = TId.From(Guid.Parse(Canonical));

        var dto = JsonSerializer.Serialize(new Holder(id, new Dictionary<TId, int> { [id] = 7 }, null));

        dto.ShouldBe($"{{\"Id\":\"{Canonical}\",\"Counts\":{{\"{Canonical}\":7}},\"Optional\":null}}");
        var back = JsonSerializer.Deserialize<Holder>(dto)!;
        back.Id.ShouldBe(id);
        back.Counts[id].ShouldBe(7);
        back.Optional.ShouldBeNull();
    }

    [Theory]
    [InlineData("\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("\"not-a-uuid\"")]
    [InlineData("\"{0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b}\"")]
    [InlineData("\"\"")]
    [InlineData("12345")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("{\"value\":\"0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b\"}")]
    public void Json_rejects_invalid_values_without_echoing_them(string json)
    {
        var exception = Should.Throw<JsonException>(() => JsonSerializer.Deserialize<TId>(json));

        ShouldNotEcho(exception, json);
    }

    // ReadAsPropertyName: an invalid id as the key of a dictionary must not come back in the message either.
    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("{0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b}")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Json_rejects_an_invalid_dictionary_key_without_echoing_it(string key)
    {
        var json = $"{{\"Id\":\"{Canonical}\",\"Counts\":{{\"{key}\":7}},\"Optional\":null}}";

        var exception = Should.Throw<JsonException>(() => JsonSerializer.Deserialize<Holder>(json));

        ShouldNotEcho(exception, key);
    }

    // The input without its JSON quotes; very short inputs ("", null, true) could appear in any message by chance.
    private static void ShouldNotEcho(Exception exception, string json)
    {
        var inner = json.Trim().Trim('"');
        if (inner.Length > 3)
        {
            exception.Message.ShouldNotContain(inner);
        }
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("\"\"")]
    public void The_converter_itself_signals_invalid_input_with_a_JsonException_not_a_framework_exception(string json)
    {
        Should.Throw<JsonException>(() => ReadWithConverter(json));
    }

    [Fact]
    public void Json_refuses_to_write_the_empty_id()
    {
        Should.Throw<JsonException>(() => JsonSerializer.Serialize(default(TId)));
    }

    private static TId ReadWithConverter(string json)
    {
        var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(json));
        reader.Read();
        return new StronglyTypedIdJsonConverter<TId>().Read(ref reader, typeof(TId), JsonSerializerOptions.Default);
    }

    private static long UnixMilliseconds(Guid guid)
    {
        var bytes = guid.ToByteArray(bigEndian: true);
        long milliseconds = 0;
        for (var i = 0; i < 6; i++)
        {
            milliseconds = (milliseconds << 8) | bytes[i];
        }

        return milliseconds;
    }

    private sealed record Holder(TId Id, Dictionary<TId, int> Counts, TId? Optional);
}

public sealed class TenantIdTests : StronglyTypedIdContractTests<TenantId>;

public sealed class UserIdTests : StronglyTypedIdContractTests<UserId>;

public sealed class EmployeeIdTests : StronglyTypedIdContractTests<EmployeeId>;

/// <summary>Texts that must never parse as an id. Kept outside the generic contract class so that the data source is not a static member of a generic type.</summary>
public static class InvalidIdTexts
{
    public static TheoryData<string> All() =>
    [
        string.Empty,
        " ",
        " 0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b",
        "0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b ",
        "0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b\n",
        "{0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b}",
        "(0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b)",
        "0192f4a07b3c7d2e8a1f3c4d5e6f7a8b",
        "urn:uuid:0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b",
        "0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8",
        "0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8bc",
        "0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8g",
        "not-a-uuid",
        "00000000-0000-0000-0000-000000000000",
    ];
}
