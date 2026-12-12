using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Enrichment;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The only place of the tests that implements and registers a log enricher, which <c>BannedSymbols.txt</c> bans (RS0030, an error in every project, tests included): an enricher adds
/// a tag with any text to EVERY log record of the process, after the classification and redaction of parameters. The test below needs one to show what the ban keeps out.
/// </summary>
internal static class RawLogEnricher
{
    /// <summary>Registers an enricher that adds the planted e-mail, with a name of its own, to every log record.</summary>
    public static void AddMarkerEnricher(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

#pragma warning disable RS0030 // Registering an enricher that no module may register is the input of the test (see the summary of the class).
        builder.Services.AddLogEnricher<MarkerEnricher>();
#pragma warning restore RS0030
    }

#pragma warning disable RS0030 // Implementing the banned interface is the input of the test (see the summary of the class).
    private sealed class MarkerEnricher : ILogEnricher
    {
        public void Enrich(IEnrichmentTagCollector collector)
        {
            ArgumentNullException.ThrowIfNull(collector);

            collector.Add("employee.email", Marker.Email);
        }
    }
#pragma warning restore RS0030
}

/// <summary>PRV-002 / SEC-047, review of round 4 (V3-PRIV 4, "LogRecord attributes"): what the ban of the log enrichers keeps out.</summary>
public sealed class LogEnricherTests
{
    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ResidueALogEnricherPutsItsTextOnEveryLogRecordPastTheRedactionAndOnlyTheBanKeepsItOut()
    {
        // Characterization, on purpose: it pins what the pipeline cannot do. The classification and the redaction work on the PARAMETERS of a message; an enricher adds its own tags after
        // them to every record, and they reach the logging providers, the OpenTelemetry exporters, OTLP and Azure Monitor. The only control is that ILogEnricher, IStaticLogEnricher,
        // IEnrichmentTagCollector.Add and the AddLogEnricher registrations are banned (see BannedSymbolsWiringTests), which this test suppresses to show what a suppression costs. If it ever fails
        // because the text stopped reaching the sinks, the residue is gone: update the remarks of BannedSymbols.txt.
        var result = await SinkProbe.RunAsync(
            new ProbeOptions { AzureMonitor = true, Configure = RawLogEnricher.AddMarkerEnricher },
            app =>
            {
                SyntheticLog.At(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Jornada.Probe"), LogLevel.Warning, "a message with no data at all");
                return Task.CompletedTask;
            });

        result.ProviderLogs.ShouldContain(entry => entry.Category == "Jornada.Probe" && entry.FormattedMessage == "a message with no data at all", "control: the message was logged");
        result.ProviderLogs.Single(entry => entry.Category == "Jornada.Probe").AllText().ShouldContain(Marker.Email, "RESIDUE: the enricher put its text on the record");
        result.Sinks[SinkNames.ExportedLogs].ShouldContain(Marker.Email, Case.Insensitive, "RESIDUE: the OpenTelemetry exporter read it");
        result.Sinks[SinkNames.Otlp].ShouldContain(Marker.Email, Case.Insensitive, "RESIDUE: and the OTLP wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain(Marker.Email, Case.Insensitive, "RESIDUE: and the Azure Monitor wire");
    }
}
