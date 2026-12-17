using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Persistence;

namespace Jornada.Modules.Organization.Retention;

/// <summary>
/// The contract of BLK-F1-033 (§2; part 33c-1) over one table of <c>org</c> (part 33i-1c-1): what the stores of the module share. The pipeline of
/// Compliance and the package <c>jornada-arco-access/v1</c> call it, in the scope of the tenant of the operation, under the row-level security of
/// <c>org</c>, through the context of the module enlisted in the connection and the transaction of the unit of work of the scope (rule R10).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1c-1): the titular of the data of <c>org</c> is the worker (<see cref="PersonalDataSubject.Employee"/>; an ARCO request
/// always names one, <c>SubjectEmployeeId</c>). A subject given only by a user finds nothing in the stores of the worker: a person without a worker has
/// none there. Only <c>org.RoleAssignment</c>, whose rows name a user, also looks for the user of the account of the worker.
/// </para>
/// <para>
/// The access delivers what <see cref="OrganizationAccess"/> says of each row of the titular: every column, except what is not theirs.
/// </para>
/// <para>
/// By default, the store is a pseudonymous relation of the record of the workday (<see cref="DataCategory.TimeRecord"/>, §2): 06 §8 keeps it (R-LAB: the
/// dissociation deletes only the personal data of <c>org.Employee</c>), so a suppression does not apply (<see cref="PersonalDataGround.LegalObligation"/>),
/// a dissociation leaves it as it is, and it is never deleted. A store with other measures overrides <see cref="ExpireAsync"/> and
/// <see cref="SuppressAsync"/>.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (§4, <c>SUPUESTO</c> 11): the block of an ARCO resolution only records the resolution (the pipeline writes it in
/// <c>compl.ArcoCommandRun</c>); the state <c>Blocked</c> of the worker comes with the term, past the active phase, from the retention job of BLK-F2-001,
/// whose phase is a legal parameter of the catalog. So <see cref="BlockAsync"/> touches nothing and reports no item, and a retention by term that blocks
/// fails closed until then.
/// </para>
/// </remarks>
internal abstract class OrganizationStoreHandler(OrganizationDbContext context) : IPersonalDataHandler
{
    /// <inheritdoc />
    public virtual DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public abstract PersonalDataStore Store { get; }

    /// <summary>
    /// 08 §4.10 and the ARCO matrix: the profile, the contact and the relations of the worker are rectified by an edit of human resources recorded in the
    /// audit log (UX-077 and the screens of the structure; §4, <c>SUPUESTO</c> 12); the closure of the managers, by its assignments.
    /// </summary>
    public PersonalDataRectification Rectification => PersonalDataRectification.ByAuditedEdit;

    /// <summary>The context of the module, in the scope of the operation.</summary>
    protected OrganizationDbContext Context { get; } = context;

    /// <summary>The access of the titular: their items, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data (part 33i-1c-1): the same items, each written to <paramref name="delivery"/>. A read only.</summary>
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
    /// The suppression of the titular does not apply: the law keeps the record of the workday and what makes it (LFT art. 804; 08 §4.10, cancellation
    /// "improcedente: bloquear"; the ARCO matrix never orders it for the category).
    /// </summary>
    public virtual Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term of a pseudonymous relation (06 §8, R-LAB): the dissociation keeps it, so it touches nothing; the block of the term is of
    /// BLK-F2-001 and R-LAB never deletes.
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

    /// <summary>The records of the titular in this store, each with its id (<see cref="PersonalDataItems"/>) and its fields.</summary>
    /// <param name="subject">The titular.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(PersonalDataSubject subject, CancellationToken cancellationToken);

    /// <summary>The worker of the titular, or null when the subject names none.</summary>
    protected static Guid? WorkerOf(PersonalDataSubject subject) => subject.Employee?.Value;

    private static PersonalDataResult Delivered(PersonalDataSubject subject, IReadOnlyList<PersonalDataRecord> records) => records.Count == 0
        ? PersonalDataResult.Of([])
        : PersonalDataResult.Of(new PersonalDataOutcome(
            PersonalDataAction.Delivered, WorkerOf(subject), records.Count, PersonalDataItems.Sha256(records.Select(static record => record.Id))));
}
