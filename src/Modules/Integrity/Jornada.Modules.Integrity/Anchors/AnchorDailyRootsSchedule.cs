using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// Registers <see cref="AnchorDailyRootsFanOut"/> as a recurring job of the worker when it starts (05 §9.2: <c>AnchorDailyRootsJob</c> at 00:10 UTC, queue
/// <c>critical</c>; BLK-F1-015 part 15d). Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class AnchorDailyRootsSchedule(IRecurringJobManager jobs, ILogger<AnchorDailyRootsSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "anchor-daily-roots";

    /// <summary>Every day at 00:10.</summary>
    public const string Cron = "10 0 * * *";

    /// <summary>The zone of <see cref="Cron"/>: the anchor is of the UTC day (05 §5.6).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<AnchorDailyRootsFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Critical);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts (the Hangfire server waits for it too), and the next start
            // registers the job again. A day missed meanwhile is anchored by the next run (AnchorDailyRootsJob catches up the days behind).
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1503, Level = LogLevel.Error, Message = "The recurring AnchorDailyRootsJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
