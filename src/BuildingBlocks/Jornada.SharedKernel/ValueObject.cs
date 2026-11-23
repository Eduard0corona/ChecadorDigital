namespace Jornada.SharedKernel;

/// <summary>
/// Base class for value objects: two instances are equal when all their equality components are equal (and they are of the
/// same concrete type), with no identity of their own.
/// </summary>
public abstract class ValueObject : IEquatable<ValueObject>
{
    /// <summary>
    /// The values that define equality, in a fixed order. Components are compared with <see cref="object.Equals(object, object)"/>,
    /// so nested value objects, strings and value types compare by value; collections must be flattened by the derived type.
    /// </summary>
    protected abstract IEnumerable<object?> GetEqualityComponents();

    /// <inheritdoc />
    public bool Equals(ValueObject? other) =>
        other is not null
        && (ReferenceEquals(this, other)
            || (GetType() == other.GetType() && GetEqualityComponents().SequenceEqual(other.GetEqualityComponents())));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ValueObject);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(GetType());
        foreach (var component in GetEqualityComponents())
        {
            hash.Add(component);
        }

        return hash.ToHashCode();
    }

    /// <summary>Equality by components.</summary>
    public static bool operator ==(ValueObject? left, ValueObject? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Inequality by components.</summary>
    public static bool operator !=(ValueObject? left, ValueObject? right) => !(left == right);
}
