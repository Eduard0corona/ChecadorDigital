using Jornada.Api.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Jornada.Api.Tests;

/// <summary>
/// The validation the host runs when it starts (<c>ValidateOnStart</c>), on the registrations of the API and a configuration of the test, without starting
/// a host. The generic host calls <see cref="IStartupValidator.Validate"/> in its <c>StartAsync</c>, before any request, so a limit it refuses here stops
/// the real host.
/// </summary>
/// <remarks>
/// Starting a <c>WebApplicationFactory</c> whose host fails its validation is not deterministic: <c>DeferredHost.StartAsync</c> can read the services of a
/// host the failure already disposed and throw <see cref="ObjectDisposedException"/> instead of the <see cref="OptionsValidationException"/> (seen in CI on
/// <c>RateLimitingTests.A_wrong_limit_of_the_exports_stops_the_host</c>). That the host reads these sections is checked on the real host by the tests that
/// read its options.
/// </remarks>
internal static class StartupValidation
{
    /// <summary>Validates the limits of <see cref="RateLimitingSetup.AddJornadaRateLimiting"/> with <paramref name="settings"/> as the host does at its start.</summary>
    /// <param name="settings">The configuration, as keys and values.</param>
    /// <exception cref="OptionsValidationException">A limit the host refuses.</exception>
    public static void OfRateLimiting(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(static setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        services.AddJornadaRateLimiting();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IStartupValidator>().Validate();
    }
}
