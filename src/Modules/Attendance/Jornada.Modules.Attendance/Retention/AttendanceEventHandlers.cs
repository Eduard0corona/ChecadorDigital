using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Attendance.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>att.AttendanceEvent</c>: the transitions of the subjects of <c>att</c> about the worker (06 ENT-AttendanceEvent; 03 §10), today
/// the cases of their objections taken and closed by HR (BLK-F1-028 part 28f-1b-1), in the order they were recorded, without who of HR acted
/// (<see cref="AttendanceAccess.Record(AttendanceEventRecord)"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28f-1b-1): an event is append-only (06 §5.1; <c>DENY UPDATE, DELETE</c> and its trigger), is not a row of the chain, and its
/// personal data are ids, statuses and codes, with no free text (its explanation is a note of <c>att.AttendanceNote</c>), as the events of the requests
/// (<c>req.RequestEvent</c>, BLK-F1-033 part 33i-1e-4). So, as the case it is about, the dissociation by term keeps its pseudonymous row and touches nothing
/// (06 §8, R-LAB), the suppression does not apply (it is part of the record, LFT art. 804) and nothing is erased, so no legal hold is asked (D28).
/// </remarks>
internal sealed class AttendanceEventHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.AttendanceEvent");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.AttendanceEvents.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>att.AttendanceNote</c>: the notes about the subjects of <c>att</c> of the worker (06 ENT-AttendanceNote), today the explanation
/// of HR when it closes a case of their objection as <c>NoChangeNeeded</c> (BLK-F1-028 part 28f-1b-1, <c>PA-028-15</c>, <c>PA-028-19</c>), in the order
/// they were written, with their text and never their salt nor who wrote them (<see cref="AttendanceAccess.Record(AttendanceNoteRecord)"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 28f-1b-1): the note is <c>Suppressible</c> (06 §5.1, "como <c>time.PunchNote</c>"): the application only inserts it, and only the
/// retention role suppresses its text and its salt, with the dissociation of the worker (06 §8, R-LAB), while its commitment and the event that points to it
/// stay (<c>PA-028-15</c>: "se preserva la transición aunque proceda suprimir el texto"). So, as <c>time.PunchNote</c> (BLK-F1-033 part 33i-1b-2), the
/// dissociation by term fails closed until the privileged path (part 33g-1, PR #48), which asks <c>IsHeld()</c> before erasing (D28); the suppression of the
/// titular does not apply, as for the rest of the record (the note is part of the act it explains, LFT art. 804); the block by term is of BLK-F2-001 and
/// R-LAB never deletes the row. Nothing is erased here, so no legal hold is asked.
/// </remarks>
internal sealed class AttendanceNoteHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.AttendanceNote");

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The measure dissociates (part 33g-1), blocks (BLK-F2-001) or deletes (R-LAB never deletes).</exception>
    public override Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Measure switch
        {
            RetentionMeasure.Dissociate => throw new InvalidOperationException(
                $"The measure {context.Measure} on {Store} goes through the signed procedures of retention (part 33g-1, PR #48); the application does not run it."),
            RetentionMeasure.Block => throw BlockByTermPending(Store),
            _ => throw NeverDeleted(Store, context.Measure),
        };
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.AttendanceNotes.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}
