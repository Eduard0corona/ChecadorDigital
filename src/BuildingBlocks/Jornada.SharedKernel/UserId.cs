using System.Globalization;
using System.Text.Json.Serialization;

namespace Jornada.SharedKernel;

/// <summary>Identifier of a user of the platform (login identity), served by the identity host.</summary>
[JsonConverter(typeof(StronglyTypedIdJsonConverter<UserId>))]
public readonly record struct UserId : IStronglyTypedId<UserId>
{
    private UserId(Guid value) => Value = value;

    /// <inheritdoc />
    public Guid Value { get; }

    /// <inheritdoc />
    public static UserId New(TimeProvider timeProvider) => new(StronglyTypedIds.NewGuid(timeProvider));

    /// <inheritdoc />
    public static UserId From(Guid value) => new(StronglyTypedIds.Require(value));

    /// <summary>Strict parse of the canonical UUID text; throws <see cref="FormatException"/> otherwise.</summary>
    public static UserId Parse(string s) => Parse(s, provider: null);

    /// <inheritdoc />
    public static UserId Parse(string s, IFormatProvider? provider) => new(StronglyTypedIds.Parse(s));

    /// <summary>Strict parse of the canonical UUID text; returns <c>false</c> for anything else, including the empty UUID.</summary>
    public static bool TryParse(string? s, out UserId result) => TryParse(s, provider: null, out result);

    /// <inheritdoc />
    public static bool TryParse(string? s, IFormatProvider? provider, out UserId result)
    {
        var parsed = StronglyTypedIds.TryParse(s, out var value);
        result = parsed ? new UserId(value) : default;
        return parsed;
    }

    /// <summary>The lower-case canonical UUID, the only textual form used on the wire.</summary>
    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}
