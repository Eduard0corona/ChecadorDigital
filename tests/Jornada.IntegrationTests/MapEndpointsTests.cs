using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Azure.Storage.Blobs;
using Jornada.Infrastructure.Basemaps;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform.Maps;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The base map of the web served by the API (ADR-022, D45; BLK-F1-010 part 10f-1): the archive PMTiles by ranges, its fonts and its sprites, read from the
/// container <c>basemaps</c> of a real Blob service (Azurite) through the real host, with real tokens. No other host serves a byte of the map.
/// </summary>
public sealed class MapEndpointsTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private const string Archive = "/api/v1/map/basemap";
    private const int ArchiveSize = 100_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D45_the_archive_PMTiles_is_served_by_ranges_from_the_own_container_with_its_size_and_the_version_of_the_file()
    {
        var container = await azurite.NewContainerAsync();
        var archive = Bytes(ArchiveSize, seed: 45);
        var blob = container.GetBlobClient(MapEndpoints.ArchiveBlob);
        await blob.UploadAsync(BinaryData.FromBytes(archive), Token);
        var etag = (await blob.GetPropertiesAsync(cancellationToken: Token)).Value.ETag.ToString("H");
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, container);
        using var client = await PersonAsync(identity, api, Roles.HrGeneralist);

        // The header of PMTiles (its first 16 KiB): 206 with the range, the size of the archive and its version.
        using (var header = await GetAsync(client, Archive, "bytes=0-16383"))
        {
            header.StatusCode.ShouldBe(HttpStatusCode.PartialContent, await header.Content.ReadAsStringAsync(Token));
            header.Content.Headers.ContentRange!.ToString().ShouldBe("bytes 0-16383/100000");
            header.Content.Headers.ContentLength.ShouldBe(16384);
            header.Content.Headers.ContentType!.MediaType.ShouldBe("application/octet-stream");
            header.Headers.ETag!.ToString().ShouldBe(etag);
            header.Headers.AcceptRanges.ShouldBe(["bytes"]);
            (header.Headers.CacheControl!.Private, header.Headers.CacheControl.MaxAge).ShouldBe((true, TimeSpan.FromHours(1)));
            (await header.Content.ReadAsByteArrayAsync(Token)).ShouldBe(archive[..16384]);
        }

        // A last byte after the end stops at the end; an open range runs to the end; a suffix is the last bytes (RFC 9110 §14.1.2).
        foreach (var (range, contentRange, from, to) in new[]
        {
            ("bytes=99990-100500", "bytes 99990-99999/100000", 99_990, 100_000),
            ("bytes=99000-", "bytes 99000-99999/100000", 99_000, 100_000),
            ("bytes=-100", "bytes 99900-99999/100000", 99_900, 100_000),
            ("bytes=-500000", "bytes 0-99999/100000", 0, 100_000),
            ("bytes=4096-4096", "bytes 4096-4096/100000", 4096, 4097),
        })
        {
            using var slice = await GetAsync(client, Archive, range);
            slice.StatusCode.ShouldBe(HttpStatusCode.PartialContent, range);
            slice.Content.Headers.ContentRange!.ToString().ShouldBe(contentRange, range);
            (await slice.Content.ReadAsByteArrayAsync(Token)).ShouldBe(archive[from..to], range);
        }

        // A range that starts at the end or after it: 416 with the size, which the client of PMTiles reads to ask again.
        foreach (var range in new[] { "bytes=100000-116383", "bytes=200000-" })
        {
            using var beyond = await GetAsync(client, Archive, range);
            beyond.StatusCode.ShouldBe(HttpStatusCode.RequestedRangeNotSatisfiable, range);
            beyond.Content.Headers.ContentRange!.ToString().ShouldBe("bytes */100000", range);
            (await beyond.Content.ReadAsByteArrayAsync(Token)).ShouldBeEmpty();
        }

        // Never the whole archive nor a multipart answer: one range of at most 16 MiB, or 400.
        foreach (var range in new[] { null, "bytes=0-99,200-299", "items=0-99", "bytes=0-16777216", "bytes=10-5" })
        {
            using var refused = await GetAsync(client, Archive, range);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, range);
            ((string?)JsonNode.Parse(await refused.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("InvalidRange", range);
        }

        // An open range longer than 16 MiB is refused too, once the size of the archive says so.
        await blob.UploadAsync(BinaryData.FromBytes(new byte[(16 * 1024 * 1024) + 2]), overwrite: true, Token);
        using (var huge = await GetAsync(client, Archive, "bytes=1-"))
        {
            huge.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Operation replaces the file each quarter: the version changes, and the client of PMTiles starts again.
        var replaced = Bytes(ArchiveSize, seed: 46);
        await blob.UploadAsync(BinaryData.FromBytes(replaced), overwrite: true, Token);
        using (var again = await GetAsync(client, Archive, "bytes=0-99"))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.PartialContent);
            again.Headers.ETag!.ToString().ShouldNotBe(etag);
            again.Headers.ETag.ToString().ShouldBe((await blob.GetPropertiesAsync(cancellationToken: Token)).Value.ETag.ToString("H"));
            (await again.Content.ReadAsByteArrayAsync(Token)).ShouldBe(replaced[..100]);
        }

        // Only with a session (07 §2.3, API-System).
        using var anonymous = api.CreateClient();
        using var nobody = await GetAsync(anonymous, Archive, "bytes=0-16383");
        nobody.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task D45_the_fonts_and_the_sprites_of_the_style_come_from_the_own_container_and_no_other_file_of_it()
    {
        var container = await azurite.NewContainerAsync();
        var glyphs = Bytes(1200, seed: 1);
        var index = """{"park":{"x":0,"y":0,"width":16,"height":16,"pixelRatio":1}}"""u8.ToArray();
        var icons = Bytes(800, seed: 2);
        await container.GetBlobClient(MapEndpoints.GlyphsFolder + "Noto Sans Regular/0-255.pbf").UploadAsync(BinaryData.FromBytes(glyphs), Token);
        await container.GetBlobClient(MapEndpoints.SpritesFolder + "light.json").UploadAsync(BinaryData.FromBytes(index), Token);
        await container.GetBlobClient(MapEndpoints.SpritesFolder + "light@2x.png").UploadAsync(BinaryData.FromBytes(icons), Token);
        await container.GetBlobClient("inegi/municipios.geojsons.gz").UploadAsync(BinaryData.FromBytes(Bytes(10, seed: 3)), Token);

        // Blobs that exist under the names the endpoints refuse: only the check of the name stops them (MAJOR of #218).
        var decoy = Bytes(10, seed: 4);
        foreach (var name in new[]
        {
            MapEndpoints.GlyphsFolder + "Noto Sans Regular,Arial Regular/0-255.pbf", MapEndpoints.GlyphsFolder + "Noto Sans Regular/1-256.pbf",
            MapEndpoints.SpritesFolder + "Light.json", MapEndpoints.SpritesFolder + "light.svg",
        })
        {
            await container.GetBlobClient(name).UploadAsync(BinaryData.FromBytes(decoy), Token);
        }

        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, container);
        using var client = await PersonAsync(identity, api, Roles.Auditor);

        foreach (var (path, contentType, content) in new[]
        {
            ("/api/v1/map/glyphs/Noto%20Sans%20Regular/0-255.pbf", "application/x-protobuf", glyphs),
            ("/api/v1/map/sprites/light.json", "application/json", index),
            ("/api/v1/map/sprites/light@2x.png", "image/png", icons),
        })
        {
            using var file = await GetAsync(client, path);
            file.StatusCode.ShouldBe(HttpStatusCode.OK, path);
            file.Content.Headers.ContentType!.MediaType.ShouldBe(contentType, path);
            file.Content.Headers.ContentLength.ShouldBe(content.Length, path);
            (await file.Content.ReadAsByteArrayAsync(Token)).ShouldBe(content, path);
        }

        // A block, a font or a set of icons that operation did not publish: 404, which MapLibre takes as a missing glyph or icon.
        foreach (var path in new[] { "/api/v1/map/glyphs/Noto%20Sans%20Regular/256-511.pbf", "/api/v1/map/glyphs/Noto%20Sans%20Bold/0-255.pbf", "/api/v1/map/sprites/dark.json" })
        {
            using var missing = await GetAsync(client, path);
            missing.StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
            ((string?)JsonNode.Parse(await missing.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("BasemapUnavailable", path);
        }

        // A name that is not one of a font, a block or a sprite is refused before the store is asked: 400 InvalidMapFile, even where a blob of that name
        // exists, and never another blob of the container (the municipalities of INEGI).
        var municipalities = await DownloadAsync(container, "inegi/municipios.geojsons.gz");
        foreach (var path in new[]
        {
            "/api/v1/map/glyphs/Noto%20Sans%20Regular,Arial%20Regular/0-255.pbf", "/api/v1/map/glyphs/Noto%20Sans%20Regular/1-256.pbf",
            "/api/v1/map/glyphs/..%2F..%2Finegi/0-255.pbf", "/api/v1/map/sprites/Light.json", "/api/v1/map/sprites/light.svg",
            "/api/v1/map/sprites/..%2Finegi%2Fmunicipios.geojsons.gz",
        })
        {
            using var refused = await GetAsync(client, path);
            var problem = await refused.Content.ReadAsByteArrayAsync(Token);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, path);
            ((string?)JsonNode.Parse(problem)!["code"]).ShouldBe("InvalidMapFile", path);
            problem.ShouldNotBe(decoy, path);
            problem.ShouldNotBe(municipalities, path);
        }
    }

    [Fact]
    public async Task Without_the_container_of_the_base_maps_the_map_is_not_published_yet()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var client = await PersonAsync(identity, api, Roles.HrGeneralist);

        foreach (var (path, range) in new[] { (Archive, "bytes=0-16383"), (Archive, "bytes=-100"), ("/api/v1/map/sprites/light.json", null) })
        {
            using var response = await GetAsync(client, path, range);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
            ((string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("BasemapUnavailable");
        }

        using var noRange = await GetAsync(client, Archive);
        noRange.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a request that is never right is refused first");
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity, BlobContainerClient container) =>
        ApiServer.StartAsync(identity, services => services.AddSingleton<IBasemapStore>(new BlobBasemapStore(container)));

    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, role.Code);
        return api.CreateClient(await PlatformPeople.TokenAsync(identity, user));
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? range = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (range is not null)
        {
            request.Headers.TryAddWithoutValidation("Range", range).ShouldBeTrue();
        }

        return await client.SendAsync(request, Token);
    }

    private static async Task<byte[]> DownloadAsync(BlobContainerClient container, string name) =>
        (await container.GetBlobClient(name).DownloadContentAsync(Token)).Value.Content.ToArray();

    // Bytes that stand for a file of the map: the server copies them, it never reads them.
    private static byte[] Bytes(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}
