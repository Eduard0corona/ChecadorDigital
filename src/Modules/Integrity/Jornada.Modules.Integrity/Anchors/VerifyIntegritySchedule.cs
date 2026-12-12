using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// Registers <see cref="VerifyIntegrityFanOut"/> as a recurring job of the worker when it starts (05 §9.2: <c>VerifyIntegrityJob</c> at 01:00 UTC, queue
/// <c>critical</c>; BLK-F1-015 part 15e), 50 minutes after <see cref="AnchorDailyRootsSchedule"/>, so that it normally finds yesterday anchored. Every
/// instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class VerifyIntegritySchedule(IRecurringJobManager jobs, ILogger<VerifyIntegritySchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "verify-integrity";

    /// <summary>Every day at 01:00.</summary>
    public const string Cron = "0 1 * * *";

    /// <summary>The zone of <see cref="Cron"/>: the anchors are of the UTC day (05 §5.6).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<VerifyIntegrityFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Critical);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // As AnchorDailyRootsSchedule: the worker still starts and the next start registers the job again. A day not verified meanwhile stays Pending
            // and the next run verifies it (VerifyIntegrityJob takes every Pending day).
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1513, Level = LogLevel.Error, Message = "The recurring VerifyIntegrityJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
