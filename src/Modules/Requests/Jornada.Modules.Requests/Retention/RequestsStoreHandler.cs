using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Retention;

/// <summary>
/// The contract of BLK-F1-033 (§2; part 33c-1) over one table of <c>req</c> (parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4): what the steps of the approvals,
/// their notes, the delegations, the escalations, the requests and their events share. The pipeline of Compliance and the package <c>jornada-arco-access/v1</c> call it, in the scope of the tenant
/// of the operation, under the row-level security of <c>req</c>, through the context of the module enlisted in the connection and the transaction of the
/// unit of work of the scope (rule R10).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (§2 of the note of BLK-F1-033; part 33i-1e-2b): a step and the notes about it are the request of a worker and its answer
/// (<see cref="DataCategory.Requests"/>; 08 §4.10, "Solicitudes"; 06 §8: <c>req.*</c>). Their titular is the worker the subject is about
/// (<c>SubjectEmployeeId</c> of the step, <c>EmployeeId</c> of the note: <see cref="PersonalDataSubject.Employee"/>), and so of the escalations of the
/// step; the titulars of a delegation are its delegator and its delegate (part 33i-1e-3); the titular of a request is its beneficiary (<c>EmployeeId</c>),
/// and so of its events (part 33i-1e-4). So a subject given only by a user finds nothing here, and nothing is read for it: a user appears in <c>req</c>
/// only as who asked, filed, decided, acted, wrote, created or changed (<see cref="DataCategory.Audit"/>, part 33i-1e-2a). The users of the titular (the
/// one of the subject, if any, and the one <c>identity.TenantMembership</c> links to their worker in the tenant, whatever its status:
/// <see cref="IEmployeeAccounts"/>) only say whether the titular asked for a step, wrote a note, created or changed a delegation or a request, filed a
/// request, or acted, or was acted on behalf of, in one of its events.
/// </para>
/// <para>
/// The access delivers what <see cref="RequestsAccess"/> says of each row of the titular: their own data, never who else decides, decided or wrote.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (§4, <c>SUPUESTO</c> 11): the block of an ARCO resolution only records the resolution; the state <c>Blocked</c> comes with the term from
/// the retention job of BLK-F2-001, so a retention by term that blocks fails closed until then. No handler of <c>req</c> deletes a row or a text yet, so
/// none asks a legal hold (D28): what would erase fails closed.
/// </para>
/// </remarks>
internal abstract class RequestsStoreHandler(RequestsDbContext context, IEmployeeAccounts accounts) : IPersonalDataHandler
{
    /// <inheritdoc />
    public DataCategory Category => DataCategory.Requests;

    /// <inheritdoc />
    public abstract PersonalDataStore Store { get; }

    /// <summary>
    /// 08 §4.10, "Solicitudes": "Procede si no afecta un registro ya cerrado; si lo afecta, por corrección". The subject of every step of today is a correction
    /// of the record of the workday (<c>PunchCorrection</c>), and neither a step nor a note is ever edited by hand: the worker asks again, and a new step
    /// replaces the open one (D14). Neither is a request: each change of it is an append-only event (03 §10), and other days are another request.
    /// </summary>
    public PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <summary>The context of the module, in the scope of the operation.</summary>
    protected RequestsDbContext Context { get; } = context;

    /// <summary>The access of the titular: their items, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsOfAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data (part 33i-1e-2b): the same items, each written to <paramref name="delivery"/>. A read only.</summary>
    public async Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(delivery);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsOfAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        foreach (var record in records)
        {
            delivery.Write(record);
        }

        return Delivered(context.Subject, records);
    }

    /// <summary>The block of an ARCO resolution: only the resolution is recorded (§4, <c>SUPUESTO</c> 11); nothing of the store changes.</summary>
    public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.Of([]));
    }

    /// <inheritdoc />
    public abstract Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken);

    /// <summary>The block by term, which is of BLK-F2-001 (§4, <c>SUPUESTO</c> 11): it fails closed, and the pipeline rolls the operation back.</summary>
    internal static InvalidOperationException BlockByTermPending(PersonalDataStore store) => new(
        $"The block by term of {store} (DataLifecycleState = 'Blocked', past the active phase) comes with the retention job of BLK-F2-001; nothing is blocked.");

    /// <summary>R-LAB dissociates the requests of the worker and never deletes them (06 §8): it fails closed.</summary>
    internal static InvalidOperationException NeverDeleted(PersonalDataStore store, RetentionMeasure measure) => new(
        $"06 §8 (R-LAB) dissociates {store}, it never deletes it; the measure {measure} does not apply to it.");

    /// <summary>
    /// A measure of retention that needs the privileged path (BLK-F1-033 part 33g-1, the signed procedures <c>retention.*</c> of PR #48, as
    /// <c>retention.usp_DissociateEmployee</c> of 06 §8): it fails closed, and the pipeline rolls the operation back.
    /// </summary>
    internal static InvalidOperationException PrivilegedPathPending(PersonalDataStore store, RetentionMeasure measure) => new(
        $"The measure {measure} on {store} goes through the signed procedures of retention (part 33g-1, PR #48); the application does not run it.");

    /// <summary>
    /// The suppression of a store whose rows the application only inserts and the retention suppresses (06 §5.1, suppressible): it goes through the signed
    /// procedures of retention (part 33g-1, PR #48), which ask <c>IsHeld()</c> first (D28), and fails closed until then, so nothing is erased and no legal hold
    /// is asked; the pipeline rolls the operation back.
    /// </summary>
    internal static InvalidOperationException SuppressionPending(PersonalDataStore store) => new(
        $"The suppression of {store} goes through the signed procedures of retention (part 33g-1, PR #48); the application does not run it; nothing is erased.");

    /// <summary>The records of the worker in this store, each with its id (<see cref="PersonalDataItems"/>) and its fields.</summary>
    /// <param name="worker">The worker of the titular.</param>
    /// <param name="users">The users of the titular, which say whether they asked for, wrote, filed, created, changed or acted in a row; maybe none.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(
        EmployeeId worker, IReadOnlyCollection<UserId> users, CancellationToken cancellationToken);

    private async Task<IReadOnlyList<PersonalDataRecord>> RecordsOfAsync(PersonalDataSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Employee is not { } worker)
        {
            return [];
        }

        var users = new HashSet<UserId>();
        if (subject.User is { } user)
        {
            users.Add(user);
        }

        if (await accounts.FindUserAsync(worker, cancellationToken).ConfigureAwait(false) is { } account)
        {
            users.Add(account);
        }

        return await RecordsAsync(worker, users, cancellationToken).ConfigureAwait(false);
    }

    private static PersonalDataResult Delivered(PersonalDataSubject subject, IReadOnlyList<PersonalDataRecord> records) => records.Count == 0
        ? PersonalDataResult.Of([])
        : PersonalDataResult.Of(new PersonalDataOutcome(
            PersonalDataAction.Delivered, subject.Employee?.Value, records.Count, PersonalDataItems.Sha256(records.Select(static record => record.Id))));
}
