using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using NodaTime;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The <see cref="IOutbox"/> of a DI scope: the events added by the command in progress wait here and <see cref="SqlUnitOfWork"/> writes them in the
/// transaction of the command right before the commit, or discards them when the command fails (05 §9.1).
/// </summary>
internal sealed class OutboxBuffer(UnitOfWorkConnection connection, ITenantContext tenantContext, IClock clock, TimeProvider timeProvider) : IOutbox
{
    private readonly List<PendingOutboxMessage> _pending = [];

    public void Add<TEvent>(TEvent integrationEvent)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (connection.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "An integration event was added outside a command: the outbox writes in the transaction of the command (05 §9.1). Add it from the handler of a command.");
        }

        // A read of one point in time rolls back: an event added in it would wait here and be published by the next command of the scope (05 §9.1).
        if (connection.InSnapshotRead)
        {
            throw new InvalidOperationException(
                "An integration event was added inside a snapshot read, which keeps nothing (05 §9.1). Add it from the handler of a command.");
        }

        var tenant = tenantContext.TenantId
            ?? throw new InvalidOperationException("An integration event was added without a tenant in scope: every outbox message belongs to one tenant (05 §4.3).");
        var type = integrationEvent.GetType();
        _pending.Add(new PendingOutboxMessage(
            Guid.CreateVersion7(timeProvider.GetUtcNow()),
            tenant.Value,
            IntegrationEventRegistry.NameOf(type),
            JsonSerializer.Serialize(integrationEvent, type, IntegrationEventRegistry.JsonOptions),
            clock.GetCurrentInstant().ToDateTimeUtc()));
    }

    /// <summary>Writes the queued events in the transaction of the command (called by the unit of work before the commit).</summary>
    internal async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var transaction = connection.CurrentTransaction ?? throw new InvalidOperationException("No transaction is in progress.");
        await OutboxReader.InsertAsync(connection.Connection, transaction, _pending, cancellationToken).ConfigureAwait(false);
        _pending.Clear();
    }

    /// <summary>Forgets the queued events of a command that did not commit.</summary>
    internal void Discard() => _pending.Clear();
}
