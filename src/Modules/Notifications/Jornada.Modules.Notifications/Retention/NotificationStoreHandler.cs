using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Notifications.Retention;

/// <summary>
/// The contract of the category <see cref="DataCategory.Notifications"/> (D56; 06 §8: <c>Notification</c> and <c>NotificationDelivery</c>, 90 days,
/// <c>DELETE</c>; 08 §4.10: access delivered, rectification "No aplica", cancellation by suppression, opposition by preferences) over one table of
/// <c>notif</c> (BLK-F1-021 part 21e-1). What both tables share: what the access delivers and by whom, and the signed boundary of the suppression and the
/// retention. Only the pipeline of Compliance calls it (BLK-F1-033 §2); no job of retention is scheduled yet.
/// </summary>
/// <remarks>
/// <para>
/// Every operation runs in the scope of the tenant of its context, under the row-level security of <c>notif</c>, and reads only through the context of the
/// module, enlisted in the connection and the transaction of the unit of work of the scope (rule R10).
/// </para>
/// <para>
/// The suppression of an ARCO request and the retention by term, dry run included, go first, before any row or account is read, to the signed boundary
/// <c>retention.usp_SuppressNotifications</c> (<see cref="SignedNotificationSuppressionReader"/>; BLK-F1-033 part 33g-1f-2b; delegated resolution of the
/// owner of 25-dic-2026 on #527, open question 120), which today refuses both branches with 52002: the request until the recipient has a verifiable historical
/// attribution (open question 116: the current link of the account of the worker does not prove whose a notification was when it was sent; identity and
/// 33h/TST-098), the run until the database has the retention policy in force (BLK-F2-001). The exception reaches the pipeline, which rolls the operation
/// back, so neither table ever reports <see cref="PersonalDataAction.Deleted"/>, a count or an empty result for them, and no legal hold is asked (nothing
/// is erased, D28). Both handlers call it, so the second store never hides a failure of the first one. When the boundary can suppress, the deliveries
/// of a notification go before it (its foreign key), in the same tenant and transaction, with one result per store, and the procedure evaluates the legal
/// holds again under the lock.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 21e-1; <c>PA-021-18</c> a): a notification belongs to a user (<c>RecipientUserId</c>). A titular is found by their user and, when the
/// pipeline gives their worker (an ARCO request names an <see cref="EmployeeId"/>), by the user of the account of that worker in the tenant
/// (<see cref="IRecipientQueries.FindUserOfWorkerAsync"/>), whatever its status; a worker who never had an account has no notification.
/// </para>
/// <para>
/// No identity of the product deletes these tables directly (<c>Suppressible</c>): the API and the worker get error 229, and the retention role has had no
/// direct DML on them since part 33g-1f-2b, only <c>EXECUTE</c> on the boundary, whose certificate cannot delete either.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33g-1f-2b): the access still finds the notifications of a worker by the user of their current account; it is a read for the titular
/// and never a deletion, and its exhaustiveness is not credited by that link (open question 116).
/// </para>
/// </remarks>
internal abstract class NotificationStoreHandler(NotificationsDbContext context, IRecipientQueries recipients, SignedNotificationSuppressionReader boundary)
    : IPersonalDataHandler
{
    /// <summary>How many ids go in one statement: well below the 2,100 parameters of SQL Server.</summary>
    protected const int Batch = 500;

    /// <inheritdoc />
    public DataCategory Category => DataCategory.Notifications;

    /// <inheritdoc />
    public abstract PersonalDataStore Store { get; }

    /// <summary>08 §4.10: rectifying a notification does not apply, with no other ground (the note of BLK-F1-033, §11).</summary>
    public PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.RightNotApplicableToCategory);

    /// <summary>The context of the module, in the scope of the operation.</summary>
    protected NotificationsDbContext Context { get; } = context;

    /// <summary>
    /// The retention by term (06 §8: R-NOT, 90 days, <c>DELETE</c>): the signed boundary is asked before anything is read, dry run included, and refuses
    /// the run until BLK-F2-001; this never returns a result.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The measure is not <see cref="RetentionMeasure.Delete"/> (06 §8: a notification is deleted, never blocked or dissociated), the selection is neither by
    /// age nor by people, no command is in progress, or the boundary answered without refusing.
    /// </exception>
    /// <exception cref="Microsoft.Data.SqlClient.SqlException">The boundary refused the run (52002 until BLK-F2-001) or the identity cannot run it (229).</exception>
    public async Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Measure != RetentionMeasure.Delete)
        {
            throw new InvalidOperationException($"06 §8 deletes the notifications; the measure {context.Measure} does not apply to them.");
        }

        using var tenantScope = TenantScope.Begin(context.Tenant);
        DateTime? cutoffUtc = context.Selection switch
        {
            RetentionSelection.RecordedBefore before => before.Cutoff.ToDateTimeUtc(),
            RetentionSelection.OfSubjects => null,
            _ => throw new InvalidOperationException("A selection of retention is by the age of the data or by people."),
        };
        return await boundary.RefuseRunAsync(context.Tenant, context.RetentionRunId, cutoffUtc, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The access of the titular: their items, delivered (counted with their digest; <see cref="DeliverAsync"/> writes them). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var notifications = await OfUsersAsync(await UsersOfAsync(context.Subject, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        var delivered = await DeliveredAsync(SubjectRef(context.Subject), notifications, cancellationToken).ConfigureAwait(false);
        return PersonalDataResult.Of(delivered is null ? [] : [delivered]);
    }

    /// <summary>
    /// The access of the titular with their data (BLK-F1-033 part 33i-1a): the same items as <see cref="AccessAsync"/>, each written to
    /// <paramref name="delivery"/> as <see cref="NotificationAccess"/> says, without the data of another person. A read only; holds do not apply.
    /// </summary>
    public async Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(delivery);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var notifications = await OfUsersAsync(await UsersOfAsync(context.Subject, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        await WriteAsync(notifications, delivery, cancellationToken).ConfigureAwait(false);
        var delivered = await DeliveredAsync(SubjectRef(context.Subject), notifications, cancellationToken).ConfigureAwait(false);
        return PersonalDataResult.Of(delivered is null ? [] : [delivered]);
    }

    /// <summary>
    /// The block does not apply: 08 §4.10 makes the cancellation of a notification proceed by suppression, and no obligation keeps it.
    /// <c>SUPUESTO</c> (part 21e-1): declared with the ground of the row, as its rectification.
    /// </summary>
    public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.RightNotApplicableToCategory));
    }

    /// <summary>
    /// The suppression of the titular (08 §4.10: <c>suprimir --scope notifications</c>, cancellation "Procede"): the signed boundary is asked before any
    /// account or row is read, dry run included, and refuses the request until the recipient has a verifiable historical attribution; this never returns a
    /// result.
    /// </summary>
    /// <exception cref="InvalidOperationException">No command is in progress, or the boundary answered without refusing.</exception>
    /// <exception cref="Microsoft.Data.SqlClient.SqlException">The boundary refused the request (52002) or the identity cannot run it (229).</exception>
    public async Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        return await boundary.RefuseRequestAsync(context.Tenant, context.ArcoRequestId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The distinct ids of <paramref name="items"/> in ascending ordinal order: what an outcome counts and digests.</summary>
    /// <param name="items">The ids of the items, in any order.</param>
    /// <exception cref="ArgumentException">An id is empty or has a character that JCS would escape or that is not of an id.</exception>
    internal static SortedSet<string> Canonical(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var texts = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item) || !item.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/'))
            {
                throw new ArgumentException("An item is an id: letters and digits of ASCII, hyphens and the slash of a composite key.", nameof(items));
            }

            texts.Add(item);
        }

        return texts;
    }

    /// <summary>
    /// The SHA-256 of the JCS array of the distinct ids of <paramref name="items"/>, in ascending ordinal order (<c>["a","b"]</c>, UTF-8): the version 1 of
    /// <see cref="PersonalDataItems"/>, for an id that is no single <see cref="Guid"/> or integer (<c>PA-021-18</c> c).
    /// </summary>
    /// <param name="items">The ids of the items, in any order.</param>
    internal static byte[] Digest(IEnumerable<string> items) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("[" + string.Join(',', Canonical(items).Select(static item => $"\"{item}\"")) + "]"));

    /// <summary>What the access delivers of this table for <paramref name="notifications"/>; null when there is nothing.</summary>
    /// <param name="subjectRef">The pseudonym of the titular, or null.</param>
    /// <param name="notifications">The notifications of the titular.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task<PersonalDataOutcome?> DeliveredAsync(Guid? subjectRef, IReadOnlyList<Guid> notifications, CancellationToken cancellationToken);

    /// <summary>Writes to <paramref name="delivery"/> the items of this table of <paramref name="notifications"/> (<see cref="NotificationAccess"/>).</summary>
    /// <param name="notifications">The notifications of the titular.</param>
    /// <param name="delivery">Where the items are written.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task WriteAsync(IReadOnlyList<Guid> notifications, IPersonalDataDelivery delivery, CancellationToken cancellationToken);

    private static Guid? SubjectRef(PersonalDataSubject subject) => subject.Employee?.Value;

    /// <summary>The users the notifications of <paramref name="subject"/> went to: their user and the one of the account of their worker, if any.</summary>
    private async Task<IReadOnlyList<UserId>> UsersOfAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        var users = new HashSet<UserId>();
        if (subject.User is { } user)
        {
            users.Add(user);
        }

        if (subject.Employee is { } employee && await recipients.FindUserOfWorkerAsync(employee, cancellationToken).ConfigureAwait(false) is { } account)
        {
            users.Add(account);
        }

        return [.. users];
    }

    /// <summary>The notifications that went to <paramref name="users"/>, for the access.</summary>
    private async Task<IReadOnlyList<Guid>> OfUsersAsync(IReadOnlyList<UserId> users, CancellationToken cancellationToken)
    {
        var notifications = new List<Guid>();
        foreach (var user in users.Distinct())
        {
            notifications.AddRange(await Context.Notifications.AsNoTracking()
                .Where(notification => notification.RecipientUserId == user)
                .Select(static notification => notification.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false));
        }

        return notifications;
    }
}
