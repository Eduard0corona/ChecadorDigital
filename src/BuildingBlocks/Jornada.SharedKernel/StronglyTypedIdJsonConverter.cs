using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jornada.SharedKernel;

/// <summary>
/// Serialises a strongly typed id as a plain lower-case UUID string (also when used as a dictionary key), never as an
/// object. Reading is strict (see <see cref="IStronglyTypedId{TSelf}"/>); an invalid value or the empty id fails, in both
/// directions, without echoing the offending text.
/// </summary>
/// <typeparam name="TId">The strongly typed id.</typeparam>
public sealed class StronglyTypedIdJsonConverter<TId> : JsonConverter<TId>
    where TId : struct, IStronglyTypedId<TId>
{
    /// <inheritdoc />
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? ParseOrThrow(reader.GetString()) : throw Invalid();

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(Format(value));
    }

    /// <inheritdoc />
    public override TId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ParseOrThrow(reader.GetString());

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(Format(value));
    }

    private static TId ParseOrThrow(string? text) =>
        TId.TryParse(text, provider: null, out var id) ? id : throw Invalid();

    private static string Format(TId value) =>
        value.Value == Guid.Empty ? throw new JsonException("The empty identifier cannot be serialised.") : value.ToString()!;

    private static JsonException Invalid() => new("The value is not a valid identifier (canonical UUID, not empty).");
}
