using Jornada.Infrastructure.Tenancy;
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

/// <summary>
/// The category <c>Requests</c> in <c>notif.MissingPunchEscalationNotice</c> (06 ENT-MissingPunchEscalationNotice; 06 §8, «Solicitudes e incidencias»,
/// D59; BLK-F1-033 part 33i-1d-2a): the notice of each missing punch of a worker that escalated (RN-025), one per occurrence and channel, with what
/// happened to it. Its titular is the worker of the missing punch (<see cref="PersonalDataSubject.Employee"/>), so a subject given only by a user finds
/// nothing here and nothing is read for it; its recipients (the direct manager or HR) are not stored here, and their notifications are theirs.
/// </summary>
/// <remarks>
/// <para>
/// Every operation runs in the scope of the tenant of its context, under the row-level security of <c>notif</c>, through the context of the module enlisted
/// in the connection and the transaction of the unit of work of the scope (rule R10). Only the access reads, and nothing here writes: no legal hold is
/// asked (D28), no operation changes the status of a notice, and none takes the row away from the reconciliation of part 21g-2, which without it would
/// give the notice of the occurrence again (06 ENT-MissingPunchEscalationNotice).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1d-2a): the notice holds only ids and enumerations (06: "Solo IDs y enumeraciones"), no note, so the dissociation of R-LAB
/// (06 §8: "Disociación (notas borradas)") has nothing to clear in it: it keeps the pseudonymous row, as the stores of <c>att</c> do (part 33i-1d-1), and
/// needs no privileged path. The block of the term is of BLK-F2-001 and R-LAB never deletes: both fail closed (<c>PREGUNTA ABIERTA</c> 72 of the note of
/// BLK-F1-033).
/// </para>
/// </remarks>
internal sealed class MissingPunchEscalationNoticeHandler(NotificationsDbContext notifications) : IPersonalDataHandler
{
    /// <inheritdoc />
    public DataCategory Category => DataCategory.Requests;

    /// <inheritdoc />
    public PersonalDataStore Store { get; } = PersonalDataStore.Table("notif.MissingPunchEscalationNotice");

    /// <summary>
    /// 08 §4.10, "Solicitudes": by correction when it affects a closed record. The notice copies the date and the type of the missing punch, which are the
    /// record of the workday: an inexact datum is rectified by correcting that record (D14, PRV-019), and a notice still pending of an occurrence that the
    /// correction resolves closes as <c>Resolved</c>. The notice is the history of what was notified and is never edited (<c>PREGUNTA ABIERTA</c> 71).
    /// </summary>
    public PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <summary>The access of the titular: their notices, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data: the same notices, each written to <paramref name="delivery"/> (<see cref="NotificationAccess"/>). A read only.</summary>
    public async Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(delivery);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        foreach (var record in records)
        {
            delivery.Write(record);
        }

        return Delivered(context.Subject, records);
    }

    /// <summary>The block of an ARCO resolution: only the resolution is recorded (§4, <c>SUPUESTO</c> 11 of the note of BLK-F1-033); no notice changes.</summary>
    public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.Of([]));
    }

    /// <summary>
    /// The suppression of the titular does not apply (08 §4.10, "Solicitudes": cancellation "improcedente", block, with the legal obligation to keep the
    /// record), and without the row the reconciliation would give the notice again. Nothing is erased, so no legal hold is asked.
    /// </summary>
    public Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term (06 §8, R-LAB): the dissociation erases the personal data of the worker elsewhere and keeps this pseudonymous row, which has no
    /// note, so it touches nothing; the block of the term is of BLK-F2-001 and R-LAB never deletes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.Of([])),
            RetentionMeasure.Block => throw new InvalidOperationException(
                $"The block by term of {Store} comes with the retention job of BLK-F2-001; nothing is blocked."),
            _ => throw new InvalidOperationException(
                $"06 §8 (R-LAB) dissociates {Store}, it never deletes it (without the row the reconciliation would give the notice again); the measure {context.Measure} does not apply to it."),
        };
    }

    private async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var rows = await notifications.EscalationNotices.AsNoTracking()
            .Where(notice => notice.EmployeeId == worker)
            .OrderBy(static notice => notice.WorkdayDate)
            .ThenBy(static notice => notice.OccurrenceId)
            .ThenBy(static notice => notice.Channel)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(NotificationAccess.Record)];
    }

    private static PersonalDataResult Delivered(PersonalDataSubject subject, IReadOnlyList<PersonalDataRecord> records) => records.Count == 0
        ? PersonalDataResult.Of([])
        : PersonalDataResult.Of(new PersonalDataOutcome(
            PersonalDataAction.Delivered, subject.Employee?.Value, records.Count, PersonalDataItems.Sha256(records.Select(static record => record.Id))));
}
