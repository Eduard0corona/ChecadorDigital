using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using LedgerEntryTypes = Jornada.Modules.Integrity.Contracts.Ledger.LedgerEntryTypes;

namespace Jornada.IntegrationTests;

/// <summary>
/// The chain of a worker through the API (BLK-F1-003 part 3b-2; 07 API-Integrity, NRM-012, SEC-006): the pages of <c>GET /integrity/employees/{id}/ledger</c>
/// with the head they are read against, the bytes a verifier recomputes the chain from, and the scope of <c>Integrity.View</c> (07 §2.3: outside it, 404).
/// It lives with the tests of the structure because the scope of a permission is the adscription of the workers those tests create.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Ledger = "/ledger";

    private protected const string IntegrityEmployees = "/api/v1/integrity/employees";
}

public sealed partial class StructureEndpointsLedgerTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task SEC_006_the_chain_of_a_worker_reads_by_pages_up_to_its_head_and_a_verifier_recomputes_it_from_the_bytes_of_the_api()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var site = await SiteAsync(admin, "MTY-01", "19", employer);
        var ana = Guid.Parse(await WorkerIdAsync(admin, Worker("E-001", employer, site, kioskOnly: true)));
        await ChainAsync(api, ana, Guid.Parse(employer), facts: 5);

        // Pages of two, in the order of seq, until the head.
        List<JsonObject> items = [];
        JsonObject? head = null;
        var cursor = (string?)null;
        var pages = 0;
        do
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?limit=2" + (cursor is null ? "" : $"&cursor={cursor}"));
            status.ShouldBe(HttpStatusCode.OK);
            body["employeeId"]!.GetValue<string>().ShouldBe(ana.ToString());
            head = body["head"]!.AsObject();
            items.AddRange(body["items"]!.AsArray().Select(static item => item!.AsObject()));
            cursor = body["nextCursor"]?.GetValue<string>();
            pages++;
        }
        while (cursor is not null);

        pages.ShouldBe(3);
        items.Select(static item => item["seq"]!.GetValue<long>()).ShouldBe([1L, 2L, 3L, 4L, 5L]);
        head!["lastSeq"]!.GetValue<long>().ShouldBe(5);
        head["genesisHash"]!.GetValue<string>().ShouldBe(Convert.ToHexStringLower(LedgerV1.Genesis(TenantA, ana)));
        items[0]["prevHash"]!.GetValue<string>().ShouldBe(head["genesisHash"]!.GetValue<string>(), "the first entry hangs from the genesis");

        // A verifier needs only the bytes, the hashes and the head: the other fields repeat what the bytes say.
        var stored = items.Select(static item => new StoredLedgerEntry(
            item["seq"]!.GetValue<long>(),
            Base64Url.DecodeFromChars(item["canonicalBytes"]!.GetValue<string>()),
            Convert.FromHexString(item["prevHash"]!.GetValue<string>()),
            Convert.FromHexString(item["entryHash"]!.GetValue<string>()))).ToList();
        var verification = ChainVerifier.Verify(TenantA, ana, stored, new ChainHeadDeclaration(5, Convert.FromHexString(head["lastEntryHash"]!.GetValue<string>())));
        verification.IsValid.ShouldBeTrue();
        verification.Count.ShouldBe(5);
        foreach (var item in items)
        {
            var entry = LedgerEntryV1.Parse(Base64Url.DecodeFromChars(item["canonicalBytes"]!.GetValue<string>()));
            entry.Seq.ShouldBe(item["seq"]!.GetValue<long>());
            entry.Type.ShouldBe(item["entryType"]!.GetValue<string>());
            entry.Source.ShouldBe(Guid.Parse(item["sourceId"]!.GetValue<string>()));
            entry.Employer.ShouldBe(Guid.Parse(employer));
            Guid.Parse(item["employerId"]!.GetValue<string>()).ShouldBe(entry.Employer, "the employer of the response is the one of the bytes");
            item["fingerprint"]!.GetValue<string>().ShouldBe(LedgerV1.Fingerprint(Convert.FromHexString(item["entryHash"]!.GetValue<string>())));
            item["recordedAt"]!.GetValue<string>().ShouldBe(entry.RecordedAt, "the instant of the response is the one of the bytes, truncated the same way");
        }

        // A range, inclusive, and a range that ends beyond the head stops at the head.
        var (_, range, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?fromSeq=2&toSeq=3");
        range["items"]!.AsArray().Select(static item => item!["seq"]!.GetValue<long>()).ShouldBe([2L, 3L]);
        range["nextCursor"].ShouldBeNull();
        var (_, beyond, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?fromSeq=4&toSeq=900");
        beyond["items"]!.AsArray().Select(static item => item!["seq"]!.GetValue<long>()).ShouldBe([4L, 5L]);
        var (_, past, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?fromSeq=6");
        past["items"]!.AsArray().ShouldBeEmpty();
        past["head"]!["lastSeq"]!.GetValue<long>().ShouldBe(5);
    }

    [Fact]
    public async Task The_query_of_a_chain_refuses_a_range_a_page_or_a_cursor_it_cannot_read_and_a_cursor_of_another_query()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var site = await SiteAsync(admin, "MTY-01", "19", employer);
        var ana = Guid.Parse(await WorkerIdAsync(admin, Worker("E-001", employer, site, kioskOnly: true)));
        var bruno = Guid.Parse(await WorkerIdAsync(admin, Worker("E-002", employer, site, kioskOnly: true)));
        await ChainAsync(api, ana, Guid.Parse(employer), facts: 3);
        await ChainAsync(api, bruno, Guid.Parse(employer), facts: 3);

        foreach (var (query, field) in new[]
        {
            ("fromSeq=0", "fromSeq"),
            ("toSeq=0", "toSeq"),
            ("fromSeq=3&toSeq=2", "toSeq"),
            ("limit=0", "limit"),
            ("limit=201", "limit"),
            ("cursor=not-a-cursor", "cursor"),
        })
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?{query}");
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            body["code"]!.GetValue<string>().ShouldBe("ValidationFailed", query);
            body["errors"]!.AsObject().Select(static error => error.Key).ShouldContain(field, query);
        }

        // The cursor of the first page of Ana: valid for the same query, refused for another range or for another worker.
        var (_, first, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?limit=1");
        var cursor = first["nextCursor"]!.GetValue<string>();
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?limit=1&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?fromSeq=1&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{bruno}{Ledger}?limit=1&cursor={cursor}")).Status
            .ShouldBe(HttpStatusCode.BadRequest, "a cursor of the chain of another worker");

        // The cursor is not signed (NameCursor): one made by hand starts where it says, and one at the last position a seq can hold is refused instead of
        // wrapping around to the first entry.
        var filters = $"employeeId={ana:D}&fromSeq=&toSeq=";
        var (handmadeStatus, handmade, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?cursor={new NameCursor("2", ana).Encode(filters)}");
        handmadeStatus.ShouldBe(HttpStatusCode.OK);
        handmade["items"]!.AsArray().Select(static item => item!["seq"]!.GetValue<long>()).ShouldBe([3L]);
        var last = new NameCursor(long.MaxValue.ToString(CultureInfo.InvariantCulture), ana).Encode(filters);
        var (lastStatus, refused, _) = await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}?cursor={last}");
        lastStatus.ShouldBe(HttpStatusCode.BadRequest, "a cursor that names no next position");
        refused["errors"]!.AsObject().Select(static error => error.Key).ShouldContain("cursor");
    }

    [Fact]
    public async Task A_chain_out_of_the_scope_of_integrity_view_or_that_does_not_exist_yet_is_not_found_and_without_the_permission_the_answer_is_403()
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
        await ChainAsync(api, ana, Guid.Parse(employer), facts: 1);
        await ChainAsync(api, bruno, Guid.Parse(employer), facts: 1);

        // HR and the auditor of Monterrey read the chain of Ana; Bruno, of Guadalajara, does not exist for them (07 §2.3), as no worker of another tenant does.
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(monterrey));
        using var auditor = await PersonAsync(identity, api, Roles.Auditor, "WorkSite", Guid.Parse(monterrey));
        foreach (var caller in new[] { hr, auditor })
        {
            (await SendAsync(caller, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}")).Status.ShouldBe(HttpStatusCode.OK);
            var (status, body, _) = await SendAsync(caller, HttpMethod.Get, $"{IntegrityEmployees}/{bruno}{Ledger}");
            status.ShouldBe(HttpStatusCode.NotFound);
            body["code"]!.GetValue<string>().ShouldBe("NotFound");
        }

        // The administrator reaches the whole tenant: Bruno's chain, but not one that does not exist yet (Carla before her first fact) nor a made-up id.
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{bruno}{Ledger}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{carla}{Ledger}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{IntegrityEmployees}/{Guid.CreateVersion7()}{Ledger}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Payroll does not hold Integrity.View (07 §2.3): 403 before anything is read.
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        (await SendAsync(payroll, HttpMethod.Get, $"{IntegrityEmployees}/{ana}{Ledger}")).Status.ShouldBe(HttpStatusCode.Forbidden);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Chains <paramref name="facts"/> punches of a worker of tenant A, each in its own command, as the modules that record facts do.</summary>
    private protected static async Task ChainAsync(ApiServer api, Guid employee, Guid employer, int facts)
    {
        for (var index = 0; index < facts; index++)
        {
            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
            var fact = new LedgerFact(EmployeeId.From(employee), employer, LedgerEntryTypes.PunchRecorded, Guid.CreateVersion7(), new JsonObject { ["n"] = index });
            var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<int>(
                async cancellationToken =>
                {
                    await ledger.AppendAsync(fact, cancellationToken);
                    return 1;
                },
                Token);
            result.IsSuccess.ShouldBeTrue();
        }
    }
}
