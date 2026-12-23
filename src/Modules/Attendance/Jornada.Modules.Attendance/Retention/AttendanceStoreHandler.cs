using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Retention;

/// <summary>
/// The contract of BLK-F1-033 (§2; part 33c-1) over one table of <c>att</c> (part 33i-1d-1; the weekly summary since BLK-F1-028 part 28c): what the
/// stores of the module share. The pipeline of Compliance and the package <c>jornada-arco-access/v1</c> call it, in the scope of the tenant of the
/// operation, under the row-level security of <c>att</c>, through the context of the module enlisted in the connection and the transaction of the unit of
/// work of the scope (rule R10).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (§2 of the note of BLK-F1-033; part 33i-1d-1): the calculated workdays and the missing punches of a worker are the record of their
/// workday as the calculation gives it (<see cref="DataCategory.TimeRecord"/>, 06 §8 R-LAB). So are the versions of their weekly summary, their answers and
/// the cases their objections open (BLK-F1-028 part 28c; 08 §4.10 names "resúmenes semanales y objeciones" in the row of the record, and 06 §8 puts
/// <c>Timesheet*</c> in R-LAB). Their titular is the worker (<see cref="PersonalDataSubject.Employee"/>); no row of <c>att</c> names a user but as the
/// author of an act (<see cref="DataCategory.Audit"/>: who wrote a missing punch, who answered a version, who of HR took a case), so a subject given only by
/// a user finds nothing here, and nothing is read for it.
/// </para>
/// <para>
/// The workdays and the missing punches are projections (06 §5.1, RN-223): the recalculation rebuilds them from the punches in force, the schedule and the
/// values of each date, so they have no probative value of their own (06 §3.7) and follow the datum they derive from (08 §4.10, "Igual que el dato de
/// origen"). The weekly summary is not rebuilt: it is the evidence of what the worker was shown and answered (RN-169, RN-188, D29). Either way the access
/// delivers them (<see cref="AttendanceAccess"/>), a correction of the record rectifies them (the workdays are recalculated, the summary issues a new
/// version and keeps the old one with its answer), the suppression does not apply because the law keeps the record, and the dissociation of the term keeps
/// the pseudonymous rows (06 §8, R-LAB); a store tied to the chain of the worker says that its dissociation does not apply
/// (<see cref="Dissociation"/>). Nothing here writes, so no legal hold is asked (D28).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (§4, <c>SUPUESTO</c> 11): the block of an ARCO resolution only records the resolution; the state <c>Blocked</c> comes with the term from
/// the retention job of BLK-F2-001, so a retention by term that blocks fails closed until then.
/// </para>
/// </remarks>
internal abstract class AttendanceStoreHandler(AttendanceDbContext context) : IPersonalDataHandler
{
    /// <inheritdoc />
    public DataCategory Category => DataCategory.TimeRecord;

    /// <inheritdoc />
    public abstract PersonalDataStore Store { get; }

    /// <summary>
    /// 08 §4.10: the record of the workday, its weekly summaries and their objections are rectified only by an event of correction that the worker accepts
    /// or rejects, and the original is never touched (D14, PRV-019). What derives from it is recalculated after the correction (BLK-F1-017 part 17c), and a
    /// summary whose week changed issues a new version (RN-169, BLK-F1-028 part 28c); no row of <c>att</c> is ever edited by hand.
    /// </summary>
    public PersonalDataRectification Rectification => PersonalDataRectification.ByCorrectionEvent;

    /// <summary>The context of the module, in the scope of the operation.</summary>
    protected AttendanceDbContext Context { get; } = context;

    /// <summary>
    /// What the dissociation by term answers for the store. By default it applies and touches nothing: the dissociation erases the personal data of the
    /// worker in <c>org.Employee</c> and the notes, and the pseudonymous rows stay (06 §8, R-LAB). A store whose rows are tied to the chain of the worker
    /// overrides it.
    /// </summary>
    protected virtual PersonalDataResult Dissociation => PersonalDataResult.Of([]);

    /// <summary>The access of the titular: their items, delivered (counted with their digest). Holds do not apply.</summary>
    public async Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var tenantScope = TenantScope.Begin(context.Tenant);
        var records = await RecordsOfAsync(context.Subject, cancellationToken).ConfigureAwait(false);
        return Delivered(context.Subject, records);
    }

    /// <summary>The access of the titular with their data (part 33i-1d-1): the same items, each written to <paramref name="delivery"/>. A read only.</summary>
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
    /// The suppression of the titular does not apply: the law keeps the record of the workday (LFT art. 804; 08 §4.10, cancellation "improcedente:
    /// bloquear"), and what derives from it follows its origin. Nothing is erased, so no legal hold is asked.
    /// </summary>
    public Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation));
    }

    /// <summary>
    /// The retention by term (06 §8, R-LAB): the dissociation erases the personal data of the worker elsewhere and keeps these pseudonymous rows, so it
    /// touches nothing (<see cref="Dissociation"/>); the block of the term is of BLK-F2-001 and R-LAB never deletes.
    /// </summary>
    /// <exception cref="InvalidOperationException">The measure blocks or deletes.</exception>
    public virtual Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => Task.FromResult(Dissociation),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw NeverDeleted(Store, context.Measure),
        };
    }

    /// <summary>The block by term comes with the retention job of BLK-F2-001.</summary>
    protected static InvalidOperationException BlockByTermPending(PersonalDataStore store) => new(
        $"The block by term of {store} (DataLifecycleState = 'Blocked', past the active phase) comes with the retention job of BLK-F2-001; nothing is blocked.");

    /// <summary>R-LAB dissociates, it never deletes.</summary>
    protected static InvalidOperationException NeverDeleted(PersonalDataStore store, RetentionMeasure measure) => new(
        $"06 §8 (R-LAB) dissociates {store}, it never deletes it; the measure {measure} does not apply to it.");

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
