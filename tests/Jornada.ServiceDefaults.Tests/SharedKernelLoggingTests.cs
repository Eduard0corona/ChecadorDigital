using System.Text.RegularExpressions;
using Jornada.ModuleLogging.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// SEC-047 (review finding 6.2): the classification attributes and the taxonomy live in SharedKernel so that modules and the
/// application layer can classify the parameters of their own log statements. This only means something if the generator of
/// <c>[LoggerMessage]</c> honors the classification in a project that references SharedKernel and nothing else of the platform
/// (<c>Jornada.ModuleLogging.Fixtures</c>, which does not reference ServiceDefaults nor any telemetry package): otherwise the
/// built-in generator would log the "classified" value in clear without any warning.
/// </summary>
public sealed partial class SharedKernelLoggingTests
{
    private const string Email = "worker.test@example.com";
    private const string Curp = "TEST800101HDFABC09";
    private const string Token = "Bearer eyJhbGciOiJub25lIn0.fake-signature-not-a-real-token";
    private const int KeyId = 7;

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ClassifiedLogDeclaredInAProjectThatOnlyReferencesSharedKernelIsRedactedByTheRealPipeline()
    {
        var capture = new TelemetryCapture();
        var employeeId = Guid.NewGuid();
        await using var app = await TestApp.StartAsync(
            TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(ModuleLog.Category);

        ModuleLog.WorkerRegistered(logger, employeeId, Email, Curp, Token, "mobile");
        capture.Flush(app.Services);

        string[] forbidden = [Email, "worker.test", Curp, "eyJhbGciOi", "fake-signature", "Bearer ", employeeId.ToString("D"), employeeId.ToString("N")];
        foreach (var (sink, entries) in new[] { ("ILoggerProvider", capture.Provider.Entries), ("OpenTelemetry exporter", [.. capture.ExportedLogs]) })
        {
            var entry = entries.Single(candidate => candidate.Category == ModuleLog.Category);
            foreach (var text in entry.AllText())
            {
                foreach (var secret in forbidden)
                {
                    text.ShouldNotContain(secret, Case.Insensitive, $"{sink} leaked '{secret}' declared in a project that only references SharedKernel");
                }
            }

            // Not everything is erased: the unclassified parameter stays and the id is a keyed HMAC.
            entry.Value("Channel").ShouldBe("mobile");
            PseudonymFormat().IsMatch(entry.Value("EmployeeId")!).ShouldBeTrue($"{sink}: '{entry.Value("EmployeeId")}' should be '{KeyId}:<base64 HMAC>'");
            entry.Value("Email").ShouldBe(string.Empty);
            entry.Value("Curp").ShouldBe(string.Empty);
            entry.Value("Token").ShouldBe(string.Empty);
        }
    }

    [GeneratedRegex("^7:[A-Za-z0-9+/]+={0,2}$")]
    private static partial Regex PseudonymFormat();
}
