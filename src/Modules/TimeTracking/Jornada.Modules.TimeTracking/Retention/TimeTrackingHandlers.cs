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

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchCorrection</c>: the corrections of the record of the worker (RN-160, RN-161), whoever proposed them and in whatever
/// status (a proposal of HR, a request or a counterproposal of the worker, one resolved without their agreement), in the order of their workday.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1b-2): the content of a correction is written once and only its projected status changes (06 §5.1 <c>ContentImmutable</c>);
/// rectifying it is a new correction (RN-160: "se puede corregir una corrección") and the original is never touched (D14). So, as for the chain, the
/// suppression of the titular does not apply (the law keeps the record), the dissociation by term does not apply (its content is in the chain through the
/// hash of its events), the block by term is of BLK-F2-001 and R-LAB never deletes. Nothing here writes, so no legal hold is asked.
/// </remarks>
internal sealed class PunchCorrectionHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchCorrection");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchCorrections.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.WorkdayDate)
            .ThenBy(static row => row.ProposedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchCorrectionEvent</c>: the steps of the life of the corrections of the worker (RN-187), in the order of the chain: the
/// proposal or request, the acceptance with its evidence, the rejection, the counterproposal, the lack of answer and the resolution of HR (D14).
/// </summary>
/// <remarks>
/// Append-only (06 §5.1) and in the chain of the worker (06 §5.3, <c>CorrectionProposed</c>, <c>CorrectionResponded</c>): what the base says of the chain
/// holds; no handler changes, erases or dissociates an event.
/// </remarks>
internal sealed class PunchCorrectionEventHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchCorrectionEvent");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchCorrectionEvents.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.LedgerSeq)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchCorrectionOperationOutcome</c>: the outcome of each operation of the port of the objection about a correction of the
/// worker (ADR-IMP-014 step 6.2), the correction created or the code that refused it, in the order they were decided.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28f-2a-3): append-only (06 §5.1) and, by its name, in <c>PunchCorrection*</c> of R-LAB (06 §8), so it follows the corrections:
/// the suppression of the titular does not apply (the law keeps the record), nor the dissociation by term (it holds only ids, a code of the catalogue and
/// the instants, no personal data in clear); no handler changes, erases or dissociates a row of it. Nothing here writes, so no legal hold is asked.
/// </remarks>
internal sealed class PunchCorrectionOperationOutcomeHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchCorrectionOperationOutcome");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.PunchCorrectionOperationOutcomes.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.DecidedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>time.PunchNote</c>: the notes about the punches and the corrections of the worker, in the order they were written, with the text
/// of those that are theirs or addressed to them and the text of the others withheld (<see cref="TimeTrackingAccess.Record(PunchNote)"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33i-1b-2): the note is <c>Suppressible</c> (06 §5.1): the application only inserts it, and only the retention role suppresses its
/// text and its salt, with the dissociation of the worker (06 §8, R-LAB), while its commitment stays in the chain. So the dissociation by term fails closed
/// until the privileged path (part 33g-1, PR #48), as the state of the sequence; the suppression of the titular does not apply, as for the rest of the
/// record (the note is part of the act it is about).
/// </remarks>
internal sealed class PunchNoteHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.PunchNote");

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
        var rows = await Context.PunchNotes.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}

/// <summary>
/// <c>RiskSignals</c> in <c>time.RiskSignal</c>: the risk signals of the punches of the worker (RN-143, D35), in the order they were recorded, each with the
/// category of its reason and the rest withheld (08 §4.6; <see cref="TimeTrackingAccess.Record(PunchRiskSignal)"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1b-2): a signal is a datum the system captured (06 §3.6.1: the system is its only actor), so rectifying it does not apply; the
/// worker annotates the punch instead (D30; <see cref="PersonalDataGround.CapturedTechnicalDatum"/>).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 33i-1b-2): 08 §4.10 has no row for the category (the ARCO matrix of Compliance only delivers it), and the table is append-only for
/// the application: only the retention role deletes a row (06 ENT-RiskSignal, <c>PurgeMode = 'Retention'</c>), while 08 §4.4 and 06 §8 dissociate it
/// after a year ("el hecho encadenado permanece"; the open question 64 of the note). So the suppression of the titular and the deletion or the
/// dissociation by term fail closed until the privileged path (part 33g-1, PR #48), and the block by term is of BLK-F2-001. Nothing is erased, so no legal
/// hold is asked.
/// </para>
/// </remarks>
internal sealed class RiskSignalHandler(TimeTrackingDbContext context) : TimeTrackingStoreHandler(context)
{
    /// <inheritdoc />
    public override DataCategory Category => DataCategory.RiskSignals;

    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("time.RiskSignal");

    /// <inheritdoc />
    public override PersonalDataRectification Rectification { get; } = PersonalDataRectification.NotApplicable(PersonalDataGround.CapturedTechnicalDatum);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: the suppression goes through the privileged path (part 33g-1).</exception>
    public override Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        throw PrivilegedPathPending(Store, RetentionMeasure.Delete);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure deletes or dissociates (part 33g-1) or blocks (BLK-F2-001).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure == RetentionMeasure.Block ? throw BlockByTermPending(Store) : throw PrivilegedPathPending(Store, context.Measure);
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.RiskSignals.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(TimeTrackingAccess.Record)];
    }
}
