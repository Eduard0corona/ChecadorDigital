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
/// <c>notif</c> (BLK-F1-021 part 21e-1). What both tables share: what is selected, by whom, and the result. Only the pipeline of Compliance calls it
/// (BLK-F1-033 §2); no job of retention is scheduled yet.
/// </summary>
/// <remarks>
/// <para>
/// Every operation runs in the scope of the tenant of its context, under the row-level security of <c>notif</c>, and reads and writes only through the
/// context of the module, enlisted in the connection and the transaction of the unit of work of the scope: the pipeline commits the deletion with its
/// purge log and its audit entry, or rolls all of them back (rule R10). The candidates are the notifications the operation selects: by their creation, or
/// by their recipient.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 21e-1; <c>PA-021-18</c> a): a notification belongs to a user (<c>RecipientUserId</c>). A titular is found by their user and, when the
/// pipeline gives their worker (an ARCO request names an <see cref="EmployeeId"/>), by the user of the account of that worker in the tenant
/// (<see cref="IRecipientQueries.FindUserOfWorkerAsync"/>), whatever its status; a worker who never had an account has no notification.
/// </para>
/// <para>
/// Only the retention role deletes these tables (<c>Suppressible</c>): run with the identity of the API or the worker, a deletion fails with error 229 and
/// touches nothing.
/// </para>
/// </remarks>
internal abstract class NotificationStoreHandler(NotificationsDbContext context, IRecipientQueries recipients) : IPersonalDataHandler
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

    /// <summary>The retention by term: what the selection selects is deleted, skipping what a legal hold covers.</summary>
    /// <exception cref="InvalidOperationException">The measure is not <see cref="RetentionMeasure.Delete"/> (06 §8: a notification is deleted, never blocked or dissociated).</exception>
    public async Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Measure != RetentionMeasure.Delete)
        {
            throw new InvalidOperationException($"06 §8 deletes the notifications; the measure {context.Measure} does not apply to them.");
        }

        using var tenantScope = TenantScope.Begin(context.Tenant);
        List<Candidate> candidates;
        switch (context.Selection)
        {
            case RetentionSelection.RecordedBefore before:
                var cutoffUtc = before.Cutoff.ToDateTimeUtc();
                candidates = await Context.Notifications.AsNoTracking()
                    .Where(notification => notification.CreatedAtUtc < cutoffUtc)
                    .Select(static notification => new Candidate(notification.Id, notification.RecipientUserId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                break;
            case RetentionSelection.OfSubjects subjects:
                var users = new List<UserId>();
                foreach (var subject in subjects.Subjects)
                {
                    users.AddRange(await UsersOfAsync(subject, cancellationToken).ConfigureAwait(false));
                }

                candidates = await OfUsersAsync(users, cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException("A selection of retention is by the age of the data or by people.");
        }

        return await EraseAsync(candidates, static user => PersonalDataSubject.Of(user), subjectRef: null, context.DryRun, context.LegalHolds, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The access of the titular: their items, delivered (counted with their digest; <see cref="DeliverAsync"/> writes them). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var candidates = await OfUsersAsync(await UsersOfAsync(context.Subject, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        var delivered = await DeliveredAsync(SubjectRef(context.Subject), [.. candidates.Select(static candidate => candidate.Id)], cancellationToken)
            .ConfigureAwait(false);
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
        var candidates = await OfUsersAsync(await UsersOfAsync(context.Subject, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<Guid> notifications = [.. candidates.Select(static candidate => candidate.Id)];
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

    /// <summary>The suppression of the titular (08 §4.10: <c>suprimir --scope notifications</c>), skipping what a legal hold covers.</summary>
    public async Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var candidates = await OfUsersAsync(await UsersOfAsync(context.Subject, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return await EraseAsync(candidates, _ => context.Subject, SubjectRef(context.Subject), context.DryRun, context.LegalHolds, cancellationToken)
            .ConfigureAwait(false);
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

    /// <summary>What the suppression or the retention of <paramref name="candidates"/> does in this table, inside the transaction of the unit of work.</summary>
    /// <param name="candidates">The notifications the operation selects, with their recipients.</param>
    /// <param name="subjectOf">The titular to ask the filter of legal holds about, from a recipient.</param>
    /// <param name="subjectRef">The pseudonym of the titular of the outcomes, or null for a run of retention.</param>
    /// <param name="dryRun">Whether only to count.</param>
    /// <param name="legalHolds">The filter of legal holds of the operation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task<PersonalDataResult> EraseAsync(
        IReadOnlyList<Candidate> candidates,
        Func<UserId, PersonalDataSubject> subjectOf,
        Guid? subjectRef,
        bool dryRun,
        ILegalHoldFilter legalHolds,
        CancellationToken cancellationToken);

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

    private async Task<List<Candidate>> OfUsersAsync(IReadOnlyList<UserId> users, CancellationToken cancellationToken)
    {
        var candidates = new List<Candidate>();
        foreach (var user in users.Distinct())
        {
            candidates.AddRange(await Context.Notifications.AsNoTracking()
                .Where(notification => notification.RecipientUserId == user)
                .Select(static notification => new Candidate(notification.Id, notification.RecipientUserId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false));
        }

        return candidates;
    }

    /// <summary>A notification the operation selects, and its recipient.</summary>
    /// <param name="Id">The notification.</param>
    /// <param name="Recipient">Its recipient.</param>
    protected sealed record Candidate(Guid Id, UserId Recipient);
}
