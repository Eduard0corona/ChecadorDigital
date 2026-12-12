using System.Data;
using System.Diagnostics.Metrics;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The dispatcher of the outbox (05 §9.1, ADR-011), one per worker instance. It claims a batch of pending messages with <c>UPDLOCK, READPAST, ROWLOCK</c> in
/// a transaction of its own (another instance skips the claimed rows and takes the next ones), hands each one to the <see cref="IIntegrationEventTransport"/>
/// and records the outcome in the same transaction: processed, or one more attempt with an exponential delay. After <see cref="OutboxDispatcherOptions.MaxAttempts"/>
/// attempts the message is poison: it is no longer claimed and a critical log and the <c>outbox.poison</c> counter raise the alert. The polling adapts:
/// <see cref="OutboxDispatcherOptions.BusyDelay"/> while there is work, <see cref="OutboxDispatcherOptions.IdleDelay"/> when the outbox is empty.
/// </summary>
/// <remarks>The connection carries no tenant: the schema <c>outbox</c> is exempt from row-level security (06 §4.2). Each handler runs in the tenant of its message.</remarks>
internal sealed partial class OutboxDispatcher(
    SqlConnectionStringSource connectionString,
    IIntegrationEventTransport transport,
    IOptions<OutboxDispatcherOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly Counter<long> Dispatched = JornadaTelemetry.Meter.CreateCounter<long>(
        "outbox.dispatched", description: "Outbox messages handed to their consumers, by outcome.");

    private static readonly Counter<long> Poisoned = JornadaTelemetry.Meter.CreateCounter<long>(
        "outbox.poison", description: "Outbox messages that reached the maximum attempts (alert).");

    private static readonly Histogram<double> Lag = JornadaTelemetry.Meter.CreateHistogram<double>(
        "outbox.lag", unit: "ms", description: "Time from the command that added a message to its delivery.");

    private readonly OutboxDispatcherOptions _options = options.Value;

    /// <summary>Claims and dispatches one batch; returns how many messages it claimed.</summary>
    internal async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString.Get());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var batch = await OutboxReader.ClaimAsync(
            connection, transaction, _options.BatchSize, _options.MaxAttempts, timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
        foreach (var message in batch)
        {
            var envelope = new OutboxEnvelope(
                message.MessageId,
                TenantId.From(message.TenantId),
                message.Type,
                message.PayloadJson,
                Instant.FromDateTimeUtc(DateTime.SpecifyKind(message.OccurredAtUtc, DateTimeKind.Utc)));
            try
            {
                await transport.DeliverAsync(envelope, cancellationToken).ConfigureAwait(false);
                await OutboxReader.MarkProcessedAsync(connection, transaction, message.Id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
                Dispatched.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Outcome, JornadaTelemetry.Outcomes.Success));
                Lag.Record((timeProvider.GetUtcNow() - new DateTimeOffset(DateTime.SpecifyKind(message.OccurredAtUtc, DateTimeKind.Utc))).TotalMilliseconds);
            }
#pragma warning disable CA1031 // Any failure of a consumer counts as a failed attempt; the batch goes on with the next message.
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                var attempts = message.Attempts + 1;

                // Only the type of the exception: its message could carry data of the handler (PRV-002).
                await OutboxReader.MarkFailedAsync(
                    connection,
                    transaction,
                    message.Id,
                    exception.GetType().FullName ?? "Exception",
                    (timeProvider.GetUtcNow() + _options.RetryDelay(attempts)).UtcDateTime,
                    cancellationToken).ConfigureAwait(false);
                Dispatched.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Outcome, JornadaTelemetry.Outcomes.Failure));
                if (attempts >= _options.MaxAttempts)
                {
                    Poisoned.Add(1);
                    LogPoison(exception, attempts);
                }
                else
                {
                    LogDeliveryFailed(exception, attempts);
                }
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return batch.Count;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            int claimed;
            try
            {
                claimed = await DispatchBatchAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // The dispatcher survives a failure of the database and tries again after the idle delay.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogBatchFailed(exception);
                claimed = 0;
            }

            try
            {
                await Task.Delay(claimed > 0 ? _options.BusyDelay : _options.IdleDelay, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    [LoggerMessage(EventId = 4101, Level = LogLevel.Warning, Message = "An outbox message failed to be delivered (attempt {Attempts}); it will be retried.")]
    private partial void LogDeliveryFailed(Exception exception, int attempts);

    [LoggerMessage(EventId = 4102, Level = LogLevel.Critical, Message = "An outbox message reached {Attempts} attempts and is poison: it is no longer dispatched (alert).")]
    private partial void LogPoison(Exception exception, int attempts);

    [LoggerMessage(EventId = 4103, Level = LogLevel.Error, Message = "A batch of the outbox could not be dispatched; the dispatcher tries again.")]
    private partial void LogBatchFailed(Exception exception);
}
