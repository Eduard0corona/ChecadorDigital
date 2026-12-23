using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>Registers <see cref="IssueTimesheetsFanOut"/> as a recurring job of the worker when it starts, every hour (BLK-F1-028 part 28d-1).</summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class IssueTimesheetsSchedule(IRecurringJobManager jobs, ILogger<IssueTimesheetsSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "issue-timesheets";

    /// <summary>At the start of every hour: the closes of the zones of Mexico and the waits are whole hours.</summary>
    public const string Cron = "0 * * * *";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<IssueTimesheetsFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, "Etc/UTC", JornadaQueues.Default);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // As MissingPunchDetectionSchedule: the worker still starts, and its next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 2803, Level = LogLevel.Error, Message = "The recurring IssueTimesheetsJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
