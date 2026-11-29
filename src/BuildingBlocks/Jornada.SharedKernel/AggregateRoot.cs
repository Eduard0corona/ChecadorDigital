using System.ComponentModel.DataAnnotations.Schema;

namespace Jornada.SharedKernel;

/// <summary>
/// Entity that is the consistency boundary of a module and collects the <see cref="IDomainEvent"/>s it raises while it is
/// modified. The persistence dispatches <see cref="DomainEvents"/> before the commit, from a SaveChanges interceptor (05 §3.5), and then
/// calls <see cref="ClearDomainEvents"/>; the interceptor arrives with the first block whose aggregates raise domain events (BLK-F0-004
/// delivers the persistence base without it).
/// </summary>
/// <typeparam name="TId">Identifier type, normally a strongly typed id.</typeparam>
public abstract class AggregateRoot<TId> : Entity<TId>
    where TId : notnull, IEquatable<TId>
{
    private readonly List<IDomainEvent> _domainEvents = [];
    private readonly IReadOnlyCollection<IDomainEvent> _readOnlyDomainEvents;

    /// <inheritdoc />
    protected AggregateRoot(TId id)
        : base(id) => _readOnlyDomainEvents = _domainEvents.AsReadOnly();

    /// <summary>Live read-only view of the events raised and not yet dispatched, in the order they were raised. Not persisted.</summary>
    [NotMapped]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _readOnlyDomainEvents;

    /// <summary>Removes the pending events once they have been dispatched.</summary>
    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>Records an event raised by a state change of this aggregate.</summary>
    protected void Raise(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _domainEvents.Add(domainEvent);
    }
}
