using System.Globalization;
using System.Text.Json.Serialization;

namespace Jornada.SharedKernel;

/// <summary>Identifier of an employee (a person whose working time is recorded).</summary>
[JsonConverter(typeof(StronglyTypedIdJsonConverter<EmployeeId>))]
public readonly record struct EmployeeId : IStronglyTypedId<EmployeeId>
{
    private EmployeeId(Guid value) => Value = value;

    /// <inheritdoc />
    public Guid Value { get; }

    /// <inheritdoc />
    public static EmployeeId New(TimeProvider timeProvider) => new(StronglyTypedIds.NewGuid(timeProvider));

    /// <inheritdoc />
    public static EmployeeId From(Guid value) => new(StronglyTypedIds.Require(value));

    /// <summary>Strict parse of the canonical UUID text; throws <see cref="FormatException"/> otherwise.</summary>
    public static EmployeeId Parse(string s) => Parse(s, provider: null);

    /// <inheritdoc />
    public static EmployeeId Parse(string s, IFormatProvider? provider) => new(StronglyTypedIds.Parse(s));

    /// <summary>Strict parse of the canonical UUID text; returns <c>false</c> for anything else, including the empty UUID.</summary>
    public static bool TryParse(string? s, out EmployeeId result) => TryParse(s, provider: null, out result);

    /// <inheritdoc />
    public static bool TryParse(string? s, IFormatProvider? provider, out EmployeeId result)
    {
        var parsed = StronglyTypedIds.TryParse(s, out var value);
        result = parsed ? new EmployeeId(value) : default;
        return parsed;
    }

    /// <summary>The lower-case canonical UUID, the only textual form used on the wire.</summary>
    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}
