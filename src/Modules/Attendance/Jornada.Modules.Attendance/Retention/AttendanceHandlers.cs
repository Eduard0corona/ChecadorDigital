using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Attendance.Retention;

/// <summary>
/// <c>TimeRecord</c> in <c>att.WorkdayRecord</c>: the calculated workdays of the worker (06 ENT-WorkdayRecord), a double shift included, in the order of
/// their key.
/// </summary>
internal sealed class WorkdayRecordHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.WorkdayRecord");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.WorkdayRecords.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.WorkdayDate)
            .ThenBy(static row => row.Ordinal)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}

/// <summary>
/// <c>TimeRecord</c> in <c>att.MissingPunch</c>: the missing punches of the worker (RN-025), open or resolved, with when they were escalated. The notice of
/// an escalation (<c>notif.MissingPunchEscalationNotice</c>) is a store of Notifications (part 33i-1d-2a).
/// </summary>
internal sealed class MissingPunchHandler(AttendanceDbContext context) : AttendanceStoreHandler(context)
{
    /// <inheritdoc />
    public override PersonalDataStore Store { get; } = PersonalDataStore.Table("att.MissingPunch");

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<PersonalDataRecord>> RecordsAsync(EmployeeId worker, CancellationToken cancellationToken)
    {
        var rows = await Context.MissingPunches.AsNoTracking()
            .Where(row => row.EmployeeId == worker)
            .OrderBy(static row => row.WorkdayDate)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(AttendanceAccess.Record)];
    }
}
