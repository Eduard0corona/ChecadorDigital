using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// Registers <see cref="PlatformAnchorJob"/> as a recurring job of the worker when it starts (05 §5.6, "raíz de plataforma"; BLK-F1-031 part 31g-2): every
/// day at 00:40 UTC, queue <c>critical</c> (integrity, 05 §9.2). Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 05 §9.2 does not list the job; the hour is the one of the plan of BLK-F1-031 (§2, 31g-2). It is 30 minutes after
/// <see cref="AnchorDailyRootsSchedule"/> (00:10), whose fan-out enqueues the anchor of every tenant in the same queue, so the anchors of yesterday are
/// normally in WORM when it runs, and 20 minutes before <see cref="VerifyIntegritySchedule"/> (01:00), which only reads. A tenant whose anchor is later
/// (its job retried, or the worker was down at 00:10) stays out of that day of the platform (question 20 of the note of BLK-F1-031).
/// </remarks>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class PlatformAnchorSchedule(IRecurringJobManager jobs, ILogger<PlatformAnchorSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "platform-anchor";

    /// <summary>Every day at 00:40.</summary>
    public const string Cron = "40 0 * * *";

    /// <summary>The zone of <see cref="Cron"/>: the root is of the UTC day of the anchors (05 §5.6).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<PlatformAnchorJob>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Critical);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // As AnchorDailyRootsSchedule: the worker still starts and the next start registers the job again. A day missed meanwhile is written by the next
            // run (PlatformAnchorJob catches up the days behind).
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1525, Level = LogLevel.Error, Message = "The recurring PlatformAnchorJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
