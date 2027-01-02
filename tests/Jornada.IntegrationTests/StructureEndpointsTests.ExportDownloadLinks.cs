using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The download links of an export (07 <c>POST /exports/{exportId}/files/{fileId}/download-links</c>; RF-AUT-005, D39, SEC-054, TST-086 in part; BLK-F1-029
/// part 29i-1): whoever sees a completed export gets a link of 24 hours at most for each of its files, never longer than the file, as many times as they ask
/// while it exists; an authority export asks for a recent authentication; each issue is in the audit log without the token. The download with the link
/// (session and token, 410 once it expires) is part 29i-2.
/// </summary>
public sealed partial class StructureEndpointsExportDownloadLinksTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_AUT_005_whoever_sees_a_completed_export_gets_a_link_of_24_hours_at_most_for_each_file_and_each_issue_is_in_the_log()
    {
        var start = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
        var clock = new FieldEncryptionTests.MutableClock(start);
        await using var identity = await IdentityServer.StartAsync(sql);
        var platform = new PlatformPeople();
        await using var api = await platform.StartApiAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var otherHr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, _) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var today = start.InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        var export = await QueuedExportAsync(hr, employer, Iso(today.PlusDays(-30)), Iso(today));

        // While it waits there is nothing to download (409).
        var waiting = await IssueLinkAsync(hr, export, "jornadas.csv");
        waiting.Status.ShouldBe(HttpStatusCode.Conflict, waiting.Body.ToJsonString());
        ((string?)waiting.Body["code"]).ShouldBe("InvalidStateTransition");

        // The worker completes it with its file (part 29g-3), here straight in the database; the file lives 7 days.
        await CompleteExportAsync(identity.Database, export, "jornadas.csv", start + Duration.FromDays(7));

        // Whoever does not see it does not find it, and a file it does not have is a 404 too.
        await ShouldNotFindLinkAsync(otherHr, export, "jornadas.csv");
        await ShouldNotFindLinkAsync(hr, export, "nominas.csv");
        await ShouldNotFindLinkAsync(hr, Guid.NewGuid().ToString(), "jornadas.csv");

        // Its requester gets a link of 24 hours, relative to the origin, that no cache keeps; the administrator of the tenant gets one too.
        var issued = await IssueLinkAsync(hr, export, "jornadas.csv");
        issued.Status.ShouldBe(HttpStatusCode.OK, issued.Body.ToJsonString());
        issued.CacheControl.ShouldBe("no-store");
        var url = (string)issued.Body["downloadUrl"]!;
        var prefix = $"/api/v1/exports/{export}/files/jornadas.csv/content?token=";
        url.ShouldStartWith(prefix);
        var token = url[prefix.Length..];
        token.Length.ShouldBe(55, "base64url of the version, the expiry and the HMAC: no identifier travels in it");
        token.ShouldAllBe(static c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
        LinkExpiry(issued.Body).ShouldBe(start + Duration.FromHours(24));
        (await IssueLinkAsync(admin, export, "jornadas.csv")).Status.ShouldBe(HttpStatusCode.OK);

        // Near the end of the life of the file, the link ends with it, never later; asked again, it is issued again.
        await ExpireFilesAtAsync(identity.Database, export, start + Duration.FromHours(1));
        var shorter = await IssueLinkAsync(hr, export, "jornadas.csv");
        shorter.Status.ShouldBe(HttpStatusCode.OK, shorter.Body.ToJsonString());
        LinkExpiry(shorter.Body).ShouldBe(start + Duration.FromHours(1));

        // An authority export asks for a recent authentication: eleven minutes after the sign-in, 401 with the challenge of RFC 9470.
        clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(11);
        var stale = await IssueLinkAsync(hr, export, "jornadas.csv");
        stale.Status.ShouldBe(HttpStatusCode.Unauthorized, stale.Body.ToJsonString());
        ((string?)stale.Body["code"]).ShouldBe("ReauthenticationRequired");
        stale.Challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");

        // Once the file expired no link is issued (409 ExportFileExpired, before asking for an authentication that would not help), nor once it is Expired.
        clock.Now = start + Duration.FromHours(1);
        var expired = await IssueLinkAsync(hr, export, "jornadas.csv");
        expired.Status.ShouldBe(HttpStatusCode.Conflict, expired.Body.ToJsonString());
        ((string?)expired.Body["code"]).ShouldBe("ExportFileExpired");
        clock.Now = start;
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE rep.ExportJob SET Status = 'Expired' WHERE Id = '{export}';")).ShouldBe(1);
        }

        var swept = await IssueLinkAsync(hr, export, "jornadas.csv");
        swept.Status.ShouldBe(HttpStatusCode.Conflict, swept.Body.ToJsonString());
        ((string?)swept.Body["code"]).ShouldBe("ExportFileExpired");

        // Each issue is in the audit log with who, the file and until when its link opens it; the token never is. No role, as when cancelling (part 29e-2):
        // no permission of the matrix grants the link, being the requester or the administrator of the tenant does, and who acted says which.
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(entry => entry.EntityType == "ExportJob" && entry.EntityId == export && entry.Action == "ExportDownloadLinkIssued")
            .OrderBy(static entry => entry.Seq)
            .ToList();
        var requester = (Guid)(await ExportRowAsync(identity.Database, Guid.Parse(export)))["RequestedByUserId"]!;
        entries.ShouldAllBe(static entry => entry.ActorKind == "User" && entry.ActorRole == null);
        entries.Select(entry => entry.ActorUserId == requester).ShouldBe([true, false, true]);
        var scope = JsonNode.Parse(entries[0].ScopeJson.ShouldNotBeNull())!.AsObject();
        ((string?)scope["fileId"], (string?)scope["expiresAt"]).ShouldBe(("jornadas.csv", (string?)issued.Body["expiresAt"]));
        entries.ShouldAllBe(entry => !$"{entry.ScopeJson}{entry.ChangesJson}".Contains(token, StringComparison.Ordinal));

        // The export is of tenant A: the administrator of tenant B, who would see every export of their own tenant, does not find it, so only the tenant
        // answers the 404 (SEC-002, SEC-003; finding of the review of #308).
        using var tenantBAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        await ShouldNotFindLinkAsync(tenantBAdmin, export, "jornadas.csv");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Asks for the link of <paramref name="file"/> of <paramref name="export"/>, with the headers that matter here.</summary>
    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl, string? Challenge)> IssueLinkAsync(
        HttpClient client, string export, string file)
    {
        using var response = await client.PostAsync($"{Exports}/{export}/files/{file}/download-links", content: null, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var body = text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject();
        var challenge = response.Headers.WwwAuthenticate.ToString();
        return (response.StatusCode, body, response.Headers.CacheControl?.ToString(), challenge.Length > 0 ? challenge : null);
    }

    private protected static async Task ShouldNotFindLinkAsync(HttpClient client, string export, string file)
    {
        var (status, problem, _, _) = await IssueLinkAsync(client, export, file);
        status.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("NotFound");
    }

    private protected static Instant LinkExpiry(JsonObject link) => InstantPattern.ExtendedIso.Parse((string)link["expiresAt"]!).GetValueOrThrow();

    /// <summary>
    /// Completes <paramref name="export"/> of tenant A with one file under its prefix, as the generation writes it (part 29g-3): at <paramref name="blobPath"/>
    /// with its <paramref name="sha256"/> and <paramref name="sizeBytes"/> when a blob was written there (part 29i-2), at a random path otherwise.
    /// </summary>
    private protected static async Task CompleteExportAsync(
        TestDatabase database, string export, string file, Instant expiresAt, string? blobPath = null, byte[]? sha256 = null, long sizeBytes = 1024)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE rep.ExportJob
            SET [Status] = 'Completed', StartedAtUtc = SYSUTCDATETIME(), CompletedAtUtc = SYSUTCDATETIME(), [RowCount] = 1, ExpiresAtUtc = @expires,
                CutoffJson = @cutoff, UpdatedAtUtc = SYSUTCDATETIME()
            WHERE Id = @export;
            INSERT INTO rep.ExportFile (TenantId, ExportJobId, [FileName], BlobPath, Sha256, SizeBytes, ContentType)
            VALUES (@tenant, @export, @file,
                    COALESCE(@path, LOWER(CONVERT(char(36), @tenant)) + '/' + LOWER(CONVERT(char(36), @export)) + '/' + LOWER(CONVERT(char(36), NEWID()))),
                    @sha, @size, 'text/csv; charset=utf-8');
            """;
        command.Parameters.Add(Millisecond("@expires", expiresAt));
        command.Parameters.AddWithValue("@cutoff", """{"basis":"ChainHeadSeq","takenAt":"2027-01-01T00:00:00Z"}""");
        command.Parameters.AddWithValue("@export", Guid.Parse(export));
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@file", file);
        command.Parameters.Add(new SqlParameter("@path", System.Data.SqlDbType.VarChar, 200) { Value = (object?)blobPath ?? DBNull.Value });
        command.Parameters.AddWithValue("@sha", sha256 ?? new byte[32]);
        command.Parameters.AddWithValue("@size", sizeBytes);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(2);
    }

    /// <summary>Moves the expiry of the files of <paramref name="export"/> (a column the generation and the cleaning write).</summary>
    private protected static async Task ExpireFilesAtAsync(TestDatabase database, string export, Instant expiresAt)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE rep.ExportJob SET ExpiresAtUtc = @expires WHERE Id = @export;";
        command.Parameters.Add(Millisecond("@expires", expiresAt));
        command.Parameters.AddWithValue("@export", Guid.Parse(export));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    // datetime2(3) of 06, a whole millisecond as written (AddWithValue would send a datetime, rounded to 1/300 s).
    private protected static SqlParameter Millisecond(string name, Instant value) =>
        new(name, System.Data.SqlDbType.DateTime2) { Scale = 3, Value = value.ToDateTimeUtc() };
}
