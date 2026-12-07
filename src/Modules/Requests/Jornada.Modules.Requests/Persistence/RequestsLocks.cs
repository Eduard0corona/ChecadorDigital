using System.Data;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// The application locks of <c>req</c> (<c>sp_getapplock</c>, exclusive, owned by the transaction of the delivery): they are released when it commits or
/// rolls back. The command that opens the step of a subject and the one that cancels it take turns on the subject, so a cancellation never runs while
/// the opening of the same subject has not committed yet (BLK-F1-019 part 19h-3a; a MINOR of the review of part 19h-2).
/// </summary>
internal static class RequestsLocks
{
    /// <summary>How long a delivery waits for the other one of its subject (10 s): longer means something is stuck, and the outbox retries it.</summary>
    public const int TimeoutMilliseconds = 10_000;

    /// <summary>The lock of the steps of one subject of the port (ADR-020: one subject type and identifier in the tenant).</summary>
    public static string Subject(TenantId tenant, string subjectType, Guid subjectId) => $"req.ApprovalStep/{tenant.Value:N}/{subjectType}/{subjectId:N}";

    /// <summary>
    /// Takes <paramref name="resource"/> until the transaction ends; false when the wait ran out, was cancelled or chose this one as a deadlock victim.
    /// </summary>
    public static async Task<bool> AcquireAsync(RequestsDbContext context, string resource, CancellationToken cancellationToken)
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
