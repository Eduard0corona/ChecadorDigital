using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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

    /// <summary>
    /// Stores a batch of notifications of one event to several recipients (N-25, BLK-F1-021 part 21e-2), in the same transaction and with the same rule as
    /// <see cref="WriteAsync"/>: each one whose id already exists is skipped, the others are stored in one round trip.
    /// </summary>
    /// <param name="drafts">The notifications, at most <see cref="NotificationWriterBatch.MaxSize"/>, with distinct ids.</param>
    /// <param name="now">Now: their creation and their delivery.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many were stored now.</returns>
    Task<int> WriteAllAsync(IReadOnlyCollection<NotificationDraft> drafts, Instant now, CancellationToken cancellationToken);
}

/// <summary>The bound of a batch of <see cref="INotificationWriter.WriteAllAsync"/>.</summary>
internal static class NotificationWriterBatch
{
    /// <summary>
    /// The most notifications in one batch: a page of recipients of Organization (<c>EmployerWorkerRecipients.MaxLimit</c>), well under the 2,100
    /// parameters of a command of SQL Server for the ids looked up.
    /// </summary>
    public const int MaxSize = 200;
}

/// <summary>
/// <see cref="INotificationWriter"/> over <see cref="NotificationsDbContext"/> (row-level security and the tenant stamped from the scope). The key of the
/// notification is its deterministic id, so a second delivery of the same event finds it and writes nothing; two deliveries at once both insert, the second one
/// fails on the key and its delivery is retried, and then finds the first (ADR-011: the delivery is retried, never lost).
/// </summary>
/// <remarks>
/// Its deliveries follow the channels of the environment (<see cref="EmailDeliveryOptions.Switches"/>, BLK-F1-021 part 21f): with e-mail off (D58, the
/// default) the e-mail is skipped with <see cref="SkipReason.ChannelDisabled"/>, as before that part; with e-mail on it is pending, for the job of e-mail.
/// </remarks>
/// <param name="context">The context of <c>notif</c>.</param>
/// <param name="email">The e-mail of this environment.</param>
internal sealed class NotificationWriter(NotificationsDbContext context, IOptions<EmailDeliveryOptions> email) : INotificationWriter
{
    private readonly ChannelSwitches _switches = email.Value.Switches;

    public async Task<bool> WriteAsync(NotificationDraft draft, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (await context.Notifications.AnyAsync(notification => notification.Id == draft.Id, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        Add(draft, Created(now));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<int> WriteAllAsync(IReadOnlyCollection<NotificationDraft> drafts, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(drafts.Count, NotificationWriterBatch.MaxSize, nameof(drafts));
        if (drafts.Count == 0)
        {
            return 0;
        }

        List<Guid> ids = [.. drafts.Select(static draft => draft.Id)];
        if (ids.Distinct().Count() != ids.Count)
        {
            throw new ArgumentException("A batch holds each notification once.", nameof(drafts));
        }

        var existing = (await context.Notifications.AsNoTracking().Where(notification => ids.Contains(notification.Id))
            .Select(static notification => notification.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        var created = Created(now);
        var stored = 0;
        foreach (var draft in drafts.Where(draft => !existing.Contains(draft.Id)))
        {
            Add(draft, created);
            stored++;
        }

        if (stored > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        // The context lives for the whole delivery of the event, and what is stored is not read again: it does not grow with every batch.
        context.ChangeTracker.Clear();
        return stored;
    }

    /// <summary>06 §1: datetime2(3). The 90 days are counted from the same millisecond that is stored (CK_Notification_ExpiresAtUtc).</summary>
    private static Instant Created(Instant now) => Instant.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds());

    private void Add(NotificationDraft draft, Instant created)
    {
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
        context.Deliveries.AddRange(draft.PlanFor(_switches).Deliveries.Select(delivery => new NotificationDelivery
        {
            NotificationId = draft.Id,
            Channel = delivery.Channel.ToString(),
            Status = delivery.InitialStatus.ToString(),
            LastErrorCode = delivery.Skip?.ToString(),
        }));
    }
}
