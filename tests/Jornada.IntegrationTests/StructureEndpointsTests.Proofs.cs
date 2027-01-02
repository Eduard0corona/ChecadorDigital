using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The proof of inclusion of a worker through the API (07 API-Integrity <c>GET /integrity/proofs?employeeId=&amp;date=</c>, 05 §5.6; BLK-F1-015 part
/// 15f-2): the shape of the answer, the scope of <c>Integrity.View</c> (07 §2.3: outside it, 404) and the validation. The day is anchored by hand from
/// the heads the API gives, with the roots <see cref="AnchorV1"/> computes; <c>InclusionProofTests</c> anchors with the job and checks the proofs against
/// the WORM document.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string IntegrityProofs = "/api/v1/integrity/proofs";
}

public sealed partial class StructureEndpointsProofsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    [Trait("SEC", "SEC-007")]
    public async Task SEC_007_the_proof_of_a_worker_in_scope_verifies_against_the_roots_of_the_day_and_out_of_scope_it_is_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var monterrey = await SiteAsync(admin, "MTY-01", "19", employer);
        var guadalajara = await SiteAsync(admin, "GDL-01", "14", employer);
        var ana = Guid.Parse(await WorkerIdAsync(admin, Named(Worker("E-001", employer, monterrey, kioskOnly: true), "Ana", "Zamora")));
        var bruno = Guid.Parse(await WorkerIdAsync(admin, Named(Worker("E-002", employer, guadalajara, kioskOnly: true), "Bruno", "Arias")));
        var carla = Guid.Parse(await WorkerIdAsync(admin, Named(Worker("E-003", employer, monterrey, kioskOnly: true), "Carla", "Mena")));
        await ChainAsync(api, ana, Guid.Parse(employer), facts: 2);
        await ChainAsync(api, bruno, Guid.Parse(employer), facts: 1);
        await ChainAsync(api, carla, Guid.Parse(employer), facts: 1);

        // The day of the fixed clock, anchored with the last entry of each worker as the head of its chain says (every entry is of that day).
        var day = DateOnly.FromDateTime(ScopeToday.ToDateTimeUtc());
        var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        List<AnchorLeafV1> leaves = [];
        foreach (var worker in new[] { ana, bruno, carla })
        {
            var (status, chain, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{worker}{Ledger}");
            status.ShouldBe(HttpStatusCode.OK);
            var head = chain["head"]!.AsObject();
            leaves.Add(new AnchorLeafV1(worker, head["lastSeq"]!.GetValue<long>(), Convert.FromHexString(head["lastEntryHash"]!.GetValue<string>())));
        }

        var element = AnchorV1.Employer(Guid.Parse(employer), leaves);
        var audit = new AnchorAuditHeadV1(3, SHA256.HashData(Encoding.UTF8.GetBytes("audit")));
        await AnchoredDayAsync(api.ConnectionString, TenantA, day, element, audit);
        var tenantRoot = AnchorV1.TenantRoot([element], audit);

        var (okStatus, proof, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityProofs}?employeeId={ana}&date={date}");
        okStatus.ShouldBe(HttpStatusCode.OK);
        proof["employeeId"]!.GetValue<string>().ShouldBe(ana.ToString());
        proof["date"]!.GetValue<string>().ShouldBe(date);
        var leaf = proof["leaf"]!.AsObject();
        leaf["employee"]!.GetValue<string>().ShouldBe(ana.ToString());
        leaf["seq"]!.GetValue<long>().ShouldBe(2);
        proof["employerId"]!.GetValue<string>().ShouldBe(employer);
        proof["employerRoot"]!.GetValue<string>().ShouldBe(Convert.ToHexStringLower(element.Root.Span));
        proof["leafCount"]!.GetValue<int>().ShouldBe(3);
        proof["tenantRoot"]!.GetValue<string>().ShouldBe(Convert.ToHexStringLower(tenantRoot));
        proof["employerIndex"]!.GetValue<int>().ShouldBe(0);
        proof["tenantLeafCount"]!.GetValue<int>().ShouldBe(2, "the employer and the audit head");
        proof["anchorSha256"]!.GetValue<string>().ShouldBe(Convert.ToHexStringLower(AnchorHash(TenantA, day)));
        proof["anchorBlob"]!.GetValue<string>().ShouldBe(TestDatabase.AnchorBlobPath(TenantA, day));
        var leafHash = new AnchorLeafV1(ana, 2, Convert.FromHexString(leaf["entryHash"]!.GetValue<string>())).Hash();
        MerkleTree.VerifyInclusion(leafHash, proof["leafIndex"]!.GetValue<int>(), 3, Hashes(proof["auditPath"]), element.Root.Span).ShouldBeTrue();
        MerkleTree.VerifyInclusion(MerkleTree.LeafHash(element.CanonicalBytes()), 0, 2, Hashes(proof["tenantPath"]), tenantRoot).ShouldBeTrue();

        // HR and the auditor of Monterrey: Ana and Carla have a proof; Bruno, of Guadalajara, does not exist for them (07 §2.3).
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(monterrey));
        using var auditor = await PersonAsync(identity, api, Roles.Auditor, "WorkSite", Guid.Parse(monterrey));
        foreach (var caller in new[] { hr, auditor })
        {
            (await SendAsync(caller, HttpMethod.Get, $"{IntegrityProofs}?employeeId={carla}&date={date}")).Status.ShouldBe(HttpStatusCode.OK);
            var (status, body, _) = await SendAsync(caller, HttpMethod.Get, $"{IntegrityProofs}?employeeId={bruno}&date={date}");
            status.ShouldBe(HttpStatusCode.NotFound);
            body["code"]!.GetValue<string>().ShouldBe("NotFound");
        }

        // The administrator: Bruno, but not a day not anchored nor a made-up worker.
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityProofs}?employeeId={bruno}&date={date}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityProofs}?employeeId={ana}&date={day.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityProofs}?employeeId={Guid.CreateVersion7()}&date={date}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Payroll does not hold Integrity.View (07 §2.3).
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        (await SendAsync(payroll, HttpMethod.Get, $"{IntegrityProofs}?employeeId={ana}&date={date}")).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The query names the worker and a day of the form of the anchor; each refusal names its field.
        foreach (var (query, fields) in new (string, string[])[]
        {
            ("", ["employeeId", "date"]),
            ($"?employeeId={ana}", ["date"]),
            ($"?employeeId={ana}&date=03/12/2026", ["date"]),
            ($"?employeeId={ana}&date=0000-01-01", ["date"]),
            ($"?employeeId={ana}&date=9999-12-31", ["date"]),
            ($"?employeeId={Guid.Empty}&date={date}", ["employeeId"]),
        })
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, IntegrityProofs + query);
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            body["code"]!.GetValue<string>().ShouldBe("ValidationFailed");
            body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(fields.Order(StringComparer.Ordinal), query);
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// The SQL index of an anchored day with one employer, as <c>AnchorDailyRootsJob</c> writes it: the <c>tenantRoot</c> of the element and the audit
    /// head, and the root of the element. The hash of the document is made up (<see cref="AnchorHash"/>): the proof is built from SQL only.
    /// </summary>
    private protected static async Task AnchoredDayAsync(string connectionString, Guid tenant, DateOnly day, AnchorEmployerV1 element, AnchorAuditHeadV1 audit)
    {
        await ExecuteAsync(
            connectionString,
            tenant,
            """
            INSERT INTO integ.DailyAnchor (TenantId, AnchorDate, AnchorSha256, PrevAnchorSha256, TenantRoot, AuditSeq, AuditEntryHash, LeafTotal, BlobPath,
                BlobVersionId, BlobETag, GeneratedAtUtc, Generator)
            VALUES (@tenant, @day, @anchor, @prev, @tenantRoot, @auditSeq, @audit, @leafTotal, @path, NULL, '"0x8DD35A1B2C3D4E5"', SYSUTCDATETIME(),
                'Jornada.Worker/1.0.0');
            INSERT INTO integ.DailyMerkleRoot (TenantId, AnchorDate, EmployerId, LeafCount, MerkleRoot, LeavesBlobPath, LeavesSha256, CreatedAtUtc)
            VALUES (@tenant, @day, @employer, @leafCount, @root, @leaves, @leavesSha, SYSUTCDATETIME());
            """,
            new("@tenant", tenant),
            new("@day", System.Data.SqlDbType.Date) { Value = day.ToDateTime(TimeOnly.MinValue) },
            new("@anchor", AnchorHash(tenant, day)),
            new("@prev", Hash("prev", tenant, day)),
            new("@tenantRoot", AnchorV1.TenantRoot([element], audit)),
            new("@auditSeq", audit.Seq),
            new("@audit", audit.EntryHash.ToArray()),
            new("@leafTotal", element.LeafCount),
            new("@path", TestDatabase.AnchorBlobPath(tenant, day)),
            new("@employer", element.Employer),
            new("@leafCount", element.LeafCount),
            new("@root", element.Root.ToArray()),
            new("@leaves", TestDatabase.LeavesBlobPath(tenant, day, element.Employer)),
            new("@leavesSha", Hash("leaves", element.Employer, day)));
    }

    private protected static byte[] AnchorHash(Guid tenant, DateOnly day) => Hash("anchor", tenant, day);

    private protected static byte[][] Hashes(JsonNode? path) => [.. path!.AsArray().Select(static hash => Convert.FromHexString(hash!.GetValue<string>()))];
}
