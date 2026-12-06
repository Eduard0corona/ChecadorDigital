using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// Registers <see cref="DailyFactReconciliationFanOut"/> as a recurring job of the worker when it starts (BLK-F1-017 part 17f-3): every hour, on the hour
/// in UTC, so that it finds the 02:00 of each tenant in its zone (04 §2.7 step 6). Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class DailyFactReconciliationSchedule(IRecurringJobManager jobs, ILogger<DailyFactReconciliationSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "daily-fact-reconciliation";

    /// <summary>Every hour, on the hour.</summary>
    public const string Cron = "0 * * * *";

    /// <summary>The zone of <see cref="Cron"/>.</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<DailyFactReconciliationFanOut>(
                RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Recalc);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts, and the next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1709, Level = LogLevel.Error, Message = "The recurring DailyFactReconciliationJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
