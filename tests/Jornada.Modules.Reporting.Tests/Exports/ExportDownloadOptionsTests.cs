using Jornada.Infrastructure.Exports;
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
    private const string Container = "https://stjornadatest.blob.core.windows.net/exports";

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

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Staging", "  ")]
    [InlineData("", null)]
    public void SEC_054_anywhere_else_a_missing_container_fails_the_start(string environment, string? container)
    {
        var failure = Should.Throw<OptionsValidationException>(() => Options(environment, Key, container));
        failure.Message.ShouldContain("Exports:ContainerUri");
        failure.Message.ShouldContain("is required");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Test")]
    [InlineData("Testing")]
    public void Development_and_the_tests_may_lack_the_container_and_then_no_file_is_read(string environment)
    {
        using var provider = Provider(environment, key: null, container: null);
        provider.GetRequiredService<IOptions<ExportDownloadOptions>>().Value.ContainerUri.ShouldBeNull();

        // No export completes there, so any read of a file is a bug that fails loudly instead of a 404.
        using var scope = provider.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IExportBlobStore>();
        store.ShouldBeOfType<UnconfiguredExportBlobStore>();
        Should.Throw<InvalidOperationException>(() => store.OpenReadAsync("x", CancellationToken.None));
    }

    [Fact]
    public void The_store_of_the_container_registered_before_is_the_one_the_downloads_read()
    {
        var services = Services("Production", Key, Container);
        var store = new ContainerStore();
        services.AddScoped<IExportBlobStore>(_ => store);
        services.AddReportingDownloads();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IExportBlobStore>().ShouldBeSameAs(store);
    }

    [Fact]
    public void The_worker_downloads_nothing_so_without_a_container_its_store_fails_any_use_and_no_export_is_generated()
    {
        // Every handler of the module resolves in the worker (the download among them), but nothing generates without a container.
        var services = new ServiceCollection();
        services.AddReportingWorker();
        services.Single(static service => service.ServiceType == typeof(IExportBlobStore)).ImplementationType.ShouldBe(typeof(UnconfiguredExportBlobStore));
        services.ShouldNotContain(static service => service.ServiceType == typeof(GenerateExportJob));

        // With the store of the container registered before, that store stays and the generation is registered.
        var withContainer = new ServiceCollection();
        var store = new ContainerStore();
        withContainer.AddScoped<IExportBlobStore>(_ => store);
        withContainer.AddReportingWorker();
        withContainer.Single(static service => service.ServiceType == typeof(IExportBlobStore)).ImplementationFactory.ShouldNotBeNull();
        withContainer.ShouldContain(static service => service.ServiceType == typeof(GenerateExportJob));
    }

    private static ExportDownloadOptions Options(string environment, string? key, string? container = Container)
    {
        using var provider = Provider(environment, key, container);
        return provider.GetRequiredService<IOptions<ExportDownloadOptions>>().Value;
    }

    private static ServiceProvider Provider(string environment, string? key, string? container)
    {
        var services = Services(environment, key, container);
        services.AddReportingDownloads();
        return services.BuildServiceProvider();
    }

    private static ServiceCollection Services(string environment, string? key, string? container)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        var settings = new Dictionary<string, string?>();
        if (key is not null)
        {
            settings[ExportDownloadOptions.KeyName] = key;
        }

        if (container is not null)
        {
            settings[ExportDownloadOptions.ContainerUriName] = container;
        }

        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        return services;
    }

    private sealed class ContainerStore : IExportBlobStore
    {
        public string NewPath(Guid exportJobId) => throw new NotSupportedException();

        public IExportBlobUpload Start(string path, string contentType) => throw new NotSupportedException();

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
