using Jornada.Application;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// N-07 · Corrección propuesta → trabajador (RF-COR-002 CA1; BLK-F1-021 part 21e-1): a proposal of the employer that waits for the worker notifies them in-app,
/// once per correction, in the tenant of the event (the worker delivers it inside its scope and its row-level security).
/// </summary>
internal sealed class CorrectionProposedConsumer(IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<CorrectionProposedConsumer> logger)
    : IIntegrationEventConsumer<CorrectionProposedV1>
{
    public async Task HandleAsync(CorrectionProposedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!CorrectionNotifications.NotifiesProposal(integrationEvent.Status))
        {
            return;
        }

        var now = clock.GetCurrentInstant();
        if (await recipients.FindWorkerAsync(integrationEvent.EmployeeId, now, cancellationToken).ConfigureAwait(false) is not { } worker)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.CorrectionProposed, NotCreatedReason.NoRecipient);
            return;
        }

        await writer.WriteAsync(CorrectionNotifications.Proposed(context.TenantId, integrationEvent, worker.User), now, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// N-10 · Corrección aplicada sin acuerdo → trabajador (RN-164, D14; BLK-F1-021 part 21e-1): a correction HR resolved without the agreement of the worker
/// notifies them in-app, once per correction; the reason is in the detail the notification opens.
/// </summary>
internal sealed class CorrectionResolvedConsumer(IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<CorrectionResolvedConsumer> logger)
    : IIntegrationEventConsumer<CorrectionResolvedV1>
{
    public async Task HandleAsync(CorrectionResolvedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!CorrectionNotifications.NotifiesResolution(integrationEvent.Status))
        {
            return;
        }

        var now = clock.GetCurrentInstant();
        if (await recipients.FindWorkerAsync(integrationEvent.EmployeeId, now, cancellationToken).ConfigureAwait(false) is not { } worker)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.CorrectionEmployerResolved, NotCreatedReason.NoRecipient);
            return;
        }

        await writer.WriteAsync(CorrectionNotifications.Resolved(context.TenantId, integrationEvent, worker.User), now, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// N-08 · Recordatorio de corrección → trabajador (RN-163; BLK-F1-021 part 21e-1): the reminder of a proposal that still waits for the worker notifies them
/// in-app with the last day to answer in their zone, once per correction, deadline and days before it, although the job that publishes it runs at least once.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (<c>PA-021-8</c>): the zone is that of the work site of the worker (<see cref="WorkerRecipient.TimeZone"/>); a worker who was never placed
/// on a site gets no reminder (logged without ids): the proposal itself (N-07) is already in their center.
/// </remarks>
internal sealed class CorrectionReminderConsumer(IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<CorrectionReminderConsumer> logger)
    : IIntegrationEventConsumer<CorrectionReminderDueV1>
{
    public async Task HandleAsync(CorrectionReminderDueV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        var now = clock.GetCurrentInstant();
        if (await recipients.FindWorkerAsync(integrationEvent.EmployeeId, now, cancellationToken).ConfigureAwait(false) is not { } worker)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.CorrectionReminder, NotCreatedReason.NoRecipient);
            return;
        }

        if (worker.TimeZone is not { } zoneId || JornadaTzdb.Provider.GetZoneOrNull(zoneId) is not { } zone)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.CorrectionReminder, NotCreatedReason.NoTimeZone);
            return;
        }

        await writer.WriteAsync(CorrectionNotifications.Reminder(context.TenantId, integrationEvent, worker.User, zone), now, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>Why a consumer created no notification for an event that notifies; an enumeration, so a log can never carry an id or a value (SEC-047, PRV-029).</summary>
internal enum NotCreatedReason
{
    /// <summary>
    /// The person cannot read it: not a worker of the tenant, their data blocked or dissociated, or without an active account
    /// (<see cref="IRecipientQueries.FindWorkerAsync"/>); for N-25, no worker in force at the employer can (<see cref="IRecipientQueries.ListWorkersOfEmployerAsync"/>);
    /// for N-35, no user of HR of the scope of the worker in that week (<see cref="IRecipientQueries.ListObjectionCaseHrAsync"/>).
    /// </summary>
    NoRecipient,

    /// <summary>The worker was never placed on a work site, so a date of theirs has no zone to be written in.</summary>
    NoTimeZone,

    /// <summary>
    /// The event lacks an id its notice needs (an empty id: a defect of its producer, never a fact of anyone), so nothing is written and nobody is asked for
    /// (BLK-F1-028 part 28h-1).
    /// </summary>
    MalformedEvent,
}

/// <summary>The logs of the consumers of the events of F1: the event and the reason, never the person, the subject or a value of the payload.</summary>
internal static partial class NotificationLog
{
    [LoggerMessage(EventId = 2102, Level = LogLevel.Information, Message = "No notification {Event} was created for an event that notifies: {Reason}.")]
    public static partial void NotCreated(ILogger logger, NotificationEventCode @event, NotCreatedReason reason);
}
