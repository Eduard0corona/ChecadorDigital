using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// N-12 · Marcaje revisado (validado) → trabajador (RF-VER-014 CA1, RN-170; BLK-F1-021 part 21e-2): a punch under review that a manager or HR validated
/// notifies its worker in-app, once per validation, in the tenant of the event. Any other change of status writes nothing and asks for no one.
/// </summary>
internal sealed class PunchReviewedConsumer(IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<PunchReviewedConsumer> logger)
    : IIntegrationEventConsumer<PunchStatusChangedV1>
{
    public async Task HandleAsync(PunchStatusChangedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!PunchNotifications.NotifiesReview(integrationEvent))
        {
            return;
        }

        var now = clock.GetCurrentInstant();
        if (await recipients.FindWorkerAsync(integrationEvent.EmployeeId, now, cancellationToken).ConfigureAwait(false) is not { } worker)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.PunchReviewed, NotCreatedReason.NoRecipient);
            return;
        }

        await writer.WriteAsync(PunchNotifications.Reviewed(context.TenantId, integrationEvent, worker.User, context.OccurredAt), now, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>
/// N-14 · Falta un marcaje → trabajador (RF-MAR-010 CA1, RN-025; BLK-F1-021 part 21e-2): each detection of a missing punch notifies its worker in-app with the
/// type and the date of the workday, once per detection. The text needs no zone (the date is already that of the workday), so a worker never placed on a
/// work site still gets it.
/// </summary>
internal sealed class MissingPunchDetectedConsumer(
    IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<MissingPunchDetectedConsumer> logger)
    : IIntegrationEventConsumer<MissingPunchDetectedV1>
{
    public async Task HandleAsync(MissingPunchDetectedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        var now = clock.GetCurrentInstant();
        if (await recipients.FindWorkerAsync(integrationEvent.EmployeeId, now, cancellationToken).ConfigureAwait(false) is not { } worker)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.MissingPunchDetected, NotCreatedReason.NoRecipient);
            return;
        }

        await writer.WriteAsync(PunchNotifications.MissingPunch(context.TenantId, integrationEvent, worker.User, context.OccurredAt), now, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>
/// N-25 · Convenio nuevo pendiente → trabajador (RN-189, PRV-007, RF-ADM-013 CA1; BLK-F1-021 part 21e-2): a version that every worker of the employer must
/// accept notifies each one who can read it, once per version and worker, by pages of <see cref="EmployerWorkerRecipients.MaxLimit"/> workers, each page in
/// one batch of the store; all of it in the transaction of the delivery of the event, so a failure retries the whole of it and the ids keep one per worker.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c>: the recipients are those in force when the event is consumed (as in 21e-1), not when it was published; the difference is the delay of the
/// outbox. A worker hired later is not told by this event.
/// </remarks>
internal sealed class AgreementPublishedConsumer(IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<AgreementPublishedConsumer> logger)
    : IIntegrationEventConsumer<AgreementVersionPublishedV1>
{
    public async Task HandleAsync(AgreementVersionPublishedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!AgreementNotifications.NotifiesPublication(integrationEvent))
        {
            return;
        }

        var now = clock.GetCurrentInstant();
        var anyone = false;
        HashSet<EmployeeId> pagesRead = [];
        EmployeeId? after = null;
        do
        {
            var page = await recipients.ListWorkersOfEmployerAsync(integrationEvent.EmployerId, now, after, EmployerWorkerRecipients.MaxLimit, cancellationToken)
                .ConfigureAwait(false);
            if (page.Users.Count > 0)
            {
                anyone = true;
                await writer.WriteAllAsync(
                        [.. page.Users.Select(user => AgreementNotifications.Pending(context.TenantId, integrationEvent, user))], now, cancellationToken)
                    .ConfigureAwait(false);
            }

            // Each page starts after the last worker of the one before, so a page never starts twice: a list that goes back (a defect of the recipients)
            // fails the delivery, which is retried, instead of running forever inside its transaction.
            if (page.Next is { } next && !pagesRead.Add(next))
            {
                throw new InvalidOperationException("The recipients of an employer went back to a page already read.");
            }

            after = page.Next;
        }
        while (after is not null);

        if (!anyone)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.AgreementPending, NotCreatedReason.NoRecipient);
        }
    }
}
