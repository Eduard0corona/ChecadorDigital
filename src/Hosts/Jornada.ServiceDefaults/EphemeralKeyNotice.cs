using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Warns once at host start that the pseudonymization key was generated in memory (Development/Test). The key itself is
/// never printed, and values hashed with it are meaningless after a restart.
/// </summary>
internal sealed partial class EphemeralKeyNotice(IOptions<PseudonymizationOptions> options, ILogger<EphemeralKeyNotice> logger)
    : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.IsEphemeral)
        {
            LogEphemeralKey(logger, PseudonymizationOptions.SectionName);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "{ConfigurationSection} has no key: using an ephemeral in-memory key. Pseudonyms will not match across restarts. This is only allowed in Development/Test.")]
    private static partial void LogEphemeralKey(ILogger logger, string configurationSection);
}
