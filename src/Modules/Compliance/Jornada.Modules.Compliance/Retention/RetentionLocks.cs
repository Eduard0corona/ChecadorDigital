using System.Data;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// The application lock of the legal holds of a tenant (<c>sp_getapplock</c>, exclusive, owned by the transaction of the command; BLK-F1-033 §2 item 3 and
/// §4 <c>SUPUESTO</c> 7): every operation of the pipeline takes it before it reads a hold, and keeps it until its suppression, its purge log and its audit
/// entry commit; placing and releasing a hold (part 33d) take the same one. So no hold is placed or released between <c>IsHeld()</c> and the deletion it
/// allowed, and two operations of one tenant never run at once.
/// </summary>
internal static class RetentionLocks
{
    /// <summary>How long an operation waits for another one of its tenant (as the locks of the other modules).</summary>
    public const int TimeoutMilliseconds = 10_000;

    /// <summary>The answer when the lock is not granted in time (409 <c>RetentionBusy</c>): nothing was touched.</summary>
    public static Error Busy() =>
        Error.Conflict(
            PersonalDataPipeline.RetentionBusy,
            "Otra operación de retención o de retención legal de esta organización está en curso: intenta de nuevo en unos momentos.");

    /// <summary>The name of the lock of the tenant: the same for the pipeline and for the placement and release of a hold.</summary>
    /// <param name="tenant">The tenant.</param>
    public static string Resource(TenantId tenant) => $"compl.LegalHold/{tenant.Value:N}";

    /// <summary>
    /// Takes the lock of <paramref name="tenant"/> until the transaction of the command ends. True with the lock held; false when the wait ran out, the call
    /// was cancelled or the session was the victim of a deadlock, so the operation ends without touching anything.
    /// </summary>
    public static async Task<bool> AcquireAsync(ComplianceDbContext context, TenantId tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {Resource(tenant)}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {TimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not.
        return result.Value is int granted && granted >= 0;
    }
}
