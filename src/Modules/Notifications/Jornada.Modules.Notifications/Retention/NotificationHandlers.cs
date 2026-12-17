using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Notifications.Retention;

/// <summary>
/// The category <c>Notifications</c> in <c>notif.Notification</c> (06 ENT-Notification): the notifications themselves, their in-app text with its values
/// (<b>DP</b>). A notification is erased with its deliveries, its push and its e-mail (<c>FK_NotificationDelivery_Notification</c>), and its outcome is
/// what the purge log records of both: the ids of the notifications, deleted or kept by a legal hold.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 21e-1; <c>PA-021-18</c> b): the pipeline runs the stores of a category in the ordinal order of their names, so
/// <c>notif.Notification</c> goes before <c>notif.NotificationDelivery</c>, and the foreign key does not let a notification go before its deliveries. The
/// deliveries of a notification are part of it (its status per channel), so they go with it, whatever the order; the handler of
/// <c>notif.NotificationDelivery</c> erases nothing of its own.
/// </remarks>
internal sealed class NotificationRecordsHandler(NotificationsDbContext context, IRecipientQueries recipients) : NotificationStoreHandler(context, recipients)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("notif.Notification");

    /// <inheritdoc />
    protected override Task<PersonalDataOutcome?> DeliveredAsync(Guid? subjectRef, IReadOnlyList<Guid> notifications, CancellationToken cancellationToken) =>
        Task.FromResult(notifications.Count == 0 ? null : PersonalDataOutcome.Of(PersonalDataAction.Delivered, subjectRef, notifications));

    /// <inheritdoc />
    protected override async Task WriteAsync(IReadOnlyList<Guid> notifications, IPersonalDataDelivery delivery, CancellationToken cancellationToken)
    {
        foreach (var batch in notifications.Chunk(Batch))
        {
            var rows = await Context.Notifications.AsNoTracking()
                .Where(notification => batch.Contains(notification.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows)
            {
                delivery.Write(NotificationAccess.Record(row));
            }
        }
    }

    /// <summary>
    /// Asks the filter of legal holds once per recipient, with no days of their own: the date of the workday a notification names lives in its payload, so
    /// any period of a hold of the person covers it (it fails closed, D28). What is held is reported as <see cref="PersonalDataAction.HeldSkipped"/> and
    /// left untouched; the rest is deleted with its deliveries (or only counted, in a dry run).
    /// </summary>
    /// <exception cref="InvalidOperationException">Fewer or more notifications were deleted than selected: the pipeline rolls the operation back.</exception>
    protected override async Task<PersonalDataResult> EraseAsync(
        IReadOnlyList<Candidate> candidates,
        Func<UserId, PersonalDataSubject> subjectOf,
        Guid? subjectRef,
        bool dryRun,
        ILegalHoldFilter legalHolds,
        CancellationToken cancellationToken)
    {
        var free = new List<Guid>();
        var held = new List<Guid>();
        foreach (var recipient in candidates.GroupBy(static candidate => candidate.Recipient).OrderBy(static group => group.Key.Value))
        {
            var verdict = await legalHolds.IsHeldAsync(subjectOf(recipient.Key), dataDays: null, cancellationToken).ConfigureAwait(false);
            (verdict.IsHeld ? held : free).AddRange(recipient.Select(static candidate => candidate.Id));
        }

        if (!dryRun && free.Count > 0)
        {
            // In the transaction of the unit of work of the scope: the pipeline commits the deletion with its purge log and its audit entry, or none.
            var deleted = 0;
            foreach (var batch in free.Chunk(Batch))
            {
                await Context.Deliveries.Where(delivery => batch.Contains(delivery.NotificationId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                deleted += await Context.Notifications.Where(notification => batch.Contains(notification.Id))
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (deleted != free.Count)
            {
                throw new InvalidOperationException(
                    $"{Store}: {deleted} notifications were deleted where {free.Count} were selected; the pipeline rolls the operation back and it may be retried.");
            }
        }

        List<PersonalDataOutcome> outcomes = [];
        if (free.Count > 0)
        {
            outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.Deleted, subjectRef, free));
        }

        if (held.Count > 0)
        {
            outcomes.Add(PersonalDataOutcome.Of(PersonalDataAction.HeldSkipped, subjectRef, held));
        }

        return PersonalDataResult.Of(outcomes);
    }
}

/// <summary>
/// The category <c>Notifications</c> in <c>notif.NotificationDelivery</c> (06 ENT-NotificationDelivery): the push and the e-mail of each notification, with
/// their status (no text, token or address is stored). The access delivers them, each as <c>{NotificationId}/{Channel}</c> (<c>PA-021-18</c> c); the
/// suppression and the retention erase them with their notification (<see cref="NotificationRecordsHandler"/>), so here they find nothing of their own.
/// </summary>
internal sealed class NotificationDeliveriesHandler(NotificationsDbContext context, IRecipientQueries recipients) : NotificationStoreHandler(context, recipients)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("notif.NotificationDelivery");

    /// <inheritdoc />
    protected override async Task<PersonalDataOutcome?> DeliveredAsync(Guid? subjectRef, IReadOnlyList<Guid> notifications, CancellationToken cancellationToken)
    {
        var items = new List<string>();
        foreach (var batch in notifications.Chunk(Batch))
        {
            var deliveries = await Context.Deliveries.AsNoTracking()
                .Where(delivery => batch.Contains(delivery.NotificationId))
                .Select(static delivery => new { delivery.NotificationId, delivery.Channel })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            items.AddRange(deliveries.Select(static delivery => NotificationAccess.DeliveryId(delivery.NotificationId, delivery.Channel)));
        }

        return items.Count == 0 ? null : new PersonalDataOutcome(PersonalDataAction.Delivered, subjectRef, Canonical(items).Count, Digest(items));
    }

    /// <inheritdoc />
    protected override async Task WriteAsync(IReadOnlyList<Guid> notifications, IPersonalDataDelivery delivery, CancellationToken cancellationToken)
    {
        foreach (var batch in notifications.Chunk(Batch))
        {
            var rows = await Context.Deliveries.AsNoTracking()
                .Where(row => batch.Contains(row.NotificationId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows)
            {
                delivery.Write(NotificationAccess.Record(row));
            }
        }
    }

    /// <summary>Nothing: a delivery is erased with its notification, which reports it (<see cref="NotificationRecordsHandler"/>).</summary>
    protected override Task<PersonalDataResult> EraseAsync(
        IReadOnlyList<Candidate> candidates,
        Func<UserId, PersonalDataSubject> subjectOf,
        Guid? subjectRef,
        bool dryRun,
        ILegalHoldFilter legalHolds,
        CancellationToken cancellationToken) =>
        Task.FromResult(PersonalDataResult.Of([]));
}
