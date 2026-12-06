using Azure;
using Jornada.Infrastructure.Basemaps;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of the base maps over a real Blob service (Azurite, 05 §13.5; BLK-F1-010 parts 10c-3 and 10f-1): a blob opens with its size and its bytes as
/// they are stored, a range of it reads with the size and the version of the blob, a blob that operation has not published yet is null, and a container
/// that is not there is an error (the configuration is wrong), not a file that is missing. Each test has its own container.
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
    public async Task A_range_of_a_blob_is_read_with_the_size_and_the_version_of_the_blob_and_stops_at_its_end()
    {
        var container = await azurite.NewContainerAsync();
        var content = Enumerable.Range(0, 1000).Select(static index => (byte)(index % 251)).ToArray();
        var blob = container.GetBlobClient("protomaps/mexico.pmtiles");
        await blob.UploadAsync(BinaryData.FromBytes(content), Token);
        var store = new BlobBasemapStore(container);

        var info = (await store.GetInfoAsync("protomaps/mexico.pmtiles", Token)).ShouldNotBeNull();
        info.Length.ShouldBe(1000);
        info.ETag.ShouldBe((await blob.GetPropertiesAsync(cancellationToken: Token)).Value.ETag.ToString("H"));
        info.ETag.ShouldStartWith("\"");

        foreach (var (offset, length, read) in new[] { (0L, 100L, 100L), (990L, 100L, 10L), (999L, 1L, 1L) })
        {
            var slice = (await store.ReadAsync("protomaps/mexico.pmtiles", offset, length, Token)).ShouldNotBeNull();
            await using (slice)
            {
                (slice.Offset, slice.Length, slice.TotalLength, slice.ETag, slice.IsSatisfiable).ShouldBe((offset, read, 1000L, info.ETag, true));
                using var bytes = new MemoryStream();
                await slice.Content.CopyToAsync(bytes, Token);
                bytes.ToArray().ShouldBe(content[(int)offset..(int)(offset + read)]);
            }
        }

        // From the end on there is nothing to give: the slice says so with the size of the blob, for the Content-Range of the 416.
        foreach (var offset in new[] { 1000L, 5000L })
        {
            var beyond = (await store.ReadAsync("protomaps/mexico.pmtiles", offset, 100, Token)).ShouldNotBeNull();
            await using (beyond)
            {
                (beyond.IsSatisfiable, beyond.Length, beyond.TotalLength, beyond.ETag).ShouldBe((false, 0L, 1000L, info.ETag));
            }
        }

        (await store.ReadAsync("protomaps/otro.pmtiles", 0, 100, Token)).ShouldBeNull();
        (await store.GetInfoAsync("protomaps/otro.pmtiles", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_blob_that_is_not_there_is_null_and_a_container_that_is_not_there_is_an_error()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobBasemapStore(container);

        (await store.OpenAsync("inegi/municipios.geojsons.gz", Token)).ShouldBeNull("operation has not published the file yet");

        await container.DeleteAsync(cancellationToken: Token);
        (await Should.ThrowAsync<RequestFailedException>(() => store.OpenAsync("inegi/municipios.geojsons.gz", Token))).Status.ShouldBe(404);
        (await Should.ThrowAsync<RequestFailedException>(() => store.ReadAsync("protomaps/mexico.pmtiles", 0, 100, Token))).Status.ShouldBe(404);
        (await Should.ThrowAsync<RequestFailedException>(() => store.GetInfoAsync("protomaps/mexico.pmtiles", Token))).Status.ShouldBe(404);
    }
}
