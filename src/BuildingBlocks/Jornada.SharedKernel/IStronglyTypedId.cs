namespace Jornada.SharedKernel;

/// <summary>
/// A strongly typed identifier backed by a <see cref="Guid"/> (UUIDv7 for new ids, 05 §13.2). Implementations are
/// <c>readonly record struct</c>s so that a <c>TenantId</c> can never be passed where an <c>EmployeeId</c> is expected.
/// <see cref="Guid.Empty"/> is never a valid id.
/// </summary>
/// <typeparam name="TSelf">The implementing type.</typeparam>
public interface IStronglyTypedId<TSelf> : IEquatable<TSelf>, IParsable<TSelf>
    where TSelf : struct, IStronglyTypedId<TSelf>
{
    /// <summary>The underlying value. It is <see cref="Guid.Empty"/> only for <c>default(TSelf)</c>, which is not a valid id.</summary>
    Guid Value { get; }

    /// <summary>
    /// Creates a new UUIDv7 whose timestamp comes from <paramref name="timeProvider"/> (never from the system clock directly),
    /// so tests with a fake clock are deterministic.
    /// </summary>
    static abstract TSelf New(TimeProvider timeProvider);

    /// <summary>Wraps an existing value (for example one read from the database). Throws for <see cref="Guid.Empty"/>.</summary>
    static abstract TSelf From(Guid value);
}
