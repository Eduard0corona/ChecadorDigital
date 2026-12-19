using Jornada.Application;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>What one delivery of the notice of an escalated missing punch did (<see cref="IEscalationNoticeDelivery.DeliverAsync"/>).</summary>
internal enum EscalationDeliveryOutcome
{
    /// <summary>The notifications of its recipients were created and the notice is <see cref="EscalationNoticeStatus.Delivered"/>, in this transaction.</summary>
    Delivered,

    /// <summary>No authorized recipient now: the notice is <see cref="EscalationNoticeStatus.Unroutable"/> and the minimized alert was raised.</summary>
    Unroutable,

    /// <summary>The occurrence was no longer open: the notice is <see cref="EscalationNoticeStatus.Closed"/>, without notifications.</summary>
    Closed,

    /// <summary>
    /// Nothing: the notice was delivered or closed before (a retry of the inbox, or the reconciliation after the event), or another delivery of the same
    /// occurrence decided it at the same time.
    /// </summary>
    Unchanged,
}

/// <summary>
/// Delivers the notice of an escalated occurrence of a missing punch by web (RN-025 "Entrega del aviso", D59, D63; BLK-F1-021 part 21g-1): the consumer of
/// <c>MissingPunchEscalatedV1</c> calls it, and the reconciliation of part 21g-2 (<see cref="MissingPunchNoticeReconciliationJob"/>) calls it for the
/// occurrences whose event did not deliver it and for the notices it retries.
/// </summary>
internal interface IEscalationNoticeDelivery
{
    /// <summary>
    /// Delivers the notice of <paramref name="occurrence"/> on the web, once, in the tenant of the scope and in the transaction of the unit of work in
    /// progress, which commits the notice and its notifications together or neither.
    /// </summary>
    /// <param name="occurrence">The occurrence, with the category of routing of its event (a hint, never an authorization).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What it did.</returns>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope, or no transaction of a unit of work in progress.</exception>
    Task<EscalationDeliveryOutcome> DeliverAsync(EscalatedMissingPunch occurrence, CancellationToken cancellationToken);

    /// <summary>
    /// Delivers the notice of an occurrence the reconciliation read (part 21g-2), as <see cref="DeliverAsync"/> but without its event: a notice that does not
    /// exist is created with the category of routing the recipients give now (<see cref="EscalationNoticeDelivery.CategoryAsync"/>), a hint like the one of
    /// the event. Quiet: a notice left <see cref="EscalationDeliveryOutcome.Unroutable"/> raises no alert of its own; the caller raises one per run.
    /// </summary>
    /// <param name="occurrence">The occurrence, as <see cref="IAttendanceQueries.ListEscalatedOccurrencesAsync"/> read it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What it did.</returns>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope, or no transaction of a unit of work in progress.</exception>
    Task<EscalationDeliveryOutcome> DeliverRecoveredAsync(EscalatedOccurrence occurrence, CancellationToken cancellationToken);

    /// <summary>
    /// Attempts again the notice of <paramref name="occurrence"/> that is <see cref="EscalationNoticeStatus.Pending"/> or
    /// <see cref="EscalationNoticeStatus.Unroutable"/> (the retries of the reconciliation, part 21g-2), from its row and with the same steps as
    /// <see cref="DeliverAsync"/>; a notice that does not exist or is final is left as it is (<see cref="EscalationDeliveryOutcome.Unchanged"/>). Quiet, as
    /// <see cref="DeliverRecoveredAsync"/>.
    /// </summary>
    /// <param name="occurrence">The occurrence of the notice.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What it did.</returns>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope, or no transaction of a unit of work in progress.</exception>
    Task<EscalationDeliveryOutcome> RetryAsync(Guid occurrence, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IEscalationNoticeDelivery"/> over <c>notif.MissingPunchEscalationNotice</c>, the open occurrences of Attendance
/// (<see cref="IAttendanceQueries.GetEscalatedOccurrenceAsync"/>) and the recipients of Organization (<see cref="IRecipientQueries"/>).
/// </summary>
/// <remarks>
/// <para>
/// The steps, all in the transaction of the unit of work in progress (the consumer's, with its record of the inbox, ADR-011):
/// </para>
/// <list type="number">
/// <item>The notice of the key <c>(TenantId, OccurrenceId, Web)</c>, created <see cref="EscalationNoticeStatus.Pending"/> if there is none. Two deliveries
/// that create it at once collide on the key: the second one waits for the first, fails on the key, and reads the notice the first one left.</item>
/// <item>Delivered or closed: nothing more (no reminders; a technical retry is not one).</item>
/// <item>The occurrence revalidated with Attendance: no longer open → closed as <see cref="EscalationClosedReason.Resolved"/>, without notifications.</item>
/// <item>The recipients revalidated now: the direct manager with reach over the date or, without one, the users of HR with permission and scope over it;
/// the category of the event decides nothing.</item>
/// <item>None → <see cref="EscalationNoticeStatus.Unroutable"/> and the minimized alert of 05 §16 (<see cref="EscalationNoticeAlerts"/>).</item>
/// <item>Some → the notice is taken as <see cref="EscalationNoticeStatus.Delivered"/> first, under its <see cref="MissingPunchEscalationNotice.RowVersion"/>,
/// and then the notification of each recipient is written. A delivery that changed the notice in between fails the check of the version before writing
/// any notification: it leaves the notice to the first one (<see cref="EscalationDeliveryOutcome.Unchanged"/>). A failure while the notifications are
/// written fails the whole transaction, the status included, so the notice is never delivered without its notifications nor the other way round.</item>
/// </list>
/// <para>
/// It changes the tracker of the context of <c>notif</c> (it clears it after a collision, and the writer clears it after each batch): the caller keeps
/// nothing of that context tracked across a delivery.
/// </para>
/// </remarks>
internal sealed class EscalationNoticeDelivery(
    NotificationsDbContext context,
    IAttendanceQueries attendance,
    IRecipientQueries recipients,
    INotificationWriter writer,
    ITenantContext tenantContext,
    IClock clock,
    ILogger<EscalationNoticeDelivery> logger) : IEscalationNoticeDelivery
{
    /// <summary>The only channel of this part (D59: "por web").</summary>
    private const EscalationNoticeChannel Channel = EscalationNoticeChannel.Web;

    public async Task<EscalationDeliveryOutcome> DeliverAsync(EscalatedMissingPunch occurrence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        var tenant = InTransaction();
        var now = clock.GetCurrentInstant();
        var notice = await FindAsync(occurrence.OccurrenceId, cancellationToken).ConfigureAwait(false)
            ?? await CreateAsync(occurrence, now, cancellationToken).ConfigureAwait(false);
        return Attempted(await DecideAsync(tenant, notice, now, alert: true, cancellationToken).ConfigureAwait(false));
    }

    public async Task<EscalationDeliveryOutcome> DeliverRecoveredAsync(EscalatedOccurrence occurrence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        var tenant = InTransaction();
        var now = clock.GetCurrentInstant();
        var notice = await FindAsync(occurrence.OccurrenceId, cancellationToken).ConfigureAwait(false);
        if (notice is null)
        {
            var category = await CategoryAsync(occurrence, now, cancellationToken).ConfigureAwait(false);
            notice = await CreateAsync(EscalatedMissingPunch.Of(occurrence, category), now, cancellationToken).ConfigureAwait(false);
        }

        return Attempted(await DecideAsync(tenant, notice, now, alert: false, cancellationToken).ConfigureAwait(false));
    }

    public async Task<EscalationDeliveryOutcome> RetryAsync(Guid occurrence, CancellationToken cancellationToken)
    {
        var tenant = InTransaction();
        if (await FindAsync(occurrence, cancellationToken).ConfigureAwait(false) is not { IsFinal: false } notice)
        {
            return EscalationDeliveryOutcome.Unchanged;
        }

        return Attempted(await DecideAsync(tenant, notice, clock.GetCurrentInstant(), alert: false, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The category of routing of a notice the reconciliation creates (<c>SUPUESTO</c>, <c>PA-021-32</c>): <c>Manager</c> when the direct manager would
    /// receive it now (<see cref="IRecipientQueries.FindEscalationManagerAsync"/>, the rule that gave the event its category plus an account in use),
    /// <c>Hr</c> otherwise. A hint only, as the one of the event: the recipients are decided again when it is delivered.
    /// </summary>
    internal async Task<MissingPunchRecipient> CategoryAsync(EscalatedOccurrence occurrence, Instant now, CancellationToken cancellationToken) =>
        await recipients.FindEscalationManagerAsync(occurrence.EmployeeId, occurrence.WorkdayDate, now, cancellationToken).ConfigureAwait(false) is null
            ? MissingPunchRecipient.Hr
            : MissingPunchRecipient.Manager;

    private TenantId InTransaction()
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A notice of an escalated missing punch is delivered in the scope of its tenant.");
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "A notice of an escalated missing punch is delivered inside the transaction of a unit of work, which commits it with its notifications or neither.");
        }

        return tenant;
    }

    private EscalationDeliveryOutcome Attempted(EscalationDeliveryOutcome outcome)
    {
        EscalationNoticeAlerts.Attempted(logger, outcome);
        return outcome;
    }

    /// <param name="alert">
    /// Whether a notice left without a recipient raises its own alert: the event does; the reconciliation counts them and raises one per run, so a notice
    /// retried every hour does not raise one each time.
    /// </param>
    private async Task<EscalationDeliveryOutcome> DecideAsync(
        TenantId tenant, MissingPunchEscalationNotice notice, Instant now, bool alert, CancellationToken cancellationToken)
    {
        if (notice.IsFinal)
        {
            return EscalationDeliveryOutcome.Unchanged;
        }

        var state = await attendance.GetEscalatedOccurrenceAsync(notice.OccurrenceId, cancellationToken).ConfigureAwait(false);
        if (state.Status != EscalatedOccurrenceStatus.Open)
        {
            notice.Close(now);
            return await SaveAsync(EscalationDeliveryOutcome.Closed, cancellationToken).ConfigureAwait(false);
        }

        var users = await RecipientsAsync(notice, now, cancellationToken).ConfigureAwait(false);
        if (users.Count == 0)
        {
            notice.MarkUnroutable(now);
            var outcome = await SaveAsync(EscalationDeliveryOutcome.Unroutable, cancellationToken).ConfigureAwait(false);
            if (alert && outcome == EscalationDeliveryOutcome.Unroutable)
            {
                EscalationNoticeAlerts.Unroutable(logger, tenant, EscalationNoticeReference.Of(tenant, notice.OccurrenceId, Channel));
            }

            return outcome;
        }

        // Taken first, under its version: a delivery that lost the race writes no notification. The notifications follow in the same transaction, so a
        // failure in them rolls this status back too.
        notice.MarkDelivered(now);
        if (await SaveAsync(EscalationDeliveryOutcome.Delivered, cancellationToken).ConfigureAwait(false) != EscalationDeliveryOutcome.Delivered)
        {
            return EscalationDeliveryOutcome.Unchanged;
        }

        var workday = LocalDate.FromDateOnly(notice.WorkdayDate);
        foreach (var batch in users.Chunk(NotificationWriterBatch.MaxSize))
        {
            await writer.WriteAllAsync(
                    [.. batch.Select(user => EscalationNotifications.Notice(tenant, notice.OccurrenceId, notice.EmployeeId, workday, notice.MissingType, user))],
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return EscalationDeliveryOutcome.Delivered;
    }

    /// <summary>
    /// The direct manager with reach over the date or, only without one, the users of HR with permission and scope over it (RN-025, D63), by pages of
    /// <see cref="EscalationHrRecipients.MaxLimit"/>; each user once.
    /// </summary>
    private async Task<IReadOnlyList<UserId>> RecipientsAsync(MissingPunchEscalationNotice notice, Instant now, CancellationToken cancellationToken)
    {
        var workday = LocalDate.FromDateOnly(notice.WorkdayDate);
        if (await recipients.FindEscalationManagerAsync(notice.EmployeeId, workday, now, cancellationToken).ConfigureAwait(false) is { } manager)
        {
            return [manager];
        }

        var users = new List<UserId>();
        var seen = new HashSet<UserId>();
        HashSet<Guid> pagesRead = [];
        Guid? after = null;
        do
        {
            var page = await recipients.ListEscalationHrAsync(notice.EmployeeId, workday, after, EscalationHrRecipients.MaxLimit, cancellationToken)
                .ConfigureAwait(false);
            users.AddRange(page.Users.Where(seen.Add));

            // As the pages of N-25: a list that goes back (a defect of the recipients) fails the delivery, which is retried, instead of running forever.
            if (page.Next is { } next && !pagesRead.Add(next))
            {
                throw new InvalidOperationException("The recipients of HR went back to a page already read.");
            }

            after = page.Next;
        }
        while (after is not null);

        return users;
    }

    private async Task<MissingPunchEscalationNotice> CreateAsync(EscalatedMissingPunch occurrence, Instant now, CancellationToken cancellationToken)
    {
        var notice = MissingPunchEscalationNotice.Pending(occurrence, Channel, now);
        context.EscalationNotices.Add(notice);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return notice;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another delivery created it first and committed (the key waited for it): not an error. EF rolled its statement back to its savepoint, so the
            // transaction goes on, and the notice is the one that delivery left.
            context.ChangeTracker.Clear();
            return await FindAsync(occurrence.OccurrenceId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The notice of an escalated missing punch collided on its key and then could not be read.", exception);
        }
    }

    private Task<MissingPunchEscalationNotice?> FindAsync(Guid occurrence, CancellationToken cancellationToken) =>
        context.EscalationNotices.SingleOrDefaultAsync(notice => notice.OccurrenceId == occurrence && notice.Channel == Channel, cancellationToken);

    /// <summary>Saves the change of the notice under its version: <paramref name="outcome"/>, or <see cref="EscalationDeliveryOutcome.Unchanged"/> when another delivery changed it first.</summary>
    private async Task<EscalationDeliveryOutcome> SaveAsync(EscalationDeliveryOutcome outcome, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return outcome;
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return EscalationDeliveryOutcome.Unchanged;
        }
    }
}

/// <summary>
/// An escalated occurrence of a missing punch, as its notice needs it: from <c>MissingPunchEscalatedV1</c>, or from what the reconciliation reads (part 21g-2).
/// </summary>
/// <param name="OccurrenceId">The occurrence: the key of the notice.</param>
/// <param name="MissingPunchId">The row of Attendance.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkdayDate">The date of the workday.</param>
/// <param name="Kind">The type of the punch that is missing.</param>
/// <param name="Category">The category of routing: a hint, never an authorization.</param>
internal sealed record EscalatedMissingPunch(
    Guid OccurrenceId, Guid MissingPunchId, EmployeeId EmployeeId, LocalDate WorkdayDate, MissingPunchKind Kind, MissingPunchRecipient Category)
{
    /// <summary>The occurrence of the event.</summary>
    /// <param name="escalated">The event.</param>
    public static EscalatedMissingPunch Of(MissingPunchEscalatedV1 escalated)
    {
        ArgumentNullException.ThrowIfNull(escalated);
        return new(escalated.OccurrenceId, escalated.MissingPunchId, escalated.EmployeeId, escalated.WorkdayDate, escalated.Kind, escalated.Recipient);
    }

    /// <summary>An occurrence the reconciliation read, with the category it gives it (part 21g-2).</summary>
    /// <param name="occurrence">The occurrence.</param>
    /// <param name="category">The category of routing.</param>
    public static EscalatedMissingPunch Of(EscalatedOccurrence occurrence, MissingPunchRecipient category)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return new(occurrence.OccurrenceId, occurrence.MissingPunchId, occurrence.EmployeeId, occurrence.WorkdayDate, occurrence.Kind, category);
    }
}
