using Jornada.SharedKernel;

namespace Jornada.Modules.FxR7Violator.Contracts.Ids;

/// <summary>
/// An "id" that implements <see cref="IStronglyTypedId{TSelf}"/> (which only demands a <c>Guid Value</c>) and also carries a CURP: used by an integration event, the CURP
/// would travel with it. Rule 7 must not take it for a strongly typed id.
/// </summary>
/// <param name="Value">The identifier.</param>
/// <param name="Curp">Personal data riding along with the id: not allowed.</param>
public readonly record struct FxWorkerRef(Guid Value, string Curp) : IStronglyTypedId<FxWorkerRef>
{
    public static FxWorkerRef New(TimeProvider timeProvider) => new(Guid.CreateVersion7(timeProvider.GetUtcNow()), string.Empty);

    public static FxWorkerRef From(Guid value) => new(value, string.Empty);

    public static FxWorkerRef Parse(string s, IFormatProvider? provider) =>
        TryParse(s, provider, out var result) ? result : throw new FormatException("The value is not an identifier.");

    public static bool TryParse(string? s, IFormatProvider? provider, out FxWorkerRef result)
    {
        var parsed = Guid.TryParse(s, provider, out var value);
        result = new FxWorkerRef(value, string.Empty);
        return parsed;
    }
}
