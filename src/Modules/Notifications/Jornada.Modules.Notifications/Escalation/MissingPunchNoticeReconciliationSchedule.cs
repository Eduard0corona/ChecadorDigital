using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>
/// Registers, when the worker starts, the hourly reconciliation of the notices of escalated missing punches (05 §9.2
/// <c>MissingPunchNoticeReconciliationJob</c>; RN-025, D59; BLK-F1-021 part 21g-2) while its switch is on, and triggers it once right then; with the
/// switch off it removes the job, so turning it off stops the runs at the next start of the worker.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> ("lo antes posible después del despliegue"): the run at the start of the worker is that moment. The first run of each tenant fixes its
/// cutoff and starts the initial part; a later start triggers one more run, which goes on from the checkpoints and never moves the cutoff.
/// </remarks>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="options">The switch.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MissingPunchNoticeReconciliationSchedule(
    IRecurringJobManager jobs, IOptions<MissingPunchReconciliationOptions> options, ILogger<MissingPunchNoticeReconciliationSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "missing-punch-notice-reconciliation";

    /// <summary>Every hour, at minute 0 (05 §9.2: "cada hora").</summary>
    public const string Cron = "0 * * * *";

    /// <summary>The zone of the schedule: UTC, the reconciliation follows no local day.</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (options.Value.Enabled)
            {
                jobs.AddOrUpdateInZone<MissingPunchNoticeReconciliationFanOut>(
                    RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Notifications);
                jobs.Trigger(RecurringJobId);
            }
            else
            {
                jobs.RemoveIfExists(RecurringJobId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OptionsValidationException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts, and the next start registers or removes the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 2120, Level = LogLevel.Error,
        Message = "The recurring job of the reconciliation of the escalated notices could not be registered or removed ({ExceptionType}); the next start of the worker tries again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
