using Azure.Storage;
using Azure.Storage.Blobs;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Jornada.Infrastructure.TimeZones;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of the tzdb versions over a real Blob service (Azurite, 05 §12): the newest version by the order of IANA and not by the text, the blobs that
/// are not versions skipped, a version written once even when two instances publish it, and the size limit of a download. Each test has its own container.
/// </summary>
public sealed class TzdbBlobStoreTests(TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_newest_version_is_the_newest_by_IANA_and_the_other_blobs_of_the_container_are_not_versions()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobTzdbStore(container);
        (await store.GetNewestAsync(Token)).ShouldBeNull("nothing stored");
        (await store.ContainsAsync("2026f", Token)).ShouldBeFalse();

        await store.SaveAsync("2026f", "f"u8.ToArray(), Token);
        await store.SaveAsync("2026z", "z"u8.ToArray(), Token);
        await store.SaveAsync("2026ab", "ab"u8.ToArray(), Token);
        foreach (var other in new[] { "notes.txt", "tzdb-latest.nzd", "tzdb2099a.nzd.bak", "tzdb9999.nzd", "tzdb2099A.nzd" })
        {
            await container.GetBlobClient(other).UploadAsync(BinaryData.FromString("not a version"), Token);
        }

        var newest = (await store.GetNewestAsync(Token)).ShouldNotBeNull();
        newest.Version.ShouldBe("2026ab", "two letters come after z");
        newest.Content.ToArray().ShouldBe("ab"u8.ToArray());
        (await store.ContainsAsync("2026z", Token)).ShouldBeTrue();
        (await container.GetBlobClient("tzdb2026f.nzd").GetPropertiesAsync(cancellationToken: Token)).Value.ContentType.ShouldBe("application/octet-stream");
    }

    [Fact]
    public async Task A_version_is_written_once_and_a_second_publication_leaves_the_first_blob()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobTzdbStore(container);

        await store.SaveAsync("2026f", "first"u8.ToArray(), Token);
        await store.SaveAsync("2026f", "second"u8.ToArray(), Token);

        var content = await container.GetBlobClient("tzdb2026f.nzd").DownloadContentAsync(Token);
        content.Value.Content.ToArray().ShouldBe("first"u8.ToArray());
    }

    [Fact]
    public async Task A_newest_blob_heavier_than_the_limit_is_not_read()
    {
        var container = await azurite.NewContainerAsync();
        await container.GetBlobClient("tzdb2030a.nzd").UploadAsync(BinaryData.FromBytes(new byte[TzdbFiles.MaxSize + 1]), Token);

        await Should.ThrowAsync<InvalidDataException>(() => new BlobTzdbStore(container).GetNewestAsync(Token));
    }

    /// <summary>One Azurite (Blob service only) for the class.</summary>
    public sealed class Azurite : IAsyncLifetime
    {
        /// <summary>The image of the emulator, pinned.</summary>
        public const string Image = "mcr.microsoft.com/azure-storage/azurite:3.37.0";

        // The account and key that every Azurite has, published by Microsoft in the documentation of the emulator: they open nothing outside it.
        private const string Account = "devstoreaccount1";
        private const string EmulatorKey = "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";
        private const ushort BlobPort = 10000;

        private readonly IContainer _container = new ContainerBuilder(Image)
            .WithCommand("azurite-blob", "--blobHost", "0.0.0.0", "--skipApiVersionCheck", "--loose")
            .WithPortBinding(BlobPort, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Azurite Blob service successfully listens on", static wait => wait.WithTimeout(TimeSpan.FromMinutes(2))))
            .Build();

        /// <summary>A new empty container of the emulator, with the options of its client (a policy that records the requests, for instance).</summary>
        public async Task<BlobContainerClient> NewContainerAsync(BlobClientOptions? options = null)
        {
            var service = new BlobServiceClient(
                new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(BlobPort)}/{Account}"),
                new StorageSharedKeyCredential(Account, EmulatorKey),
                options);
            var container = service.GetBlobContainerClient("tzdb-" + Guid.NewGuid().ToString("N"));
            await container.CreateAsync(cancellationToken: TestContext.Current.CancellationToken);
            return container;
        }

        public async ValueTask InitializeAsync() => await _container.StartAsync();

        public ValueTask DisposeAsync() => _container.DisposeAsync();
    }
}
