using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Retention;

/// <summary>
/// The contract of BLK-F1-033 (§2; part 33c-1) over one table of <c>time</c> (part 33i-1b-1): what the stores of the punch and what surrounds it share.
/// The pipeline of Compliance and the package <c>jornada-arco-access/v1</c> call it, in the scope of the tenant of the operation, under the row-level
/// security of <c>time</c>, through the context of the module enlisted in the connection and the transaction of the unit of work of the scope (rule R10).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (§2 of the note of BLK-F1-033; part 33i-1b-1): the punches of a worker, their attempts, their annotations, the changes of their status,
/// the state of their sequence and the status in force of each punch are the record of their workday (<see cref="DataCategory.TimeRecord"/>; 08 §4.10,
/// "Registro de jornada: marcajes, cadena de hashes, correcciones"), and so are the corrections of their record, the events of their life and the notes
/// about the punches and corrections of the worker (part 33i-1b-2). Their titular is the worker (<see cref="PersonalDataSubject.Employee"/>), so a subject
/// given only by a user finds nothing here, and nothing is read for it. A row of <c>time</c> names a user only as the author of an act
/// (<see cref="DataCategory.Audit"/>, part 33i-1e), with one exception: the provisional punches of the walking skeleton recorded before BLK-F1-002 (part
/// 2e-4) stored the <c>UserId</c> of the person in <c>time.Punch.EmployeeId</c> (append-only, so they stay); no worker finds them, and the package does not
/// name them (the open question 66 of the note).
/// </para>
/// <para>
/// A store of another category (<see cref="DataCategory.RiskSignals"/>) overrides <see cref="Category"/>, <see cref="Rectification"/>,
/// <see cref="SuppressAsync"/> and <see cref="ExpireAsync"/>.
/// </para>
/// <para>
/// The access delivers what <see cref="TimeTrackingAccess"/> says of each row of the titular, whatever its status: a punch under review or invalidated is
/// delivered as any other (D18), and its time goes with the evidence of that time as it was recorded (RN-007), never presented as certified.
/// </para>
/// <para>
/// By default, the store is part of the chain of the worker (06 §5.1 <c>AppendOnly</c>, 06 §5.3: <c>time.Punch</c>, <c>time.PunchAttempt</c>,
/// <c>time.PunchAnnotation</c> and <c>time.PunchStatusChange</c>), under <c>DENY UPDATE, DELETE</c>, with the daily Merkle root anchored in WORM. No
/// handler changes, erases, blocks or dissociates a row of it: the suppression of the titular does not apply because the law keeps the record
/// (<see cref="PersonalDataGround.LegalObligation"/>), and the dissociation by term does not apply because the pseudonymous header stays with its hash, so
/// that the chain can still be verified (08 §4.4; 06 §8, R-LAB: the dissociation erases the personal data of <c>Employee</c> and the notes elsewhere;
/// <see cref="PersonalDataGround.SecurityAndIntegrity"/>). A store with other measures overrides <see cref="ExpireAsync"/>. Nothing here writes, so no
/// legal hold is asked (D28).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (§4, <c>SUPUESTO</c> 11): the block of an ARCO resolution only records the resolution; the state <c>Blocked</c> comes with the term from
/// the retention job of BLK-F2-001, so a retention by term that blocks fails closed until then.
/// </para>
/// </remarks>
internal abstract class TimeTrackingStoreHandler(TimeTrackingDbContext context) : IPersonalDataHandler
{
    /// <inheritdoc />
    public virtual DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public abstract PersonalDataStore Store { get; }

    /// <summary>
    /// 08 §4.10: the record of the workday is rectified only by an event of correction that the worker accepts or rejects, and the original is never
    /// touched (D14, PRV-019; BLK-F1-019). What derives from a punch (its status in force, the state of the sequence) follows the correction; an annotation
    /// of the worker never modifies the punch (D30).
    /// </summary>
    public virtual PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <summary>The context of the module, in the scope of the operation.</summary>
    protected TimeTrackingDbContext Context { get; } = context;

    /// <summary>The access of the titular: their items, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsOfAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data (part 33i-1b-1): the same items, each written to <paramref name="delivery"/>. A read only.</summary>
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

    /// <summary>
    /// The suppression of the titular does not apply: the law keeps the record of the workday (LFT art. 804; LFPDPPP art. 25; 08 §4.10, cancellation
    /// "improcedente: se bloquea"). Nothing is erased, so no legal hold is asked.
    /// </summary>
    public virtual Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term of a row of the chain (06 §8, R-LAB; 08 §4.4): the dissociation does not apply to it, because its pseudonymous header stays
    /// with its hash and the chain stays verifiable; the block of the term is of BLK-F2-001 and R-LAB never deletes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public virtual Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity)),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw NeverDeleted(Store, context.Measure),
        };
    }

    /// <summary>The block by term, which is of BLK-F2-001 (§4, <c>SUPUESTO</c> 11): it fails closed, and the pipeline rolls the operation back.</summary>
    internal static InvalidOperationException BlockByTermPending(PersonalDataStore store) => new(
        $"The block by term of {store} (DataLifecycleState = 'Blocked', past the active phase) comes with the retention job of BLK-F2-001; nothing is blocked.");

    /// <summary>R-LAB never deletes the record of the workday (06 §8): it fails closed.</summary>
    internal static InvalidOperationException NeverDeleted(PersonalDataStore store, RetentionMeasure measure) => new(
        $"06 §8 (R-LAB) dissociates {store}, it never deletes it; the measure {measure} does not apply to it.");

    /// <summary>
    /// A measure of retention that needs the privileged path (BLK-F1-033 part 33g-1, the signed procedures <c>retention.*</c> of PR #48, as
    /// <c>retention.usp_DissociateEmployee</c> of 06 §8): it fails closed, and the pipeline rolls the operation back.
    /// </summary>
    internal static InvalidOperationException PrivilegedPathPending(PersonalDataStore store, RetentionMeasure measure) => new(
        $"The measure {measure} on {store} goes through the signed procedures of retention (part 33g-1, PR #48); the application does not run it.");

    /// <summary>The records of the worker in this store, each with its id (<see cref="PersonalDataItems"/>) and its fields.</summary>
    /// <param name="worker">The worker of the titular.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken);

    private Task<IReadOnlyList<PersonalDataRecord>> RecordsOfAsync(PersonalDataSubject subject, CancellationToken cancellationToken) =>
        subject.Employee is { } worker ? RecordsAsync(worker, cancellationToken) : Task.FromResult<IReadOnlyList<PersonalDataRecord>>([]);

    private static PersonalDataResult Delivered(PersonalDataSubject subject, IReadOnlyList<PersonalDataRecord> records) => records.Count == 0
        ? PersonalDataResult.Of([])
        : PersonalDataResult.Of(new PersonalDataOutcome(
            PersonalDataAction.Delivered, subject.Employee?.Value, records.Count, PersonalDataItems.Sha256(records.Select(static record => record.Id))));
}
