using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Notifications.Events;

/// <summary>Stores a <see cref="NotificationDraft"/>, once (BLK-F1-021 part 21e-1; 05 §10.2 step 4: "crea Notification (in-app)").</summary>
internal interface INotificationWriter
{
    /// <summary>
    /// Stores the notification and its deliveries in the tenant of the scope, in the transaction of the delivery of the event in progress, unless a
    /// notification with its id already exists (the event was notified before).
    /// </summary>
    /// <param name="draft">The notification.</param>
    /// <param name="now">Now: its creation and its delivery (until the disconnection window of BLK-F2-007, <c>PA-021-15</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether it was stored now; false when it already existed.</returns>
    Task<bool> WriteAsync(NotificationDraft draft, Instant now, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="INotificationWriter"/> over <see cref="NotificationsDbContext"/> (row-level security and the tenant stamped from the scope). The key of the
/// notification is its deterministic id, so a second delivery of the same event finds it and writes nothing; two deliveries at once both insert, the second one
/// fails on the key and its delivery is retried, and then finds the first (ADR-011: the delivery is retried, never lost).
/// </summary>
internal sealed class NotificationWriter(NotificationsDbContext context) : INotificationWriter
{
    public async Task<bool> WriteAsync(NotificationDraft draft, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (await context.Notifications.AnyAsync(notification => notification.Id == draft.Id, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // 06 §1: datetime2(3). The 90 days are counted from the same millisecond that is stored (CK_Notification_ExpiresAtUtc).
        var created = Instant.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds());
        var definition = draft.Definition;
        context.Notifications.Add(new Notification
        {
            Id = draft.Id,
            RecipientUserId = draft.Recipient,
            EventCode = definition.EventCode,
            IsCritical = definition.IsCritical,
            TitleKey = definition.TitleKey,
            PayloadJson = draft.PayloadJson,
            DeepLink = draft.DeepLink,
            SubjectType = NotificationSubjects.Of(definition.Code).ToString(),
            SubjectId = draft.SubjectId,
            DeliverAfterUtc = created.ToDateTimeUtc(),
            ExpiresAtUtc = (created + NotificationsVocabulary.Lifetime).ToDateTimeUtc(),
            CreatedAtUtc = created.ToDateTimeUtc(),
        });
        context.Deliveries.AddRange(draft.Plan.Deliveries.Select(delivery => new NotificationDelivery
        {
            NotificationId = draft.Id,
            Channel = delivery.Channel.ToString(),
            Status = delivery.InitialStatus.ToString(),
            LastErrorCode = delivery.Skip?.ToString(),
        }));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
