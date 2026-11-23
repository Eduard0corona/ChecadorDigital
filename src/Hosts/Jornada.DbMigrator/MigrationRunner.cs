using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.DbMigrator;

/// <summary>
/// Placeholder for the database migration run: logs that there is nothing to migrate yet and stops the host, so the process
/// ends by itself (the pipeline, and whoever runs it locally before the other hosts, wait for it).
/// </summary>
internal sealed partial class MigrationRunner(IHostApplicationLifetime lifetime, ILogger<MigrationRunner> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        LogNoMigrations(logger);
        lifetime.StopApplication();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Sin migraciones todavía (BLK-F0-004).")]
    private static partial void LogNoMigrations(ILogger logger);
}
