using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Platform.Geography;

/// <summary>
/// Registers <see cref="MunicipalitiesJob"/> as a recurring job of the worker when it starts (monthly; queue <c>maintenance</c>, 05 §9.2), and runs it at
/// once when the base is still empty (the first deployment, or the first start after operation publishes the file), so the reference does not wait up to
/// a month. Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="connectionString">The connection of the worker.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MunicipalitiesSchedule(IRecurringJobManager jobs, SqlConnectionStringSource connectionString, ILogger<MunicipalitiesSchedule> logger)
    : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "municipalities";

    /// <summary>The 4th of each month at 04:17 in <see cref="TimeZone"/>: out of the hours of the punches, and a day after the networks of anonymizers.</summary>
    public const string Cron = "17 4 4 * *";

    /// <summary>The zone of <see cref="Cron"/>.</summary>
    public const string TimeZone = "America/Mexico_City";

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<MunicipalitiesJob>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Maintenance);
            if (await MunicipalityLoadReader.IsEmptyAsync(connectionString.Get(), cancellationToken).ConfigureAwait(false))
            {
                jobs.Trigger(RecurringJobId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // When SQL does not answer, the worker still starts (the Hangfire server waits for it too), and the next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 4344, Level = LogLevel.Error, Message = "The monthly MunicipalitiesJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
