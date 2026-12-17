using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>time.Punch</c>: the punches of the worker, valid, under review or invalidated (D18), in the order of their trusted time. The
/// provisional rows of the walking skeleton that stored a user instead of a worker (BLK-F1-002 part 2e-4) belong to no worker and are never found.
/// </summary>
internal sealed class PunchHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.Punch");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.Punches.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.TrustedOccurredAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary><c>TimeRecord</c> in <c>time.PunchAttempt</c>: the attempts attributed to the worker that are not punches (RN-144), kept as evidence (D18).</summary>
internal sealed class PunchAttemptHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchAttempt");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchAttempts.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.TrustedOccurredAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchAnnotation</c>: the annotations of the worker on their punches (D30), in the order of the chain. Only the worker of the
/// punch annotates it, so every annotation of the worker is theirs.
/// </summary>
internal sealed class PunchAnnotationHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchAnnotation");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchAnnotations.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.LedgerSeq)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchStatusChange</c>: the changes of the status of the punches of the worker (RN-180), in the order of the chain: a review
/// that validates or reopens, an automatic revalidation, an invalidation by a correction, an escalation by a later signal.
/// </summary>
internal sealed class PunchStatusChangeHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchStatusChange");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchStatusChanges.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.LedgerSeq)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.EmployeePunchState</c>: the state of the sequence of the worker for the hot path (one row, RN-022).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1b-1): the row is <c>Suppressible</c> (06 §5.1): the application only inserts and updates it, and only the retention role
/// deletes it, with the dissociation of the worker (<c>retention.usp_DissociateEmployee</c>, 06 §8). So the dissociation by term fails closed until the
/// privileged path (part 33g-1, PR #48), as the free texts of <c>sched</c> in part 33i-1c-2. The suppression of the titular does not apply, as for the rest
/// of the record: it is the state of their record of the workday, which the punch path reads, and it is erased with the dissociation, never before.
/// </remarks>
internal sealed class EmployeePunchStateHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.EmployeePunchState");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => throw PrivilegedPathPending(Store, context.Measure),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw NeverDeleted(Store, context.Measure),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.EmployeePunchStates.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchView</c>: the status in force of each punch of the worker, in the order of its original time.
/// </summary>
/// <remarks>
/// A projection (06 §5.1): rebuildable from the punches and their events, with no probative value of its own, so it follows the punch it projects (08
/// §4.10): the dissociation keeps its pseudonymous rows and touches nothing, as the workdays of <c>att</c> in part 33i-1d-1.
/// </remarks>
internal sealed class PunchViewHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchView");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Dissociate ? Task.FromResult(PersonalDataResult.Of([])) : base.ExpireAsync(context, cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchViews.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.OriginalOccurredAtUtc)
            .ThenBy(static row => row.PunchId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}
