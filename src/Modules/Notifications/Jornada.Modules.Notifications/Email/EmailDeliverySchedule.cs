using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// Registers <see cref="EmailDeliveryFanOut"/> as a recurring job of the worker when it starts, every minute in the queue <c>notifications</c>, while e-mail
/// is on (D58; BLK-F1-021 part 21f); with e-mail off it removes the job, if an earlier start registered it. Every instance does the same, which Hangfire
/// treats as the same job.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c>: every minute, so an e-mail leaves within the minute after its notification (RNF-021: "correo ≤ 5 min"). 05 §9.2 has no row for this job;
/// <c>Cambios a docs propuestos</c> of the note of BLK-F1-021 proposes one.
/// </remarks>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="options">The e-mail of this environment.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class EmailDeliverySchedule(IRecurringJobManager jobs, IOptions<EmailDeliveryOptions> options, ILogger<EmailDeliverySchedule> logger)
    : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "notification-email-delivery";

    /// <summary>Every minute.</summary>
    public const string Cron = "* * * * *";

    /// <summary>The zone of <see cref="Cron"/> (a cron of minutes is the same in every zone).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (options.Value.Enabled)
            {
                jobs.AddOrUpdateInZone<EmailDeliveryFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Notifications);
            }
            else
            {
                jobs.RemoveIfExists(RecurringJobId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OptionsValidationException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts (the Hangfire server waits for it too), and the next start
            // registers or removes the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 2108, Level = LogLevel.Error, Message = "The recurring job of the e-mail of the notifications could not be registered or removed ({ExceptionType}); the next start of the worker tries again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
