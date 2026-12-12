using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Platform.Persistence;

/// <summary>The application locks of <c>plat</c>: two changes of the same rows that would each see no conflict wait for each other instead.</summary>
internal static class PlatformLocks
{
    /// <summary>How long a change waits for another one of the same rows (as the locks of the other modules).</summary>
    public const int TimeoutMilliseconds = 10_000;

    /// <summary>
    /// Takes, until the end of the transaction of the command, the exclusive lock named <paramref name="resource"/>. True with the lock held; false when
    /// the wait ran out, the call was cancelled or the session was the victim of a deadlock, so the command fails without touching anything.
    /// </summary>
    public static async Task<bool> AcquireAsync(PlatformDbContext context, string resource, CancellationToken cancellationToken)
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
