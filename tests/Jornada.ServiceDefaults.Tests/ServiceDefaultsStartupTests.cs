using System.Text.RegularExpressions;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Jornada.SharedKernel.Privacy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Compliance.Redaction;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>Start-up behavior of <c>AddServiceDefaults</c>: optional exporters and fail-closed pseudonymization key (PRV-002).</summary>
public sealed partial class ServiceDefaultsStartupTests
{
    // Syntactically valid but unusable connection string (reserved .invalid domain): enough to exercise the wiring, never sends data.
    private const string FakeConnectionString = "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://ingestion.invalid/";

    [Fact]
    public async Task AddServiceDefaults_starts_without_an_application_insights_connection_string()
    {
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder());

        app.Services.GetRequiredService<IOptions<AzureMonitorOptions>>().Value.ConnectionString.ShouldBeNull();
    }

    [Fact]
    public void AddServiceDefaults_registers_azure_monitor_when_the_connection_string_exists()
    {
        var settings = new Dictionary<string, string?> { ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = FakeConnectionString };

        // Built but not started: the exporters stay idle and nothing is sent anywhere.
        using var app = TestApp.CreateBuilder(settings: settings).Build();

        app.Services.GetRequiredService<IOptions<AzureMonitorOptions>>().Value.ConnectionString.ShouldBe(FakeConnectionString);
    }

    [Fact]
    public async Task AddServiceDefaults_starts_with_an_otlp_endpoint_configured()
    {
        var settings = new Dictionary<string, string?> { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:1" };

        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(settings: settings));

        app.Services.GetService<Microsoft.Extensions.Logging.ILoggerFactory>().ShouldNotBeNull();
    }

    [Theory]
    [InlineData(null, "Jornada.ServiceDefaults.Tests")]
    [InlineData("jornada-api", "jornada-api")]
    public void Service_name_defaults_to_the_application_name_and_honors_otel_service_name(string? configured, string expected)
    {
        var settings = new Dictionary<string, string?> { ["OTEL_SERVICE_NAME"] = configured };
        using var app = TestApp.CreateBuilder(settings: settings).Build();

        var resource = app.Services.GetRequiredService<TracerProvider>().GetResource();

        resource.Attributes.ShouldContain(attribute => attribute.Key == "service.name" && (string?)attribute.Value == expected);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Missing_pseudonymization_key_fails_closed_outside_development_and_test(string environment)
    {
        // An unset ASPNETCORE_ENVIRONMENT is Production for ASP.NET Core, so "forgot to configure it" falls here too.
        var builder = TestApp.CreateBuilder(environment);

        // The logging factory resolves the redactors while the host is being built: nothing can log before the key is valid.
        var failure = Should.Throw<OptionsValidationException>(() => builder.Build());

        failure.Message.ShouldContain($"{PseudonymizationOptions.SectionName}:Key");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Test")]
    [InlineData("Testing")]
    public async Task Missing_pseudonymization_key_is_allowed_in_development_and_test(string environment)
    {
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(environment));

        app.Services.GetRequiredService<IRedactorProvider>().GetRedactor(JornadaTaxonomy.PseudonymizedId).Redact("worker-id").ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Key_without_key_id_fails_closed()
    {
        var settings = new Dictionary<string, string?> { [$"{PseudonymizationOptions.SectionName}:Key"] = TestApp.NewKey() };
        var builder = TestApp.CreateBuilder("Production", settings);

        Should.Throw<OptionsValidationException>(() => builder.Build()).Message.ShouldContain("KeyId");
    }

    [Theory]
    [InlineData("this is not base64 !!!")]
    [InlineData("c2hvcnQ=")] // "short": valid base-64 but far below 32 bytes
    public void Malformed_or_short_key_fails_closed_without_echoing_the_value(string badKey)
    {
        var builder = TestApp.CreateBuilder("Production", TestApp.KeySettings(badKey, keyId: 1));

        var failure = Should.Throw<OptionsValidationException>(() => builder.Build());

        failure.Message.ShouldNotContain(badKey);
        failure.Failures.ShouldAllBe(message => !message.Contains(badKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ephemeral_key_is_announced_once_without_printing_it()
    {
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder("Development", capture: capture));

        capture.Flush(app.Services);
        var key = app.Services.GetRequiredService<IOptions<PseudonymizationOptions>>().Value.Key!;
        var notices = capture.Provider.Entries.Where(entry => entry.EventId.Id == 1 && entry.Level == LogLevel.Warning).ToList();

        notices.Count.ShouldBe(1);
        capture.AllLogs
            .SelectMany(entry => entry.AllText())
            .ShouldAllBe(text => !text.Contains(key, StringComparison.Ordinal));
        Base64Run().IsMatch(notices[0].FormattedMessage).ShouldBeFalse("the notice must not carry any key-like text");
    }

    [Fact]
    public async Task Configured_key_is_not_reported_as_ephemeral()
    {
        var capture = new TelemetryCapture();
        var settings = TestApp.KeySettings(TestApp.NewKey(), keyId: 3);
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder("Development", settings, capture));

        capture.Provider.Entries.ShouldNotContain(entry => entry.EventId.Id == 1 && entry.Level == LogLevel.Warning);
    }

    [Fact]
    public void AddServiceDefaults_works_on_a_generic_host_without_web_server()
    {
        // Worker and DbMigrator are not web hosts: the defaults must apply to any IHostApplicationBuilder.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(TestApp.KeySettings(TestApp.NewKey(), keyId: 1));
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = string.Empty });

        builder.AddServiceDefaults();
        using var host = builder.Build();

        host.Services.GetRequiredService<IRedactorProvider>().GetRedactor(JornadaTaxonomy.PersonalData).ShouldBeOfType<ErasingRedactor>();
    }

    [GeneratedRegex("[A-Za-z0-9+/]{32,}={0,2}")]
    private static partial Regex Base64Run();
}
