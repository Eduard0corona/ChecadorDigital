using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Wraps every registered health check so that free text and exception messages never leave it (SEC-047, PRV-002). The framework
/// logs <c>Health check {name} with status {status} completed ... with message '{description}'</c>, and for a check that THROWS
/// the description is the exception message, so a message with a connection string, an e-mail or a CURP would reach every log
/// sink as plain message text, past the exception redaction. The wrapper keeps the status and drops the description and the data of
/// the result; an exception thrown by a check is logged here, once, by type and call stack only.
/// </summary>
/// <remarks>
/// SUPUESTO: the description and data of a health check result are diagnostics for a person who can read the endpoint, and the
/// endpoints of this platform print only the status (<see cref="ServiceDefaultsExtensions.MapDefaultEndpoints"/>). A block that needs
/// to publish check details must do it through a channel with its own redaction, not through the framework's logs.
/// </remarks>
internal sealed partial class RedactingHealthCheck(IHealthCheck inner, ILogger logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var result = await inner.CheckHealthAsync(context, cancellationToken).ConfigureAwait(false);
            return new HealthCheckResult(result.Status, description: null, exception: RedactedException.From(result.Exception), data: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A cancelled run is not a failure of the check: let the health check service treat it as it always does.
            throw;
        }
        catch (Exception exception)
        {
            CheckThrew(logger, context.Registration.Name, RedactedException.From(exception)!);
            return new HealthCheckResult(context.Registration.FailureStatus);
        }
    }

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Health check {HealthCheckName} threw an unhandled exception")]
    private static partial void CheckThrew(ILogger logger, string healthCheckName, Exception exception);
}

/// <summary>Wraps the registrations after every block has added its own (post-configuration runs after all configuration).</summary>
internal sealed class RedactingHealthChecksSetup : IPostConfigureOptions<HealthCheckServiceOptions>
{
    public void PostConfigure(string? name, HealthCheckServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (var registration in options.Registrations)
        {
            var factory = registration.Factory;
            registration.Factory = services => new RedactingHealthCheck(
                factory(services),
                services.GetRequiredService<ILoggerFactory>().CreateLogger<RedactingHealthCheck>());
        }
    }
}
