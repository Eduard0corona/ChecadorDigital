using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Attendance.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>att.Timesheet</c>: the versions of the weekly summary shown to the worker (06 ENT-Timesheet; RN-169, D21), in any status, in the
/// order of their week and number, each with the document shown (BLK-F1-028 part 28c).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28c): a version is the evidence of what the worker was shown. Its hash is what the worker answers, and it enters their chain with
/// the answer (<c>TimesheetAcknowledged</c>, <c>body.contentSha256</c>; NRM-016), and the version keeps the head of the chain when it was generated. So, as
/// a correction of <c>time</c> (BLK-F1-033 part 33i-1b-2), its dissociation by term does not apply: the pseudonymous version stays with its hash, so that
/// the chain still proves what was shown and answered (08 §4.4, "se conserva el encabezado seudónimo con su hash"; <see cref="PersonalDataGround.SecurityAndIntegrity"/>,
/// the ground of the chain, open question 51 of BLK-F1-033).
/// </remarks>
internal sealed class TimesheetHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.Timesheet");

    /// <inheritdoc />
    protected override PersonalDataResult Dissociation => PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.Timesheets.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.WeekStart)
            .ThenBy(static row => row.Version)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>att.TimesheetAcknowledgement</c>: the answers to the versions of the weekly summary of the worker (06
/// ENT-TimesheetAcknowledgement; RN-188, D14): their own agreement or objection, and the <c>NoResponse</c> the system writes when the term ends, in the order
/// of their chain (BLK-F1-028 part 28c).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28c): an answer is a row of the chain of the worker (06 §5.1 <c>AppendOnly</c>; its entry <c>TimesheetAcknowledged</c> has its
/// <c>LedgerSeq</c>), as the annotations and the changes of status of <c>time</c> (BLK-F1-033 part 33i-1b-1): its dissociation by term does not apply,
/// because the pseudonymous header stays with its hash, so that the chain can still be verified (08 §4.4; <see cref="PersonalDataGround.SecurityAndIntegrity"/>).
/// </remarks>
internal sealed class TimesheetAcknowledgementHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.TimesheetAcknowledgement");

    /// <inheritdoc />
    protected override PersonalDataResult Dissociation => PersonalDataResult.NotApplicable(PersonalDataGround.SecurityAndIntegrity);

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.TimesheetAcknowledgements.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.LedgerSeq)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>att.TimesheetObjectionCase</c>: the cases for HR that the objections of the worker opened (06 ENT-TimesheetObjectionCase; D29),
/// open, taken or resolved, in the order of their week (BLK-F1-028 part 28c).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28c): a case is not a row of the chain, and it holds only ids, dates and codes (no free text, which 06 §1.3 keeps in a note), so the
/// dissociation by term keeps its pseudonymous row and touches nothing, as the projections of <c>att</c> (06 §8, R-LAB). Who of HR took it is another person
/// (<see cref="DataCategory.Audit"/>): the access withholds it and says so (<see cref="AttendanceAccess"/>).
/// </remarks>
internal sealed class TimesheetObjectionCaseHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.TimesheetObjectionCase");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.ObjectionCases.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.WeekStart)
            .ThenBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>att.TimesheetObjectionCaseOperation</c>: the corrections asked through the port for the cases of the objections of the worker
/// (06 ENT-TimesheetObjectionCaseOperation; ADR-IMP-014 step 6), in any status, in the order they were created (BLK-F1-028 part 28f-2a-2), with the
/// reason by the id of its note (<see cref="AttendanceAccess.Record(TimesheetObjectionCaseOperationRecord)"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28f-2a-2): as the case it belongs to (06 §8 R-LAB, <c>Timesheet*</c>), an operation is not a row of the chain and holds ids,
/// dates, codes and the proposal without free text (its reason is a note of <c>att.AttendanceNote</c>, suppressed with it), so the dissociation by term
/// keeps its pseudonymous row and touches nothing, the suppression does not apply (part of the record) and nothing is erased, so no legal hold is asked.
/// </remarks>
internal sealed class TimesheetObjectionCaseOperationHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.TimesheetObjectionCaseOperation");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.ObjectionCaseOperations.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>att.TimesheetObjectionCaseLink</c>: the links of the cases of the objections of the worker with their earlier cases and their
/// corrections, and the reviews for HR (06 ENT-TimesheetObjectionCaseLink; ADR-IMP-014 point 7), in the order they were recorded (BLK-F1-028 part 28f-2a-2).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28f-2a-2): append-only (06 §5.1) and with no free text (ids, a date and codes of closed catalogues), R-LAB as the case (06 §8,
/// <c>Timesheet*</c>): the dissociation by term keeps its pseudonymous row and touches nothing, the suppression does not apply and nothing is erased.
/// </remarks>
internal sealed class TimesheetObjectionCaseLinkHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.TimesheetObjectionCaseLink");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.ObjectionCaseLinks.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}
