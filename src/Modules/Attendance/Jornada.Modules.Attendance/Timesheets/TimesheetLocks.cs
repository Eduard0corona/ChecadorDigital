using System.Data;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// The application lock of the summary of one worker and week (BLK-F1-028 parts 28d-1 and 28d-2): whoever writes a version of the week or its status takes
/// it first, inside the transaction of the command, so the issuing of a new version, the end of a term and (from part 28e) an answer of the worker take
/// turns instead of meeting on the unique keys or on the <c>RowVersion</c>.
/// </summary>
internal static class TimesheetLocks
{
    /// <summary>
    /// The resource of the week: the SHA-256 of the tenant, the worker and the week, so the resource, which SQL Server can report in its own diagnostics,
    /// never names the worker.
    /// </summary>
    public static string Week(TenantId tenant, EmployeeId employee, LocalDate weekStart) =>
        "att.Timesheet/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant.Value:N}/{employee.Value:N}/{weekStart:yyyy-MM-dd}")));

    /// <summary>
    /// Takes the lock, exclusive and owned by the transaction, until it ends (10 s at most); false when the wait ran out, was cancelled or chose this one as a
    /// deadlock victim.
    /// </summary>
    public static async Task<bool> AcquireAsync(AttendanceDbContext context, string resource, CancellationToken cancellationToken)
    {
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
            cancellationToken).ConfigureAwait(false);
        return result.Value is int granted && granted >= 0;
    }
}
