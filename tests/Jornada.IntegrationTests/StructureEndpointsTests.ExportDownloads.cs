using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The download of a file of an export (07 <c>GET /exports/{exportId}/files/{fileId}/content?token=</c>; RF-AUT-005, PRV-035, D39, SEC-054, TST-086 and
/// TST-052; BLK-F1-029 part 29i-2) over a real Blob service (Azurite): the link opens the file only with the session of the person it was issued to, in
/// stream, with its name, its size and its SHA-256, and no cache keeps it; once it expires, 410; another link opens it again while the file exists; each
/// download is in the audit log without the token; nobody else, and no other tenant, finds the file.
/// </summary>
public sealed partial class StructureEndpointsExportDownloadsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task TST_086_a_link_opens_the_file_only_with_the_session_of_its_person_until_it_expires_and_each_download_is_in_the_log()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();

        var start = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
        var clock = new FieldEncryptionTests.MutableClock(start);
        await using var identity = await IdentityServer.StartAsync(sql);
        var platform = new PlatformPeople();
        await using var api = await platform.StartApiAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));

            // The store of the deployed API, over the emulator instead of the account of Exports:ContainerUri.
            services.Replace(ServiceDescriptor.Scoped<IExportBlobStore>(provider => new BlobExportStore(container, provider.GetRequiredService<ITenantContext>())));
        });
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var otherHr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, _) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var today = start.InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        var export = await QueuedExportAsync(hr, employer, Iso(today.PlusDays(-30)), Iso(today));

        // The worker writes the file in the container under the prefix of the tenant and completes the export (part 29g-3).
        var content = Encoding.UTF8.GetBytes("folio,fecha,entrada,salida\n1,2026-12-01,09:00,18:00\n");
        var path = await WriteFileAsync(container, export, content);
        await CompleteExportAsync(identity.Database, export, "jornadas.csv", start + Duration.FromDays(7), path, SHA256.HashData(content), content.Length);
        var url = await LinkAsync(hr, export);

        // Without a session the token opens nothing (401); for somebody else it is a file that does not exist (404), also for the administrator of the
        // tenant, who sees the export but was not given that link; a garbled or missing token is a 404 too.
        using (var anonymous = api.CreateClient())
        {
            (await DownloadFileAsync(anonymous, url)).Status.ShouldBe(HttpStatusCode.Unauthorized);
        }

        await ShouldNotFindFileAsync(otherHr, url);
        await ShouldNotFindFileAsync(admin, url);
        var token = TokenOf(url);
        await ShouldNotFindFileAsync(hr, url.Replace(token, (token[0] == 'A' ? "B" : "A") + token[1..], StringComparison.Ordinal));
        await ShouldNotFindFileAsync(hr, url[..url.IndexOf('?', StringComparison.Ordinal)]);
        await ShouldNotFindFileAsync(hr, url.Replace("jornadas.csv", "nominas.csv", StringComparison.Ordinal));

        // Its person gets the file in stream: every byte, its name, its size and its SHA-256, and no cache keeps it.
        var downloaded = await DownloadFileAsync(hr, url);
        downloaded.Status.ShouldBe(HttpStatusCode.OK, Encoding.UTF8.GetString(downloaded.Bytes));
        downloaded.Bytes.ShouldBe(content);
        downloaded.ContentType.ShouldBe("text/csv; charset=utf-8");
        downloaded.FileName.ShouldBe("jornadas.csv");
        downloaded.Length.ShouldBe(content.Length);
        downloaded.Digest.ShouldBe($"sha-256=:{Convert.ToBase64String(SHA256.HashData(content))}:");
        downloaded.CacheControl.ShouldBe("no-store");

        // A second after the 24 hours of the link, 410 DownloadLinkExpired: ask for another one.
        clock.Now = start + Duration.FromHours(24) + Duration.FromSeconds(1);
        var expired = await DownloadFileAsync(hr, url);
        expired.Status.ShouldBe(HttpStatusCode.Gone);
        ((string?)expired.Problem["code"]).ShouldBe("DownloadLinkExpired");
        expired.CacheControl.ShouldBe("no-store");

        // Another link opens it again while the file exists (back at the time of the sign-in, which an authority export needs to issue one, part 29i-1).
        clock.Now = start;
        var again = await LinkAsync(hr, export);
        (await DownloadFileAsync(hr, again)).Bytes.ShouldBe(content);

        // A blob that is no longer in the container (the lifecycle of part 29i-3 ran first) is a 404, and the download that did not start is not in the log.
        (await container.GetBlobClient(path).DeleteIfExistsAsync(cancellationToken: Token)).Value.ShouldBeTrue();
        var last = await LinkAsync(hr, export);
        await ShouldNotFindFileAsync(hr, last);

        // Each download is in the audit log with who and the file; the tokens never are. No role, as for the link (part 29i-1): no permission of the matrix
        // grants the download, being the requester or the administrator of the tenant does.
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(entry => entry.EntityType == "ExportJob" && entry.EntityId == export && entry.Action == "ExportDownloaded")
            .ToList();
        var requester = (Guid)(await ExportRowAsync(identity.Database, Guid.Parse(export)))["RequestedByUserId"]!;
        entries.Count.ShouldBe(2);
        entries.ShouldAllBe(entry => entry.ActorKind == "User" && entry.ActorRole == null && entry.ActorUserId == requester);
        entries.ShouldAllBe(entry => (string?)JsonNode.Parse(entry.ScopeJson!)!["fileId"] == "jornadas.csv");
        var logged = string.Concat((await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(entry => entry.EntityId == export)
            .Select(static entry => $"{entry.ScopeJson}{entry.ChangesJson}"));
        foreach (var issued in new[] { url, again, last })
        {
            logged.ShouldNotContain(TokenOf(issued));
        }

        // Once its files expired, 409 ExportFileExpired, with any link: the export must be asked for again.
        clock.Now = start + Duration.FromDays(7);
        var gone = await DownloadFileAsync(hr, again);
        gone.Status.ShouldBe(HttpStatusCode.Conflict);
        ((string?)gone.Problem["code"]).ShouldBe("ExportFileExpired");

        // TST-052: the export and its blob are of tenant A, and the administrator of tenant B, who would see every export of their own tenant, does not
        // find them: the export is looked up before who sees it and before the token, so only the tenant answers the 404 (SEC-002, SEC-003).
        clock.Now = start;
        using var tenantBAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        await ShouldNotFindFileAsync(tenantBAdmin, again);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Asks for the link of the file <c>jornadas.csv</c> of <paramref name="export"/> and answers its <c>downloadUrl</c>.</summary>
    private protected static async Task<string> LinkAsync(HttpClient client, string export)
    {
        var (status, body, _, _) = await IssueLinkAsync(client, export, "jornadas.csv");
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        return (string)body["downloadUrl"]!;
    }

    private protected static string TokenOf(string url) => url[(url.IndexOf("?token=", StringComparison.Ordinal) + "?token=".Length)..];

    /// <summary>Downloads <paramref name="url"/>, with the headers that matter here.</summary>
    private protected static async Task<Download> DownloadFileAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Token);
        var bytes = await response.Content.ReadAsByteArrayAsync(Token);
        var problem = response.Content.Headers.ContentType?.MediaType == "application/problem+json" ? JsonNode.Parse(bytes)!.AsObject() : [];
        return new Download(
            response.StatusCode,
            bytes,
            problem,
            response.Content.Headers.ContentType?.ToString(),
            response.Content.Headers.ContentDisposition?.FileName?.Trim('"'),
            response.Content.Headers.ContentLength,
            response.Headers.TryGetValues("Repr-Digest", out var digest) ? string.Join(',', digest) : null,
            response.Headers.CacheControl?.ToString());
    }

    private protected static async Task ShouldNotFindFileAsync(HttpClient client, string url)
    {
        var download = await DownloadFileAsync(client, url);
        download.Status.ShouldBe(HttpStatusCode.NotFound, download.Problem.ToJsonString());
        ((string?)download.Problem["code"]).ShouldBe("NotFound");
    }

    /// <summary>Writes <paramref name="content"/> as a file of <paramref name="export"/> of tenant A, as the generation does, and answers its path.</summary>
    private protected static async Task<string> WriteFileAsync(Azure.Storage.Blobs.BlobContainerClient container, string export, byte[] content)
    {
        var store = new BlobExportStore(container, new TenantOfTheWorker(TestDatabase.TenantA));
        var path = store.NewPath(Guid.Parse(export));
        await using var upload = store.Start(path, "text/csv; charset=utf-8");
        await upload.Content.WriteAsync(content, Token);
        await upload.CommitAsync(Token);
        return path;
    }

    private protected sealed record Download(
        HttpStatusCode Status, byte[] Bytes, JsonObject Problem, string? ContentType, string? FileName, long? Length, string? Digest, string? CacheControl);

    private protected sealed class TenantOfTheWorker(TenantId tenant) : ITenantContext
    {
        public TenantId? TenantId => tenant;
    }
}
