using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// N-24 · Resumen semanal listo → trabajador (RN-169, D21, D37; BLK-F1-028 part 28h-1): each version of the weekly summary issued notifies its worker
/// in-app, once per version, in the tenant of the event. The worker is looked up in that tenant (row-level security and the filter of EF): a worker of
/// another tenant, one whose data is blocked or dissociated, or one without an active account gets nothing, and the message is processed all the same.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28h-1): the preferences of RF-NOT-004 do not exist yet (BLK-F2-007), and N-24 is mandatory (09 §7.2: "Sí"), so whoever can read it
/// gets it. The reminder before the term ends is not written here (<c>PA-028-6</c>, part 28h-2).
/// </remarks>
internal sealed class TimesheetIssuedConsumer(IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<TimesheetIssuedConsumer> logger)
    : IIntegrationEventConsumer<TimesheetIssuedV1>
{
    public async Task HandleAsync(TimesheetIssuedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!TimesheetNotifications.IsWellFormed(integrationEvent))
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.TimesheetReady, NotCreatedReason.MalformedEvent);
            return;
        }

        var now = clock.GetCurrentInstant();
        if (await recipients.FindWorkerAsync(integrationEvent.EmployeeId, now, cancellationToken).ConfigureAwait(false) is not { } worker)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.TimesheetReady, NotCreatedReason.NoRecipient);
            return;
        }

        await writer.WriteAsync(TimesheetNotifications.Ready(context.TenantId, integrationEvent, worker.User), now, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// N-35 · Caso de objeción → RH del alcance (D29, D63; BLK-F1-028 part 28h-1): the case that the objection of a worker opened notifies, in-app, each user of
/// HR who reaches that worker today and in the week of the case (<see cref="IRecipientQueries.ListObjectionCaseHrAsync"/>), once per case and user, by
/// pages of <see cref="ObjectionCaseHrRecipients.MaxLimit"/> role assignments, each page in one batch of the store; all of it in the transaction of the
/// delivery of the event, so a failure retries the whole of it and the ids keep one per user.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 28h-1): the recipients are those in force when the event is consumed (as in 21e-1 and 21g-1), not when the case was opened; the
/// difference is the delay of the outbox. Whoever reaches the worker later reads the case in the tray (UX of part 28g-2b) without a notice.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 28h-1): nobody of HR in the scope writes nothing and logs it without ids (the case still waits in the tray of whoever may read it);
/// unlike the escalated missing punch (D59), 09 §7.2 asks for no alert of a case without recipients.
/// </para>
/// </remarks>
internal sealed class TimesheetObjectionCaseOpenedConsumer(
    IRecipientQueries recipients, INotificationWriter writer, IClock clock, ILogger<TimesheetObjectionCaseOpenedConsumer> logger)
    : IIntegrationEventConsumer<TimesheetObjectionCaseOpenedV1>
{
    public async Task HandleAsync(TimesheetObjectionCaseOpenedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (!TimesheetNotifications.IsWellFormed(integrationEvent))
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.TimesheetObjectionCaseOpened, NotCreatedReason.MalformedEvent);
            return;
        }

        var now = clock.GetCurrentInstant();
        var anyone = false;
        HashSet<Guid> pagesRead = [];
        Guid? after = null;
        do
        {
            var page = await recipients.ListObjectionCaseHrAsync(
                    integrationEvent.EmployeeId, integrationEvent.WeekStart, after, ObjectionCaseHrRecipients.MaxLimit, cancellationToken)
                .ConfigureAwait(false);
            List<UserId> users = [.. page.Users.Distinct()];
            if (users.Count > 0)
            {
                anyone = true;
                await writer.WriteAllAsync([.. users.Select(user => TimesheetNotifications.CaseOpened(context.TenantId, integrationEvent, user))], now, cancellationToken)
                    .ConfigureAwait(false);
            }

            // A list that goes back to a page already read (a defect of the recipients) fails the delivery, which is retried, instead of running forever
            // inside its transaction.
            if (page.Next is { } next && !pagesRead.Add(next))
            {
                throw new InvalidOperationException("The recipients of a case of objection went back to a page already read.");
            }

            after = page.Next;
        }
        while (after is not null);

        if (!anyone)
        {
            NotificationLog.NotCreated(logger, NotificationEventCode.TimesheetObjectionCaseOpened, NotCreatedReason.NoRecipient);
        }
    }
}
