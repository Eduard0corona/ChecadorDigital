using Jornada.Application;
using Jornada.Modules.Platform.Contracts.IntegrationEvents;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The seed of the default routes of approval when a tenant is created (06 §9.3 and ENT-ApprovalRoute «Rutas iniciales»; BLK-F2-004 part 4h-2b-3a,
/// resolution of the owner on <c>PA-F2-004-58</c>, option (b)): it consumes <see cref="TenantCreatedV1"/> of Platform (05 §3.4 rule 6: a module consumes
/// <c>Platform.Contracts</c>, never the reverse) and runs the same seed as <see cref="SeedApprovalRoutesJob"/>, from the date the tenant was created in its
/// zone (<see cref="TenantCalendar.CreatedOnAsync"/>), with <see cref="ApprovalRouteCatalog.SeedDefaultsAsync"/>: insert-only, a kind with any version of
/// the scope <c>Tenant</c> is left as it is.
/// </summary>
/// <remarks>
/// <para>
/// The worker runs it inside the tenant of the envelope and in the transaction that records the delivery in the inbox, with a DI scope of its own, so the
/// context of the module, the inbox and the seed commit together or not at all: a message delivered twice seeds once. A tenant in the payload that is not
/// the tenant of the envelope is dropped without writing anything (<c>EventId</c> 1915): the scope of the envelope is the only tenant this consumer
/// writes, and a payload that names another one is a message nobody should have written.
/// </para>
/// <para>
/// A zone of the tenant that is absent or not valid, or a tenant without its row, fails closed (<see cref="TenantCalendar"/>, signal 1911): the delivery
/// rolls back and is retried by the dispatcher. Another event with a different id, the hourly <see cref="SeedApprovalRoutesJob"/> or a version 1 of the
/// scope <c>Tenant</c> written by the API at the same time are kept apart by the unique indexes of <c>req.ApprovalRoute</c>: the loser fails with 2601,
/// its transaction (and its record in the inbox) rolls back, and its retry inserts what is still missing, which is nothing.
/// </para>
/// </remarks>
/// <param name="catalog">The routes of the tenant of the scope.</param>
/// <param name="calendar">The date of the tenant of the scope.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class TenantCreatedConsumer(ApprovalRouteCatalog catalog, TenantCalendar calendar, ILogger<TenantCreatedConsumer> logger)
    : IIntegrationEventConsumer<TenantCreatedV1>
{
    public async Task HandleAsync(TenantCreatedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (integrationEvent.TenantId != context.TenantId)
        {
            // Fail closed: nothing is written, neither in the tenant of the envelope nor in the one of the payload. Only the fact (SEC-047).
            LogTenantMismatch(logger);
            return;
        }

        var validFrom = await calendar.CreatedOnAsync(cancellationToken).ConfigureAwait(false);
        var inserted = await catalog.SeedDefaultsAsync(validFrom, cancellationToken).ConfigureAwait(false);

        // Only a count: never the tenant, its zone or a date of it (D26).
        LogSeeded(logger, inserted);
    }

    [LoggerMessage(EventId = 1914, Level = LogLevel.Information, Message = "The seed of the default routes of approval of a new tenant inserted {Inserted} routes in the tenant in scope.")]
    private static partial void LogSeeded(ILogger logger, int inserted);

    [LoggerMessage(EventId = 1915, Level = LogLevel.Warning, Message = "A TenantCreatedV1 whose tenant is not the tenant of its envelope was dropped without writing anything.")]
    private static partial void LogTenantMismatch(ILogger logger);
}
