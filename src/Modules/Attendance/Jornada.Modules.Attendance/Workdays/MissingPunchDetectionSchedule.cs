using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Registers <see cref="MissingPunchDetectionFanOut"/> as a recurring job of the worker when it starts (05 §9.2: <c>MissingPunchDetectionJob</c> every
/// 5 min, queue <c>default</c>; BLK-F1-017 part 17d-2). Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MissingPunchDetectionSchedule(IRecurringJobManager jobs, ILogger<MissingPunchDetectionSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "missing-punch-detection";

    /// <summary>Every 5 minutes.</summary>
    public const string Cron = "*/5 * * * *";

    /// <summary>The zone of <see cref="Cron"/> (a cron of minutes is the same in every zone).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<MissingPunchDetectionFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Default);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts (the Hangfire server waits for it too), and the next start
            // registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1707, Level = LogLevel.Error, Message = "The recurring MissingPunchDetectionJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
