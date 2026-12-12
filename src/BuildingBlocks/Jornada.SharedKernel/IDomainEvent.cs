using NodaTime;

namespace Jornada.SharedKernel;

/// <summary>
/// A fact that happened inside a module (05 §3.5). Domain events are dispatched inside the module before the commit, in the
/// same transaction. They never cross a module boundary: that is what integration events in <c>*.Contracts</c> are for.
/// </summary>
public interface IDomainEvent
{
    /// <summary>
    /// The instant the event happened. DECISION: a NodaTime <see cref="Instant"/> and not a <see cref="DateTimeOffset"/>, because
    /// the domain works with NodaTime types (ADR-015, 05 §12); <see cref="DateTimeOffset"/> is reserved for the API contract and
    /// for the wall-clock time captured by a device. Always obtained from an injected <see cref="IClock"/>.
    /// </summary>
    Instant OccurredAt { get; }
}
