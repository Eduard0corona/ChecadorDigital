using System.Globalization;
using System.Text.Json.Serialization;

namespace Jornada.SharedKernel;

/// <summary>Identifier of a tenant (a customer organisation). Every tenant-owned row carries it (05 §4).</summary>
[JsonConverter(typeof(StronglyTypedIdJsonConverter<TenantId>))]
public readonly record struct TenantId : IStronglyTypedId<TenantId>
{
    private TenantId(Guid value) => Value = value;

    /// <inheritdoc />
    public Guid Value { get; }

    /// <inheritdoc />
    public static TenantId New(TimeProvider timeProvider) => new(StronglyTypedIds.NewGuid(timeProvider));

    /// <inheritdoc />
    public static TenantId From(Guid value) => new(StronglyTypedIds.Require(value));

    /// <summary>Strict parse of the canonical UUID text; throws <see cref="FormatException"/> otherwise.</summary>
    public static TenantId Parse(string s) => Parse(s, provider: null);

    /// <inheritdoc />
    public static TenantId Parse(string s, IFormatProvider? provider) => new(StronglyTypedIds.Parse(s));

    /// <summary>Strict parse of the canonical UUID text; returns <c>false</c> for anything else, including the empty UUID.</summary>
    public static bool TryParse(string? s, out TenantId result) => TryParse(s, provider: null, out result);

    /// <inheritdoc />
    public static bool TryParse(string? s, IFormatProvider? provider, out TenantId result)
    {
        var parsed = StronglyTypedIds.TryParse(s, out var value);
        result = parsed ? new TenantId(value) : default;
        return parsed;
    }

    /// <summary>The lower-case canonical UUID, the only textual form used on the wire.</summary>
    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}
