using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The key of the download links of the exports (D39, SEC-054; BLK-F1-029 part 29i-1) as the API registers it (<see cref="ReportingModule.AddReportingDownloads"/>):
/// validated when it is read, ephemeral in Development and the tests, required anywhere else, and never echoed in a message; and the link it issues, relative
/// to the origin and safe in a URL.
/// </summary>
public sealed class ExportDownloadOptionsTests
{
    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, DownloadLinkTokens.MinKeyLength).Select(static b => (byte)b).ToArray());

    [Theory]
    [InlineData("Development")]
    [InlineData("Test")]
    [InlineData("Testing")]
    public void SEC_054_development_and_the_tests_get_an_ephemeral_key_of_their_own(string environment)
    {
        var first = Options(environment, key: null);
        var second = Options(environment, key: null);
        first.IsEphemeral.ShouldBeTrue();
        Convert.FromBase64String(first.DownloadLinkKey!).Length.ShouldBe(DownloadLinkTokens.MinKeyLength);
        second.DownloadLinkKey.ShouldNotBe(first.DownloadLinkKey, "each host makes its own");

        // A configured key wins, also there.
        var configured = Options(environment, Key);
        (configured.DownloadLinkKey, configured.IsEphemeral).ShouldBe((Key, false));
    }

    [Theory]
    [InlineData("Production", null, "is required")]
    [InlineData("Staging", "   ", "is required")]
    [InlineData("", null, "is required")]
    [InlineData("Production", "no-es-base64!", "is not valid base 64")]
    [InlineData("Production", "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHg==", "at least 32 bytes")]
    public void SEC_054_anywhere_else_a_missing_or_short_key_fails_the_start_without_echoing_it(string environment, string? key, string reason)
    {
        var failure = Should.Throw<OptionsValidationException>(() => Options(environment, key));
        failure.Message.ShouldContain("Exports:DownloadLinkKey");
        failure.Message.ShouldContain(reason);
        if (!string.IsNullOrWhiteSpace(key))
        {
            failure.Message.ShouldNotContain(key);
        }
    }

    [Fact]
    public void A_key_of_32_bytes_is_taken_as_configured_and_wiped_after_each_use()
    {
        var options = Options("Production", Key);
        (options.DownloadLinkKey, options.IsEphemeral).ShouldBe((Key, false));

        byte[]? seen = null;
        var length = options.WithKey(key =>
        {
            seen = key;
            return key.Length;
        });
        length.ShouldBe(DownloadLinkTokens.MinKeyLength);
        seen.ShouldNotBeNull().ShouldAllBe(static b => b == 0);
        Should.Throw<InvalidOperationException>(() => new ExportDownloadOptions().WithKey(static key => key.Length));
    }

    [Fact]
    public void RF_AUT_005_the_link_is_relative_to_the_origin_and_escapes_what_it_carries()
    {
        var export = Guid.Parse("0197f3a2-5c1e-7b2d-9a4f-3e6d8c1b2a90");
        IssueDownloadLinkHandler.Url(export, "trabajadores.csv", "AQAAAZf_-abc")
            .ShouldBe("/api/v1/exports/0197f3a2-5c1e-7b2d-9a4f-3e6d8c1b2a90/files/trabajadores.csv/content?token=AQAAAZf_-abc");
        IssueDownloadLinkHandler.Url(export, "a b.csv", "x+y/z=")
            .ShouldBe("/api/v1/exports/0197f3a2-5c1e-7b2d-9a4f-3e6d8c1b2a90/files/a%20b.csv/content?token=x%2By%2Fz%3D");
    }

    private static ExportDownloadOptions Options(string environment, string? key)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(key is null ? [] : [new KeyValuePair<string, string?>(ExportDownloadOptions.KeyName, key)])
            .Build());
        services.AddReportingDownloads();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<ExportDownloadOptions>>().Value;
    }
}
