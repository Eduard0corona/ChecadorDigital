using Hangfire;
using Jornada.Infrastructure.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Infrastructure.TimeZones;

/// <summary>
/// Registers <see cref="TzdbUpdateJob"/> as a recurring job of the worker when it starts (05 §9.2: weekly, queue <c>maintenance</c>), after the host chose its tzdb
/// (registering a job in a zone reads it). Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class TzdbUpdateSchedule(IRecurringJobManager jobs, ILogger<TzdbUpdateSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "tzdb-update";

    /// <summary>Mondays at 04:17 in <see cref="TimeZone"/>: out of the hours of the punches, and four days at most after a version of IANA (RNF-010: seven).</summary>
    public const string Cron = "17 4 * * 1";

    /// <summary>The zone of <see cref="Cron"/>.</summary>
    public const string TimeZone = "America/Mexico_City";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<TzdbUpdateJob>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Maintenance);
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

    [LoggerMessage(EventId = 4321, Level = LogLevel.Error, Message = "The weekly TzdbUpdateJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
