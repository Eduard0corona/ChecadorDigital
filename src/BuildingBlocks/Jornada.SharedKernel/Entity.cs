namespace Jornada.SharedKernel;

/// <summary>
/// Base class for entities. Two entities are equal when they have the same concrete type and the same <see cref="Id"/>,
/// regardless of the rest of their state (identity equality). The identifier is assigned at construction, never by the database,
/// so there are no transient (id-less) instances and equality is stable for the whole life of the object.
/// </summary>
/// <typeparam name="TId">Identifier type, normally a strongly typed id such as <see cref="TenantId"/>.</typeparam>
public abstract class Entity<TId> : IEquatable<Entity<TId>>
    where TId : notnull, IEquatable<TId>
{
    /// <summary>Creates the entity. <paramref name="id"/> must not be the default value (for strongly typed ids, <see cref="Guid.Empty"/>).</summary>
    protected Entity(TId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (EqualityComparer<TId>.Default.Equals(id, default!))
        {
            throw new ArgumentException("The entity id must not be the default value.", nameof(id));
        }

        Id = id;
    }

    /// <summary>The identity of the entity.</summary>
    public TId Id { get; }

    /// <inheritdoc />
    public bool Equals(Entity<TId>? other) =>
        other is not null
        && (ReferenceEquals(this, other) || (GetType() == other.GetType() && Id.Equals(other.Id)));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Entity<TId>);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GetType(), Id);

    /// <summary>Identity equality.</summary>
    public static bool operator ==(Entity<TId>? left, Entity<TId>? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Identity inequality.</summary>
    public static bool operator !=(Entity<TId>? left, Entity<TId>? right) => !(left == right);
}
