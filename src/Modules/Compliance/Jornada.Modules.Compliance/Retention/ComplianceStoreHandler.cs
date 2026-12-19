using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// The contract of BLK-F1-033 (§2; part 33c-1) over one table of <c>compl</c> (parts 33i-1e-1 and 33i-1e-2a): what the stores of the agreements, the
/// consents, the DPA, the ARCO requests, the audit log, the legal holds and the purge log share. The pipeline of this module and the package <c>jornada-arco-access/v1</c> call it, in the scope of the tenant of the
/// operation, under the row-level security of <c>compl</c>, through the context of the module enlisted in the connection and the transaction of the unit of
/// work of the scope (rule R10).
/// </summary>
/// <remarks>
/// <para>
/// No handler of this part changes, dissociates or deletes a row: the acts of the agreement and of the consents enter the chain (06 §5.3), the DPA is the
/// evidence of PRV-001, and the ARCO request with its events, its resolution and its runs is the record of how the responsible answered. The access
/// delivers them (<see cref="ComplianceAccess"/>); the suppression of a titular does not apply, because the law keeps them; the block of an ARCO resolution
/// only records the resolution (§4, <c>SUPUESTO</c> 11). Nothing is erased, so no legal hold is asked (D28). A store whose suppression is another one
/// says so in its own <see cref="SuppressAsync"/>.
/// </para>
/// <para>
/// The retention by term, by default (06 §8, R-LAB): the dissociation erases the personal data of the worker elsewhere and keeps these pseudonymous rows as
/// they are, so it touches nothing; the block by term is of BLK-F2-001 and R-LAB never deletes. A store whose rows cannot stay as they are says so in its
/// own <see cref="ExpireAsync"/>.
/// </para>
/// </remarks>
internal abstract class ComplianceStoreHandler(ComplianceDbContext context) : IPersonalDataHandler
{
    /// <inheritdoc />
    public abstract DataCategory Category { get; }

    /// <inheritdoc />
    public abstract PersonalDataStore Store { get; }

    /// <inheritdoc />
    public abstract PersonalDataRectification Rectification { get; }

    /// <summary>The context of the module, in the scope of the operation.</summary>
    protected ComplianceDbContext Context { get; } = context;

    /// <summary>The access of the titular: their items, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data (part 33i-1e-1): the same items, each written to <paramref name="delivery"/>. A read only.</summary>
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

    /// <summary>The block of an ARCO resolution: only the resolution is recorded (§4, <c>SUPUESTO</c> 11); nothing of the store changes.</summary>
    public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.Of([]));
    }

    /// <summary>
    /// The suppression of the titular does not apply: the law keeps the acts of the agreement and the consents (the record of the workday, LFT art. 804),
    /// the evidence of the DPA (PRV-001) and the record of the ARCO procedure (08 §4.10, cancellation "improcedente: bloquear"). Nothing is erased, so no
    /// legal hold is asked.
    /// </summary>
    public virtual Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term (06 §8, R-LAB): the dissociation keeps the pseudonymous rows and touches nothing; the block of the term is of BLK-F2-001 and
    /// R-LAB never deletes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public virtual Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.Of([])),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw new InvalidOperationException($"06 §8 (R-LAB) dissociates {Store}, it never deletes it; the measure {context.Measure} does not apply to it."),
        };
    }

    /// <summary>The block by term, which is of BLK-F2-001 (§4, <c>SUPUESTO</c> 11): it fails closed, and the pipeline rolls the operation back.</summary>
    internal static InvalidOperationException BlockByTermPending(PersonalDataStore store) => new(
        $"The block by term of {store} (DataLifecycleState = 'Blocked', past the active phase) comes with the retention job of BLK-F2-001; nothing is blocked.");

    /// <summary>
    /// A measure of retention that needs the privileged path (BLK-F1-033 part 33g-1, the signed procedures <c>retention.*</c> of PR #48, as
    /// <c>retention.usp_DissociateEmployee</c> of 06 §8): it fails closed, and the pipeline rolls the operation back.
    /// </summary>
    internal static InvalidOperationException PrivilegedPathPending(PersonalDataStore store, RetentionMeasure measure) => new(
        $"The measure {measure} on {store} goes through the signed procedures of retention (part 33g-1, PR #48); the application does not run it.");

    /// <summary>
    /// The suppression of a store whose rows the application only inserts and the retention deletes (06 §5.1, suppressible): it goes through the signed
    /// procedures of retention (part 33g-1, PR #48) and fails closed until then, so nothing is deleted and no legal hold is asked; the pipeline rolls the
    /// operation back.
    /// </summary>
    internal static InvalidOperationException SuppressionPending(PersonalDataStore store) => new(
        $"The suppression of {store} goes through the signed procedures of retention (part 33g-1, PR #48); the application does not run it; nothing is deleted.");

    /// <summary>
    /// The users of the titular in the tenant of the scope: the one given and that of the account of their worker, whatever its status (D56: a datum of
    /// theirs went to it), each once. Read in the tenant scope the caller opened.
    /// </summary>
    /// <param name="subject">The titular.</param>
    /// <param name="accounts">The accounts of the workers (identity.TenantMembership).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected static async Task<IReadOnlyCollection<UserId>> UsersAsync(
        PersonalDataSubject subject, IEmployeeAccounts accounts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(accounts);
        var users = new HashSet<UserId>();
        if (subject.User is { } user)
        {
            users.Add(user);
        }

        if (subject.Employee is { } employee && await accounts.FindUserAsync(employee, cancellationToken).ConfigureAwait(false) is { } account)
        {
            users.Add(account);
        }

        return users;
    }

    /// <summary>The records of the titular in this store, each with its id (<see cref="PersonalDataItems"/>) and its fields.</summary>
    /// <param name="subject">The titular.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken);

    private static PersonalDataResult Delivered(PersonalDataSubject subject, IReadOnlyList<PersonalDataRecord> records) => records.Count == 0
        ? PersonalDataResult.Of([])
        : PersonalDataResult.Of(new PersonalDataOutcome(
            PersonalDataAction.Delivered, subject.Employee?.Value, records.Count, PersonalDataItems.Sha256(records.Select(static record => record.Id))));
}
