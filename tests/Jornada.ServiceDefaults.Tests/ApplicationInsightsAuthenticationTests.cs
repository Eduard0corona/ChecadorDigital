using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// In Azure, Application Insights accepts only Entra ID (local authentication disabled, BLK-F0-008): with
/// APPLICATIONINSIGHTS_AUTHENTICATION_STRING the exporter sends with the managed identity of the app, and a malformed value fails at
/// start-up instead of losing the telemetry without a trace.
/// </summary>
public sealed class ApplicationInsightsAuthenticationTests
{
    // Syntactically valid but unusable (reserved .invalid domain): enough to exercise the wiring, never sends data.
    private const string FakeConnectionString = "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://ingestion.invalid/";

    [Theory]
    [InlineData("Authorization=AAD")]
    [InlineData("authorization=aad")]
    [InlineData(" Authorization = AAD ; ")]
    [InlineData("Authorization=AAD;ClientId=11111111-1111-1111-1111-111111111111")]
    public void The_authentication_string_makes_the_exporter_send_with_the_managed_identity(string authentication)
    {
        var settings = new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = FakeConnectionString,
            [ServiceDefaultsExtensions.ApplicationInsightsAuthenticationKey] = authentication,
        };

        // Built but not started: the exporters stay idle and nothing is sent anywhere.
        using var app = TestApp.CreateBuilder(settings: settings).Build();

        app.Services.GetRequiredService<IOptions<AzureMonitorOptions>>().Value.Credential.ShouldBeOfType<ManagedIdentityCredential>();
    }

    [Fact]
    public void Without_the_authentication_string_the_connection_string_alone_is_used()
    {
        var settings = new Dictionary<string, string?> { ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = FakeConnectionString };

        using var app = TestApp.CreateBuilder(settings: settings).Build();

        app.Services.GetRequiredService<IOptions<AzureMonitorOptions>>().Value.Credential.ShouldBeNull();
    }

    [Theory]
    [InlineData("Authorization=Key")]
    [InlineData("ClientId=11111111-1111-1111-1111-111111111111")]
    [InlineData("Authorization=AAD;ClientId=")]
    [InlineData("Authorization=AAD;Secret=x")]
    [InlineData("Authorization=AAD;Authorization=AAD")]
    [InlineData("AAD")]
    public void A_malformed_authentication_string_fails_at_start_up(string authentication)
    {
        var settings = new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = FakeConnectionString,
            [ServiceDefaultsExtensions.ApplicationInsightsAuthenticationKey] = authentication,
        };

        var failure = Should.Throw<InvalidOperationException>(() => TestApp.CreateBuilder(settings: settings).Build());

        failure.Message.ShouldContain(ServiceDefaultsExtensions.ApplicationInsightsAuthenticationKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_authentication_string_means_no_credential(string? authentication) =>
        ServiceDefaultsExtensions.ManagedIdentityFrom(authentication).ShouldBeNull();
}
