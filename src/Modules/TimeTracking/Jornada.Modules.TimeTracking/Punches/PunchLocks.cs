using System.Data;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The application locks of the punch path (<c>sp_getapplock</c>, exclusive, owned by the transaction of the command): they are released when it commits
/// or rolls back. Two requests with the same <c>clientPunchId</c> take turns on its key, so the second one finds the first one committed and answers it
/// (RN-023) instead of chaining a second entry; two punches of one worker take turns on the worker, so each one reads the state the previous one left
/// (RN-022). The key is always taken before the worker, and the head of the chain after both (05 §5.5), so two punches never wait for each other in a cycle.
/// </summary>
internal static class PunchLocks
{
    /// <summary>How long a punch waits for the one before it (10 s): longer means something is stuck, and the client retries the same envelope.</summary>
    public const int TimeoutMilliseconds = 10_000;

    /// <summary>The lock of a key of idempotency (RN-023: unique per tenant).</summary>
    public static string Key(TenantId tenant, Guid clientPunchId) => $"time.Punch/{tenant.Value:N}/key/{clientPunchId:N}";

    /// <summary>The lock of the sequence of a worker (<c>EmployeePunchState</c>).</summary>
    public static string Worker(TenantId tenant, EmployeeId employee) => $"time.Punch/{tenant.Value:N}/employee/{employee.Value:N}";

    /// <summary>Takes <paramref name="resource"/> until the transaction ends; false when the wait ran out, was cancelled or chose this one as a deadlock victim.</summary>
    public static async Task<bool> AcquireAsync(TimeTrackingDbContext context, string resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {TimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not.
        return result.Value is int granted && granted >= 0;
    }
}
