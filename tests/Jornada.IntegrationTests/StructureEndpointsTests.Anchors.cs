using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Http;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The daily anchors of the tenant through the API (BLK-F1-015 part 15f-1; 07 API-Integrity, SEC-007): the pages of <c>GET /integrity/anchors</c> in the
/// order of their UTC day, with the root of each employer, the paths of the WORM blobs and the state of the verification, and the scope it takes
/// (<c>Integrity.View</c> over the whole tenant). The rows are written as <c>AnchorDailyRootsJob</c> writes them, with the role of the application.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string IntegrityAnchors = "/api/v1/integrity/anchors";

    private protected static readonly DateOnly AnchorDay = new(2027, 1, 15);
}

public sealed partial class StructureEndpointsAnchorsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    [Trait("SEC", "SEC-007")]
    public async Task SEC_007_the_anchors_of_the_tenant_read_by_pages_in_the_order_of_their_day_with_the_roots_of_their_employers_and_their_verification()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        Guid[] employers = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        var ordered = employers.Order(Comparer<Guid>.Create(AnchorV1.CompareIds)).ToArray();
        await AnchorAsync(api.ConnectionString, TenantA, AnchorDay.AddDays(1));
        await AnchorAsync(api.ConnectionString, TenantA, AnchorDay, employers);
        await AnchorAsync(api.ConnectionString, TenantA, AnchorDay.AddDays(-1), employers[0]);
        await AnchorAsync(api.ConnectionString, TestDatabase.TenantB.Value, AnchorDay, Guid.CreateVersion7());
        await ExecuteAsync(
            api.ConnectionString,
            TenantA,
            "UPDATE integ.DailyAnchor SET VerificationStatus = 'Ok', VerifiedAtUtc = '2027-01-15T01:00:12.345' WHERE AnchorDate = '2027-01-14';");

        // Pages of two, in the order of the day; the anchor of tenant B is not there (SEC-003).
        List<JsonObject> items = [];
        var cursor = (string?)null;
        var pages = 0;
        do
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?limit=2" + (cursor is null ? "" : $"&cursor={cursor}"));
            status.ShouldBe(HttpStatusCode.OK);
            items.AddRange(body["items"]!.AsArray().Select(static item => item!.AsObject()));
            cursor = body["nextCursor"]?.GetValue<string>();
            pages++;
        }
        while (cursor is not null);

        pages.ShouldBe(2);
        items.Select(static item => item["date"]!.GetValue<string>()).ToArray().ShouldBe(["2027-01-14", "2027-01-15", "2027-01-16"]);

        // The day of two employers says what its rows say, hashes in lowercase hexadecimal, the employers in the order of the tree of the tenant.
        var day = items[1];
        day["anchorSha256"]!.GetValue<string>().ShouldBe(Hex("anchor", TenantA, AnchorDay));
        day["prevAnchorSha256"]!.GetValue<string>().ShouldBe(Hex("prev", TenantA, AnchorDay));
        day["tenantRoot"]!.GetValue<string>().ShouldBe(Hex("tenantRoot", TenantA, AnchorDay));
        day["leafTotal"]!.GetValue<int>().ShouldBe(2);
        day["audit"]!["seq"]!.GetValue<long>().ShouldBe(7);
        day["audit"]!["entryHash"]!.GetValue<string>().ShouldBe(Hex("audit", TenantA, AnchorDay));
        day["anchorBlob"]!.GetValue<string>().ShouldBe(TestDatabase.AnchorBlobPath(TenantA, AnchorDay));
        day["anchorBlobVersionId"]!.GetValue<string>().ShouldBe("2027-01-16T00:10:42.1234567Z");
        day["generatedAt"]!.GetValue<string>().ShouldBe("2027-01-16T00:10:41.123Z");
        day["generator"]!.GetValue<string>().ShouldBe("Jornada.Worker/1.0.0");
        var roots = day["employers"]!.AsArray().Select(static root => root!.AsObject()).ToList();
        roots.Select(static root => Guid.Parse(root["employerId"]!.GetValue<string>())).ToArray().ShouldBe(ordered);
        foreach (var root in roots)
        {
            var employer = Guid.Parse(root["employerId"]!.GetValue<string>());
            root["leafCount"]!.GetValue<int>().ShouldBe(1);
            root["root"]!.GetValue<string>().ShouldBe(Hex("root", employer, AnchorDay));
            root["leavesBlob"]!.GetValue<string>().ShouldBe(TestDatabase.LeavesBlobPath(TenantA, AnchorDay, employer));
            root["leavesSha256"]!.GetValue<string>().ShouldBe(Hex("leaves", employer, AnchorDay));
        }

        // A day without activity has no employers; the verification of each day as VerifyIntegrityJob left it.
        items[2]["employers"]!.AsArray().ShouldBeEmpty();
        items[2]["leafTotal"]!.GetValue<int>().ShouldBe(0);
        items[0]["verification"]!["status"]!.GetValue<string>().ShouldBe("Ok");
        items[0]["verification"]!["verifiedAt"]!.GetValue<string>().ShouldBe("2027-01-15T01:00:12.345Z");
        items[1]["verification"]!["status"]!.GetValue<string>().ShouldBe("Pending");
        items[1]["verification"]!["verifiedAt"].ShouldBeNull();

        // A range, inclusive at both ends; one that names no anchor is an empty page.
        var (_, range, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?from=2027-01-15&to=2027-01-16");
        range["items"]!.AsArray().Select(static item => item!["date"]!.GetValue<string>()).ToArray().ShouldBe(["2027-01-15", "2027-01-16"]);
        range["nextCursor"].ShouldBeNull();
        var (_, single, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?from=2027-01-14&to=2027-01-14");
        single["items"]!.AsArray().Select(static item => item!["date"]!.GetValue<string>()).ToArray().ShouldBe(["2027-01-14"]);
        var (_, none, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?from=2027-02-01");
        none["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_query_of_the_anchors_refuses_a_day_a_range_a_page_or_a_cursor_it_cannot_read_and_a_cursor_of_another_range()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        await AnchorAsync(api.ConnectionString, TenantA, AnchorDay);
        await AnchorAsync(api.ConnectionString, TenantA, AnchorDay.AddDays(1));

        foreach (var (query, field) in new[]
        {
            ("from=2027-13-01", "from"),
            ("from=15/01/2027", "from"),
            ("to=2027-02-30", "to"),
            ("from=0000-01-01", "from"),
            ("to=-0001-12-31", "to"),
            ("from=1899-12-31", "from"),
            ("to=9999-01-01", "to"),
            ("from=2027-01-16&to=2027-01-15", "to"),
            ("limit=0", "limit"),
            ("limit=201", "limit"),
            ("cursor=not-a-cursor", "cursor"),
        })
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?{query}");
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            body["code"]!.GetValue<string>().ShouldBe("ValidationFailed", query);
            body["errors"]!.AsObject().Select(static error => error.Key).ShouldContain(field, query);
        }

        // The cursor of the first page: valid for the same query, refused for another range.
        var (_, first, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?limit=1");
        var cursor = first["nextCursor"]!.GetValue<string>();
        var (nextStatus, next, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?limit=1&cursor={cursor}");
        nextStatus.ShouldBe(HttpStatusCode.OK);
        next["items"]!.AsArray().Select(static item => item!["date"]!.GetValue<string>()).ToArray().ShouldBe(["2027-01-16"]);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?from=2027-01-01&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // The cursor is not signed (NameCursor): one made by hand starts after the day it names, and one that names no day is refused.
        var handmade = new NameCursor("2027-01-15", Guid.Empty).Encode("from=&to=");
        var (_, after, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?cursor={handmade}");
        after["items"]!.AsArray().Select(static item => item!["date"]!.GetValue<string>()).ToArray().ShouldBe(["2027-01-16"]);
        var nameless = new NameCursor("not-a-day", Guid.Empty).Encode("from=&to=");
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?cursor={nameless}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        var yearZero = new NameCursor("0000-01-01", Guid.Empty).Encode("from=&to=");
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityAnchors}?cursor={yearZero}")).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_anchors_take_a_scope_of_the_whole_tenant_and_without_integrity_view_the_answer_is_403()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var monterrey = await SiteAsync(admin, "MTY-01", "19", employer);
        await AnchorAsync(api.ConnectionString, TenantA, AnchorDay, Guid.Parse(employer));

        // HR and the auditor of the whole tenant read the anchors; those of a work site do not: an anchor covers every employer of the tenant.
        using var hrOfTenant = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var auditorOfTenant = await PersonAsync(identity, api, Roles.Auditor);
        foreach (var caller in new[] { hrOfTenant, auditorOfTenant })
        {
            var (status, body, _) = await SendAsync(caller, HttpMethod.Get, IntegrityAnchors);
            status.ShouldBe(HttpStatusCode.OK);
            body["items"]!.AsArray().Count.ShouldBe(1);
        }

        using var hrOfSite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(monterrey));
        using var auditorOfSite = await PersonAsync(identity, api, Roles.Auditor, "WorkSite", Guid.Parse(monterrey));
        foreach (var caller in new[] { hrOfSite, auditorOfSite })
        {
            var (status, body, _) = await SendAsync(caller, HttpMethod.Get, IntegrityAnchors);
            status.ShouldBe(HttpStatusCode.Forbidden);
            body["code"]!.GetValue<string>().ShouldBe("Forbidden");
        }

        // Payroll does not hold Integrity.View (07 §2.3): 403 before anything is read.
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        (await SendAsync(payroll, HttpMethod.Get, IntegrityAnchors)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// Writes the anchor of <paramref name="day"/> for <paramref name="tenant"/> with one root per employer, as <c>AnchorDailyRootsJob</c> does, with hashes
    /// a test recomputes (<see cref="Hash"/>) and the paths of the WORM blobs.
    /// </summary>
    private protected static async Task AnchorAsync(string connectionString, Guid tenant, DateOnly day, params Guid[] employers)
    {
        var text = new StringBuilder("""
            INSERT INTO integ.DailyAnchor (TenantId, AnchorDate, AnchorSha256, PrevAnchorSha256, TenantRoot, AuditSeq, AuditEntryHash, LeafTotal, BlobPath,
                BlobVersionId, BlobETag, GeneratedAtUtc, Generator)
            VALUES (@tenant, @day, @anchor, @prev, @tenantRoot, 7, @audit, @leafTotal, @path, '2027-01-16T00:10:42.1234567Z', '"0x8DD35A1B2C3D4E5"',
                '2027-01-16T00:10:41.1234567', 'Jornada.Worker/1.0.0');

            """);
        List<SqlParameter> parameters =
        [
            new("@tenant", tenant), new("@day", System.Data.SqlDbType.Date) { Value = day.ToDateTime(TimeOnly.MinValue) },
            new("@anchor", Hash("anchor", tenant, day)), new("@prev", Hash("prev", tenant, day)), new("@tenantRoot", Hash("tenantRoot", tenant, day)),
            new("@audit", Hash("audit", tenant, day)), new("@leafTotal", employers.Length), new("@path", TestDatabase.AnchorBlobPath(tenant, day)),
        ];
        for (var index = 0; index < employers.Length; index++)
        {
            text.Append(CultureInfo.InvariantCulture, $"""
                INSERT INTO integ.DailyMerkleRoot (TenantId, AnchorDate, EmployerId, LeafCount, MerkleRoot, LeavesBlobPath, LeavesSha256, CreatedAtUtc)
                VALUES (@tenant, @day, @employer{index}, 1, @root{index}, @leaves{index}, @leavesSha{index}, SYSUTCDATETIME());

                """);
            parameters.Add(new($"@employer{index}", employers[index]));
            parameters.Add(new($"@root{index}", Hash("root", employers[index], day)));
            parameters.Add(new($"@leaves{index}", TestDatabase.LeavesBlobPath(tenant, day, employers[index])));
            parameters.Add(new($"@leavesSha{index}", Hash("leaves", employers[index], day)));
        }

        await ExecuteAsync(connectionString, tenant, text.ToString(), [.. parameters]);
    }

    // A statement inside the tenant: SESSION_CONTEXT as the requests set it (SEC-003).
    private protected static async Task ExecuteAsync(string connectionString, Guid tenant, string statement, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @contextTenant, @read_only = 1;\n" + statement;
        command.Parameters.AddWithValue("@contextTenant", tenant);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(Token);
    }

    private protected static byte[] Hash(string field, Guid id, DateOnly day) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{field}/{id:D}/{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"));

    private protected static string Hex(string field, Guid id, DateOnly day) => Convert.ToHexStringLower(Hash(field, id, day));
}
