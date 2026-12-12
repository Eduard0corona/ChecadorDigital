using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// TST-076, base part (SEC-047, PRV-002): a punch is processed through the REAL pipeline of <c>AddServiceDefaults</c> and
/// neither the logs nor the structured state show coordinates, tokens, CURP, emails, IP or selfie references; the employee id
/// appears only as a keyed HMAC.
/// </summary>
public sealed partial class LogRedactionTests
{
    private const string PunchCategory = "Jornada.Tests.Punch";

    // Fake data only. The coordinates are a public landmark; the rest is clearly synthetic.
    private const double Latitude = 19.432608;
    private const double Longitude = -99.133209;
    private const string Token = "Bearer eyJhbGciOiJub25lIn0.eyJzdWIiOiJ0ZXN0In0.fake-signature-not-a-real-token";
    private const string Curp = "TEST800101HDFABC09";
    private const string Email = "worker.test@example.com";
    private const string ClientIp = "203.0.113.42"; // TEST-NET-3, reserved for documentation
    private const string SelfieSha256 = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
    private const string SelfieBlobPath = "tenants/0190aaaa-fake/selfies/2026/11/15/fake-selfie-evidence.jpg";
    private const int KeyId = 7;

    /// <summary>Texts that must never appear in any log output, with the variants a formatter could produce.</summary>
    private static string[] ForbiddenTexts(Guid employeeId) =>
    [
        "19.432608", "19,432608", "19.4326", "19,4326",
        "99.133209", "99,133209", "99.1332", "99,1332",
        "eyJhbGciOi", "fake-signature", "Bearer ",
        Curp,
        Email, "worker.test",
        ClientIp,
        SelfieSha256, "fake-selfie-evidence", "selfies/",
        employeeId.ToString("D"), employeeId.ToString("N"), employeeId.ToString("D").ToUpperInvariant(),
    ];

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_LogsDoNotContainPersonalData()
    {
        var capture = new TelemetryCapture();
        var employeeId = Guid.NewGuid();
        await using var app = await TestApp.StartAsync(
            TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(PunchCategory);

        // Processing of one punch: the log statement carries everything a careless implementation would leak.
        PunchLog.PunchProcessed(logger, "mobile", employeeId, Latitude, Longitude, Token, Curp, Email, ClientIp, SelfieSha256, SelfieBlobPath);
        capture.Flush(app.Services);

        var forbidden = ForbiddenTexts(employeeId);
        foreach (var (sink, entries) in new[] { ("ILoggerProvider", capture.Provider.Entries), ("OpenTelemetry exporter", [.. capture.ExportedLogs]) })
        {
            var punch = entries.Where(entry => entry.Category == PunchCategory).ToList();
            punch.Count.ShouldBe(1, $"{sink} must have received the punch log");

            // Formatted text AND structured key/value pairs, of every entry of the host (not only the punch one).
            foreach (var text in entries.SelectMany(entry => entry.AllText()))
            {
                foreach (var secret in forbidden)
                {
                    text.ShouldNotContain(secret, Case.Insensitive, $"{sink} leaked '{secret}'");
                }
            }

            // The pipeline is not erasing everything: unclassified data stays, and the id appears as an HMAC.
            var entry = punch[0];
            entry.FormattedMessage.ShouldContain("channel=mobile");
            entry.Value("Channel").ShouldBe("mobile");
            var pseudonym = entry.Value("EmployeeId");
            pseudonym.ShouldNotBeNull();
            pseudonym.ShouldNotBe(employeeId.ToString());
            PseudonymFormat().IsMatch(pseudonym).ShouldBeTrue($"'{pseudonym}' should be '{KeyId}:<base64 HMAC>'");
            entry.FormattedMessage.ShouldContain($"employee={pseudonym}");

            // Every classified value is present in the structure but erased.
            foreach (var erased in new[] { "Latitude", "Longitude", "AuthorizationHeader", "Curp", "Email", "ClientIp", "SelfieSha256", "SelfieBlobPath" })
            {
                entry.Value(erased).ShouldBe(string.Empty, $"{sink}: {erased}");
            }
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_TheRealWiresOfOtlpAndAzureMonitorAndTheConsoleCarryThePunchWithoutPersonalData()
    {
        // The tests above read two in-memory doubles (a logging provider and an OpenTelemetry exporter). This one runs the same statements through the
        // REAL exporters, pointed at loopback endpoints, and the real console: what reaches a wire is what an operator of the telemetry would read.
        var employeeId = Guid.NewGuid();
        var summary = new PunchSummary
        {
            Channel = "kiosk",
            EmployeeId = employeeId,
            Latitude = Latitude,
            Longitude = Longitude,
            AuthorizationHeader = Token,
            Curp = Curp,
            Email = Email,
            ClientIp = ClientIp,
            SelfieSha256 = SelfieSha256,
            SelfieBlobPath = SelfieBlobPath,
        };

        var result = await SinkProbe.RunAsync(new ProbeOptions { AzureMonitor = true }, app =>
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(PunchCategory);
            PunchLog.PunchProcessed(logger, "mobile", employeeId, Latitude, Longitude, Token, Curp, Email, ClientIp, SelfieSha256, SelfieBlobPath);
            PunchLog.PunchSummarized(logger, summary);
            return Task.CompletedTask;
        });

        // Positive controls: both statements and the pseudonym reached each wire, so the absence below is not an empty wire. The pseudonym is compared up to
        // its first character that JSON may escape (the Azure Monitor wire writes '+' as \u002B).
        var pseudonym = result.ProviderLogs.First(entry => entry.Category == PunchCategory && entry.Value("EmployeeId") is not null).Value("EmployeeId")!;
        PseudonymFormat().IsMatch(pseudonym).ShouldBeTrue($"'{pseudonym}' should be '{KeyId}:<base64 HMAC>'");
        var escapeFree = pseudonym.IndexOfAny(['+', '/', '=']) is var cut and >= 0 ? pseudonym[..cut] : pseudonym;
        foreach (var wire in new[] { SinkNames.Otlp, SinkNames.AzureMonitor })
        {
            result.Sinks[wire].ShouldContain("Punch processed channel=mobile", customMessage: $"control: the punch reached the {wire}");
            result.Sinks[wire].ShouldContain("Punch summarized", customMessage: $"control: the summary reached the {wire}");
            result.Sinks[wire].ShouldContain($"employee={escapeFree}", customMessage: $"control: the pseudonym, not the id, reached the {wire}");
        }

        result.ShouldNotContainAny(ForbiddenTexts(employeeId), "no sink of a deployed host, real wires included, carries personal data of the punch");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_PseudonymIsStablePerEmployeeAcrossLogStatementsAndDiffersBetweenEmployees()
    {
        var capture = new TelemetryCapture();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var summaryOfFirst = new PunchSummary { Channel = "kiosk", EmployeeId = first };
        await using var app = await TestApp.StartAsync(
            TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(PunchCategory);

        PunchLog.PunchProcessed(logger, "mobile", first, Latitude, Longitude, Token, Curp, Email, ClientIp, SelfieSha256, SelfieBlobPath);
        PunchLog.PunchProcessed(logger, "kiosk", first, Latitude, Longitude, Token, Curp, Email, ClientIp, SelfieSha256, SelfieBlobPath);
        PunchLog.PunchProcessed(logger, "mobile", second, Latitude, Longitude, Token, Curp, Email, ClientIp, SelfieSha256, SelfieBlobPath);
        PunchLog.PunchSummarized(logger, summaryOfFirst);

        var entries = capture.Provider.Entries.Where(entry => entry.Category == PunchCategory).ToList();
        var pseudonyms = entries.Take(3).Select(entry => entry.Value("EmployeeId")).ToList();
        pseudonyms.Count.ShouldBe(3);
        pseudonyms[1].ShouldBe(pseudonyms[0]);
        pseudonyms[2].ShouldNotBe(pseudonyms[0]);

        // The same employee logged by a different statement (tag "summary.EmployeeId" from [LogProperties]) keeps the pseudonym:
        // the history of a worker can be followed across the logs.
        entries[3].State.Single(pair => pair.Key.EndsWith("EmployeeId", StringComparison.Ordinal)).Value.ShouldBe(pseudonyms[0]);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_LogPropertiesObjectIsRedactedPerProperty()
    {
        var capture = new TelemetryCapture();
        var employeeId = Guid.NewGuid();
        var summary = new PunchSummary
        {
            Channel = "kiosk",
            EmployeeId = employeeId,
            Latitude = Latitude,
            Longitude = Longitude,
            AuthorizationHeader = Token,
            Curp = Curp,
            Email = Email,
            ClientIp = ClientIp,
            SelfieSha256 = SelfieSha256,
            SelfieBlobPath = SelfieBlobPath,
        };
        await using var app = await TestApp.StartAsync(
            TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(PunchCategory);

        PunchLog.PunchSummarized(logger, summary);
        capture.Flush(app.Services);

        var forbidden = ForbiddenTexts(employeeId);
        foreach (var (sink, entries) in new[] { ("ILoggerProvider", capture.Provider.Entries), ("OpenTelemetry exporter", [.. capture.ExportedLogs]) })
        {
            var entry = entries.Single(candidate => candidate.Category == PunchCategory);
            foreach (var text in entry.AllText())
            {
                foreach (var secret in forbidden)
                {
                    text.ShouldNotContain(secret, Case.Insensitive, $"{sink} leaked '{secret}'");
                }
            }

            // Unclassified property survives; the classified id is an HMAC; the rest is erased.
            entry.State.ShouldContain(pair => pair.Value == "kiosk", $"{sink}: the unclassified Channel property is kept");
            entry.State.Single(pair => pair.Key.EndsWith("EmployeeId", StringComparison.Ordinal)).Value
                .ShouldSatisfyAllConditions(
                    value => value.ShouldNotBe(employeeId.ToString()),
                    value => PseudonymFormat().IsMatch(value).ShouldBeTrue());
            entry.State.Where(pair => pair.Key.EndsWith("Curp", StringComparison.Ordinal) || pair.Key.EndsWith("Latitude", StringComparison.Ordinal))
                .ShouldAllBe(pair => pair.Value.Length == 0);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_BatchExportersReadRedactedAttributesAfterTheLoggingCallReturns()
    {
        // Regression of a real defect found while building this block: lazily redacted values are recycled when the logging call
        // returns, so a batch exporter (OTLP, Azure Monitor) that reads attributes later threw NullReferenceException and the
        // record was lost. LogAttributeMaterializingProcessor captures the redacted text while it is still valid.
        var capture = new TelemetryCapture();
        var employeeId = Guid.NewGuid();
        await using var app = await TestApp.StartAsync(
            TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(PunchCategory);

        PunchLog.PunchProcessed(logger, "web", employeeId, Latitude, Longitude, Token, Curp, Email, ClientIp, SelfieSha256, SelfieBlobPath);
        capture.Flush(app.Services);

        var exported = capture.ExportedLogs.Where(entry => entry.Category == PunchCategory).ToList();
        exported.Count.ShouldBe(1, "the batch exporter must receive the record intact");
        exported[0].Value("Curp").ShouldBe(string.Empty);
        PseudonymFormat().IsMatch(exported[0].Value("EmployeeId")!).ShouldBeTrue();
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_UnclassifiedParametersAreLoggedAsIsSoAuthorsMustClassify()
    {
        // Characterization of the pipeline, not an endorsement: redaction acts on classified values only. Whoever writes a log
        // statement must classify every parameter that can hold personal data; code review enforces it (AI-01 §4, invariant 9).
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(
            TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(PunchCategory);

        PunchLog.NoteRecorded(logger, "plain-note-without-classification");

        capture.Provider.Entries.Single(entry => entry.Category == PunchCategory).FormattedMessage
            .ShouldContain("plain-note-without-classification");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_RequestAndHttpClientLogsDoNotContainTheQueryString()
    {
        // The default access log and HttpClient logs print the full URI. They are raised to Warning by the service defaults so
        // tokens or CURP sent in a query string never reach a sink.
        const string secret = "query-secret-value-123";
        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture);
        builder.Services.AddHttpClient("self");
        await using var app = await TestApp.StartAsync(builder, application => application.MapGet("/echo", () => "ok"));
        var factory = app.Services.GetRequiredService<IHttpClientFactory>();
        using var client = factory.CreateClient("self");
        client.BaseAddress = TestApp.BaseAddress(app);

        using var response = await client.GetAsync(new Uri($"/echo?token={secret}&curp={Curp}", UriKind.Relative), TestContext.Current.CancellationToken);
        capture.Flush(app.Services);

        response.EnsureSuccessStatusCode();
        capture.AllLogs.SelectMany(entry => entry.AllText()).ShouldAllBe(text => !text.Contains(secret, StringComparison.Ordinal) && !text.Contains(Curp, StringComparison.Ordinal));
    }

    [GeneratedRegex("^7:[A-Za-z0-9+/]+={0,2}$")]
    private static partial Regex PseudonymFormat();
}
