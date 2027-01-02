using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Dpa;
using Jornada.ServiceDefaults;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The data processing agreement (PRV-001, 08 §2, BLK-F1-020 part 20c): until a person who administers the tenant accepts the version in force, nobody
/// creates, rehires nor invites a worker (409 <c>DpaNotAccepted</c>), whatever the request names; the acceptance names the version and the hash of the
/// text read, once per version, in the audit log with the signatory masked and the network of the request; and it is of its tenant only.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Dpa = "/api/v1/dpa";

    private protected const string AcceptDpa = "/api/v1/dpa/accept";

    // The gateway in front of the API, so the address of the person who accepts reaches the audit log (06 ENT-AuditEntryNetwork).
    private protected static readonly ClientAddressPolicy DpaGateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);
}

public sealed partial class StructureEndpointsDpaTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task PRV_001_no_worker_is_created_rehired_nor_invited_until_an_administrator_accepts_the_dpa_in_force_once_per_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton(DpaGateway)), dpaAccepted: false);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");

        // Without the acceptance the guard answers first: before the worker of the path or the workers of the body are looked up, so a request that names
        // nobody of the tenant learns nothing more than one that does.
        var unknown = Guid.NewGuid().ToString();
        var refusals = new (string Name, HttpStatusCode Status, JsonObject Body)[]
        {
            Named("create", await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", employer, site, email: "gloria@example.com"))),
            Named("rehire", await SendAsync(hr, HttpMethod.Post, $"{Employees}/{unknown}/rehire", Rehire(employer, site))),
            Named("print", await PrintAsync(hr, unknown)),
        };
        foreach (var (name, status, body) in refusals)
        {
            status.ShouldBe(HttpStatusCode.Conflict, name);
            ((string?)body["code"]).ShouldBe("DpaNotAccepted", name);
        }

        (await SendAsync(admin, HttpMethod.Get, $"{Employees}?limit=50")).Body["items"]!.AsArray().ShouldBeEmpty("nothing was written");

        // The administrator reads the text in force and its hash; nothing accepted yet. Human resources neither read nor accept it (Agreement.Manage).
        var (read, document, _) = await SendAsync(admin, HttpMethod.Get, Dpa);
        read.ShouldBe(HttpStatusCode.OK, document.ToJsonString());
        ((string?)document["version"]).ShouldBe(DpaDocument.Version);
        ((string?)document["contentMarkdown"]).ShouldBe(DpaDocument.Content);
        var hash = (string)document["contentSha256"]!;
        hash.ShouldBe(Convert.ToHexStringLower(DpaDocument.ContentSha256.AsSpan()));
        document["acceptance"].ShouldBeNull();
        (await SendAsync(hr, HttpMethod.Get, Dpa)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, AcceptDpa, Acceptance(DpaDocument.Version, hash))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // What was read must be what is in force: another hash or another version is refused, and the missing fields say which.
        var (stale, staleBody, _) = await SendAsync(admin, HttpMethod.Post, AcceptDpa, Acceptance(DpaDocument.Version, new string('0', 64)));
        stale.ShouldBe(HttpStatusCode.Conflict, staleBody.ToJsonString());
        ((string?)staleBody["code"]).ShouldBe("DpaContentMismatch");
        (await SendAsync(admin, HttpMethod.Post, AcceptDpa, Acceptance("2020-01", hash))).Body["code"]!.GetValue<string>().ShouldBe("DpaContentMismatch");
        var (incomplete, problem, _) = await SendAsync(admin, HttpMethod.Post, AcceptDpa, new JsonObject { ["version"] = DpaDocument.Version });
        incomplete.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ValidationFailed");
        problem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["contentSha256", "signatoryName", "signatoryRole"]);

        // The acceptance (201), and the same version again answers the same acceptance (200) without a second row nor a second entry.
        var (accepted, acceptance) = await AcceptThroughGatewayAsync(admin, Acceptance(DpaDocument.Version, hash.ToUpperInvariant()));
        accepted.ShouldBe(HttpStatusCode.Created, acceptance.ToJsonString());
        ((string?)acceptance["version"], (string?)acceptance["contentSha256"]).ShouldBe((DpaDocument.Version, hash));
        ((string?)acceptance["signatoryName"], (string?)acceptance["signatoryRole"]).ShouldBe(("Laura Méndez Ruiz", "Dirección general"), "trimmed");
        var acceptanceId = (string)acceptance["id"]!;
        var signedBy = (string)acceptance["acceptedByUserId"]!;
        var (again, repeated, _) = await SendAsync(admin, HttpMethod.Post, AcceptDpa, Acceptance(DpaDocument.Version, hash));
        again.ShouldBe(HttpStatusCode.OK, repeated.ToJsonString());
        ((string?)repeated["id"]).ShouldBe(acceptanceId);
        var (_, accepting, _) = await SendAsync(admin, HttpMethod.Get, Dpa);
        ((string?)accepting["acceptance"]!["id"]).ShouldBe(acceptanceId);

        // The audit log: one entry of the acceptance, by the person who signed, with the version and the hash in clear and the name of the signatory only
        // as a digest of the tenant (it is personal), and the network of the request kept beside it (06 ENT-AuditEntryNetwork).
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "DpaAccepted").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorUserId?.ToString("D")).ShouldBe(("DpaAcceptance", acceptanceId, signedBy));
        var changes = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ToDictionary(static change => (string)change!["field"]!, static change => change!.AsObject());
        changes.Keys.Order(StringComparer.Ordinal).ShouldBe(["contentSha256", "dpaVersion", "signatoryName", "signatoryRole"]);
        ((string?)changes["dpaVersion"]["after"], (string?)changes["contentSha256"]["after"]).ShouldBe((DpaDocument.Version, hash));
        ((bool?)changes["signatoryName"]["changed"]).ShouldBe(true);
        changes["signatoryName"].ContainsKey("after").ShouldBeFalse("a personal field never goes in clear");
        audited.ChangesJson!.ShouldNotContain("Laura");
        (await DpaNetworkRowsAsync(identity.Database, audited.Id)).ShouldHaveSingleItem().ShouldBe(IPAddress.Parse("189.203.4.12").GetAddressBytes());

        // Now the same requests go through.
        var (created, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", employer, site, email: "gloria@example.com"));
        created.ShouldBe(HttpStatusCode.Created, worker.ToJsonString());
        var (printed, codes, _) = await PrintAsync(hr, (string)worker["id"]!);
        printed.ShouldBe(HttpStatusCode.OK, codes.ToJsonString());
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{unknown}/rehire", Rehire(employer, site))).Status.ShouldBe(HttpStatusCode.NotFound, "past the guard");

        // The acceptance is of its tenant: tenant B has none, so its human resources are still refused.
        using var otherHr = await PersonInAsync(identity, api, Roles.HrGeneralist, TestDatabase.TenantB.Value);
        var (elsewhere, elsewhereBody, _) = await SendAsync(otherHr, HttpMethod.Post, Employees, Worker("E-001", employer, site, email: "gloria@example.com"));
        elsewhere.ShouldBe(HttpStatusCode.Conflict, elsewhereBody.ToJsonString());
        ((string?)elsewhereBody["code"]).ShouldBe("DpaNotAccepted");

        static (string, HttpStatusCode, JsonObject) Named(string name, (HttpStatusCode Status, JsonObject Body, string? Header) response) =>
            (name, response.Status, response.Body);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Acceptance(string version, string hash) => new()
    {
        ["version"] = version,
        ["contentSha256"] = hash,
        ["signatoryName"] = "  Laura Méndez Ruiz ",
        ["signatoryRole"] = "Dirección general",
    };

    private protected static JsonObject Rehire(string employerId, string workSiteId) => new()
    {
        ["employment"] = new JsonObject
        {
            ["employerId"] = employerId,
            ["employeeNumber"] = "R-001",
            ["hireDate"] = "2026-09-01",
            ["payPeriodFrequency"] = "Weekly",
        },
        ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
    };

    /// <summary>A person with the role in another tenant, with their token for that tenant.</summary>
    private protected static async Task<HttpClient> PersonInAsync(IdentityServer identity, ApiServer api, Role role, Guid tenant)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, tenant);
        await ApiServer.GrantAsync(identity.Database, tenant, user, role.Code, "Tenant");
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenant.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    /// <summary>The acceptance of the dpa as it comes through the gateway, with the address of the person who accepts.</summary>
    private protected static async Task<(HttpStatusCode Status, JsonObject Body)> AcceptThroughGatewayAsync(HttpClient client, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AcceptDpa) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "189.203.4.12, 10.40.0.5");
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    /// <summary>The addresses kept beside an entry of the audit log, read as the owner of the database in tenant A.</summary>
    private protected static async Task<List<byte[]>> DpaNetworkRowsAsync(TestDatabase database, long auditEntryId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IpAddress FROM compl.AuditEntryNetwork WHERE AuditEntryId = @id;";
        command.Parameters.Add(new SqlParameter("@id", auditEntryId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<byte[]> addresses = [];
        while (await reader.ReadAsync(Token))
        {
            addresses.Add((byte[])reader[0]);
        }

        return addresses;
    }
}
