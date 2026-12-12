using System.Data;
using System.Globalization;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The limits of the exports in progress of a tenant (07 §1.7, policy <c>exports</c>: "≤ 3 en curso"), from the section <c>RateLimiting:Exports</c> of
/// the configuration, where the host also reads the requests an hour. In progress is waiting in the queue or being generated (<c>Queued</c>, <c>Running</c>).
/// </summary>
/// <remarks>
/// SUPUESTO: nobody knows when an export in progress ends, so the 429 asks to retry after <see cref="RetryAfterSeconds"/> (a minute by default).
/// </remarks>
internal sealed class ExportQueueLimits
{
    /// <summary>The section of the configuration (the same one where the host reads the requests an hour).</summary>
    public const string Section = "RateLimiting:Exports";

    /// <summary>How many exports of a tenant are in progress at most (07 §1.7: 3).</summary>
    public int InProgress { get; set; } = 3;

    /// <summary>The <c>Retry-After</c> of the 429 when the tenant has no room, in seconds.</summary>
    public int RetryAfterSeconds { get; set; } = 60;

    /// <summary>Whether the limits make sense: from 1 to 10,000 in progress, and from 1 second to an hour to retry.</summary>
    public bool IsValid => InProgress is >= 1 and <= 10_000 && RetryAfterSeconds is >= 1 and <= 3_600;
}

/// <summary>
/// The room of a tenant for one more export (BLK-F1-029 part 29e-3). Every request of an export takes the lock of its tenant before counting, until its
/// transaction ends, so two requests at the same time take turns and the second counts the first: the limit is never passed by a race.
/// </summary>
internal static class ExportQueue
{
    /// <summary>How long a request waits for another one of its tenant (10 s, as the other locks of the modules): longer means something is stuck.</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    private static readonly string Queued = nameof(ExportJobStatus.Queued);
    private static readonly string Running = nameof(ExportJobStatus.Running);

    /// <summary>The name of the lock of the exports in progress of a tenant.</summary>
    public static string Resource(TenantId tenant) => $"rep.ExportJob/{tenant.Value:N}/in-progress";

    /// <summary>
    /// Null when the tenant has room for one more export, with the lock of the tenant held until the transaction of the command ends; otherwise the 429
    /// <c>RateLimited</c> (also when the lock did not come in time, or the session was the victim of a deadlock).
    /// </summary>
    public static async Task<Error?> RefusalAsync(ReportingDbContext context, TenantId tenant, ExportQueueLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(limits);
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {Resource(tenant)}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not.
        if (result.Value is not int granted || granted < 0)
        {
            return Full();
        }

        var inProgress = await context.ExportJobs.CountAsync(job => job.Status == Queued || job.Status == Running, cancellationToken).ConfigureAwait(false);
        return inProgress >= limits.InProgress ? Full() : null;
    }

    /// <summary>
    /// The answer of an export request: the one of <paramref name="onSuccess"/>, or its Problem Details, with <c>Retry-After</c> when the tenant had no
    /// room (07 §1.7).
    /// </summary>
    public static IResult Answer<TValue>(Result<TValue> result, HttpContext http, ExportQueueLimits limits, Func<TValue, IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(limits);
        if (result.IsFailure && result.Error?.Type == ErrorType.RateLimited)
        {
            http.Response.Headers.RetryAfter = limits.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }

        return result.ToHttpResult(onSuccess);
    }

    private static Error Full() =>
        Error.RateLimited(
            ErrorCodes.RateLimited,
            "Tu organización ya tiene el máximo de exportaciones en curso: espera a que termine alguna o cancela una que siga en la cola.");
}
