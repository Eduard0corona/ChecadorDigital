namespace Jornada.Application;

/// <summary>
/// The transactional outbox (05 §9.1, ADR-011): an integration event added here is written in the same SQL transaction as the command that adds it, so it
/// is published if and only if the command commits. A consumer receives it at least once, later, from the dispatcher of the worker.
/// </summary>
/// <remarks>
/// <para>Only inside a transaction of the unit of work and with a tenant in scope: the event is stamped with that tenant and its consumer runs in it. That is
/// a command (<see cref="IUnitOfWork.ExecuteInTransactionAsync{T}"/>) or the transaction of an integration event consumer (05 §9.1), where the event is
/// written when the delivery commits; a consumer that needs validation and audit for what it publishes sends a command that adds the event. Outside both,
/// or without a tenant, <see cref="Add{TEvent}"/> throws.</para>
/// <para>The event is a record of <c>{Module}.Contracts.IntegrationEvents</c>: only ids, enumerations, booleans, integers and instants (rule 7 of 05 §3.4,
/// PRV-002), never personal data. Its type name (for example <c>PunchRecordedV1</c>) is its name on the wire.</para>
/// </remarks>
public interface IOutbox
{
    /// <summary>Queues the event for the current command; it is written when the command commits and discarded when it does not.</summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    void Add<TEvent>(TEvent integrationEvent)
        where TEvent : class;
}
