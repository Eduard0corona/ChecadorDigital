using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Scheduling.Assignments;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.WorkModes;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Scheduling.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>sched.ScheduleAssignment</c>: the schedules assigned to the worker alone (<c>TargetType = 'Employee'</c>), with their validity.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1c-2; <c>PREGUNTA ABIERTA</c> 43 of the note of BLK-F1-033): the assignments of the levels the worker belongs to (their group of
/// policies, team, work site, employer or the tenant) are the configuration of the tenant, shared with everyone at that level, not rows of the titular: they
/// are not delivered, as the name of a team in part 33i-1c-1. A row of another worker never is.
/// </remarks>
internal sealed class ScheduleAssignmentHandler(SchedulingDbContext context) : SchedulingStoreHandler(context)
{
    private const string EmployeeTarget = AssignmentVocabulary.Employee;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("sched.ScheduleAssignment");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(Guid worker, CancellationToken cancellationToken)
    {
        var rows = await Context.ScheduleAssignments.AsNoTracking()
            .Where(row => row.TargetType == EmployeeTarget && row.TargetId == worker)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(SchedulingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>sched.HybridPattern</c>: the hybrid calendars of the worker alone (<c>OwnerType = 'Employee'</c>), with their validity. The
/// calendar of a team is the configuration of the tenant (<see cref="ScheduleAssignmentHandler"/>): a work mode of the titular names it by id only.
/// </summary>
internal sealed class HybridPatternHandler(SchedulingDbContext context) : SchedulingStoreHandler(context)
{
    private const string EmployeeOwner = WorkModeVocabulary.EmployeeOwner;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("sched.HybridPattern");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(Guid worker, CancellationToken cancellationToken)
    {
        var rows = await Context.HybridPatterns.AsNoTracking()
            .Where(row => row.OwnerType == EmployeeOwner && row.OwnerId == worker)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(SchedulingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>sched.WorkModeAssignment</c>: the base work modes of the worker, with their hybrid calendar by id, the reference of their
/// agreement of remote work and their validity.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (§2 of the note of BLK-F1-033; part 33i-1c-2; <c>PREGUNTA ABIERTA</c> 46): the dissociation keeps the pseudonymous rows and erases
/// <c>TeleworkAgreementRef</c>, which may identify the person. The row is <c>ContentImmutable</c> and that column is not one of its mutable ones, so only the
/// privileged path could erase it (part 33g-1, with <c>retention.usp_DissociateEmployee</c>): the dissociation fails closed until then.
/// </remarks>
internal sealed class WorkModeAssignmentHandler(SchedulingDbContext context) : SchedulingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("sched.WorkModeAssignment");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Dissociate ? throw PrivilegedPathPending(Store, context.Measure) : base.ExpireAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(Guid worker, CancellationToken cancellationToken)
    {
        var rows = await Context.WorkModeAssignments.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(SchedulingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>sched.ShiftOverride</c>: the changes of shift of the worker by date (RN-040 step 1), with what each day schedules and whether it
/// designates a holiday to be worked (art. 75).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1c-2; <c>PREGUNTA ABIERTA</c> 44 of the note of BLK-F1-033 and <c>PA-F2-003-13</c> of BLK-F2-003): the reason is a free text that
/// whoever changed the shift wrote, which may name other people (a swap with a colleague) or speak of the health of the worker; it is withheld, and the
/// record says so (<c>reasonWithheld</c>). Who approved the change is a user of another person (<see cref="DataCategory.Audit"/>).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1c-2; <c>PREGUNTA ABIERTA</c> 46): the dissociation of 06 §8 (R-LAB) erases the notes with the personal data of the worker;
/// the reason is that note in this row, so it is erased with <c>retention.usp_DissociateEmployee</c>, which only the privileged path runs (part 33g-1),
/// as the number of employee of <c>org.Employment</c> in part 33i-1c-1: the dissociation fails closed until then. The rest of the row is pseudonymous and
/// stays.
/// </para>
/// </remarks>
internal sealed class ShiftOverrideHandler(SchedulingDbContext context) : SchedulingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("sched.ShiftOverride");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Dissociate ? throw PrivilegedPathPending(Store, context.Measure) : base.ExpireAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(Guid worker, CancellationToken cancellationToken)
    {
        var rows = await Context.ShiftOverrides.AsNoTracking().Where(row => row.EmployeeId == worker).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(SchedulingAccess.Record)];
    }
}
