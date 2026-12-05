using Azure;
using Jornada.Infrastructure.Basemaps;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of the base maps over a real Blob service (Azurite, 05 §13.5; BLK-F1-010 part 10c-3): a blob opens with its size and its bytes as they are
/// stored, a blob that operation has not published yet is null, and a container that is not there is an error (the configuration is wrong), not a file
/// that is missing. Each test has its own container.
/// </summary>
public sealed class BasemapBlobStoreTests(TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_blob_opens_with_its_size_and_its_bytes_as_stored()
    {
        var container = await azurite.NewContainerAsync();
        byte[] content = [0x1F, 0x8B, 0x08, 0x00, 0x01, 0x02, 0x03];
        await container.GetBlobClient("inegi/municipios.geojsons.gz").UploadAsync(BinaryData.FromBytes(content), Token);

        var file = (await new BlobBasemapStore(container).OpenAsync("inegi/municipios.geojsons.gz", Token)).ShouldNotBeNull();
        await using (file)
        {
            file.Length.ShouldBe(content.Length);
            using var read = new MemoryStream();
            await file.Content.CopyToAsync(read, Token);
            read.ToArray().ShouldBe(content);
        }
    }

    [Fact]
    public async Task A_blob_that_is_not_there_is_null_and_a_container_that_is_not_there_is_an_error()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobBasemapStore(container);

        (await store.OpenAsync("inegi/municipios.geojsons.gz", Token)).ShouldBeNull("operation has not published the file yet");

        await container.DeleteAsync(cancellationToken: Token);
        (await Should.ThrowAsync<RequestFailedException>(() => store.OpenAsync("inegi/municipios.geojsons.gz", Token))).Status.ShouldBe(404);
    }
}
