using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.ServiceDefaults;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The allowed ranges of a web punch through the API (BLK-F1-007 part 7b; RF-VER-009, 05 §7.6, 07 <c>/allowed-ip-ranges</c>): real tokens of
/// Jornada.Identity, the endpoints of the Organization module in Jornada.Api, the recent authentication of the changes, the constraints of
/// <c>org.AllowedIpRange</c>, its isolation by tenant and the audit log.
/// </summary>
public sealed class AllowedIpRangeEndpointsTests(SqlServerFixture sql)
{
    private const string Ranges = "/api/v1/allowed-ip-ranges";

    private const string AddressJson =
        """{"street":"Calle Uno","exteriorNumber":"1","neighborhood":"Centro","postalCode":"06000","municipality":"Cuauhtemoc","stateCode":"09"}""";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_VER_009_an_administrator_adds_the_networks_of_the_organization_and_of_a_work_site_and_deactivates_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        using (admin)
        using (hr)
        {
            // The office of RF-VER-009 CA1, at its work site; kept and answered in its canonical text, with its family.
            var office = await SendAsync(admin, HttpMethod.Post, Ranges, Draft(" 201.150.10.0/24 ", "Oficina piso 3", "WorkSite", site, "2027-01-01"));
            office.Status.ShouldBe(HttpStatusCode.Created, office.Body.ToJsonString());
            var officeId = (string)office.Body["id"]!;
            office.Location.ShouldBe($"{Ranges}/{officeId}");
            office.Etag.ShouldBe((string?)office.Body["etag"]);
            ((string?)office.Body["cidr"]).ShouldBe("201.150.10.0/24");
            ((int)office.Body["family"]!).ShouldBe(4);
            ((string?)office.Body["scopeType"]).ShouldBe("WorkSite");
            ((string?)office.Body["scopeId"]).ShouldBe(site.ToString());
            ((string?)office.Body["label"]).ShouldBe("Oficina piso 3");
            ((string?)office.Body["validFrom"]).ShouldBe("2027-01-01");
            office.Body["validTo"].ShouldBeNull();
            ((string?)office.Body["status"]).ShouldBe("Active");

            // The whole organization, in IPv6, with an end.
            var vpn = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("2001:DB8:10::/48", "VPN corporativa", "Tenant", null, "2027-01-01", "2028-01-01"));
            vpn.Status.ShouldBe(HttpStatusCode.Created, vpn.Body.ToJsonString());
            ((string?)vpn.Body["cidr"]).ShouldBe("2001:db8:10::/48");
            ((int)vpn.Body["family"]!).ShouldBe(6);
            vpn.Body["scopeId"].ShouldBeNull();
            ((string?)vpn.Body["validTo"]).ShouldBe("2028-01-01");

            // The row keeps the first and the last address of the network, for the search by range of 06.
            await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
            await using (var read = connection.CreateCommand())
            {
                read.CommandText = "SELECT Family, RangeStart, RangeEnd FROM org.AllowedIpRange WHERE Id = @id;";
                read.Parameters.AddWithValue("@id", Guid.Parse(officeId));
                await using var reader = await read.ExecuteReaderAsync(Token);
                (await reader.ReadAsync(Token)).ShouldBeTrue();
                reader.GetByte(0).ShouldBe((byte)4);
                ((byte[])reader[1]).ShouldBe(new byte[] { 201, 150, 10, 0 });
                ((byte[])reader[2]).ShouldBe(new byte[] { 201, 150, 10, 255 });
            }

            // Human resources read the ranges (Organization.View) and do not write them (AllowedIpRange.Manage is the administrator's).
            var list = await SendAsync(hr, HttpMethod.Get, $"{Ranges}?limit=1");
            list.Status.ShouldBe(HttpStatusCode.OK, list.Body.ToJsonString());
            ((string?)list.Body["items"]!.AsArray().ShouldHaveSingleItem()!["label"]).ShouldBe("Oficina piso 3", "by label");
            var next = await SendAsync(hr, HttpMethod.Get, $"{Ranges}?limit=1&cursor={Uri.EscapeDataString((string)list.Body["nextCursor"]!)}");
            ((string?)next.Body["items"]!.AsArray().ShouldHaveSingleItem()!["label"]).ShouldBe("VPN corporativa");
            next.Body["nextCursor"].ShouldBeNull();
            var ofSite = await SendAsync(hr, HttpMethod.Get, $"{Ranges}?scopeType=WorkSite&scopeId={site}");
            ofSite.Body["items"]!.AsArray().Select(static item => (string?)item!["id"]).ShouldBe([officeId]);
            var ofTenant = await SendAsync(hr, HttpMethod.Get, $"{Ranges}?scopeType=Tenant");
            ofTenant.Body["items"]!.AsArray().Select(static item => (string?)item!["id"]).ShouldBe([(string?)vpn.Body["id"]]);
            (await SendAsync(hr, HttpMethod.Post, Ranges, Draft("198.51.100.0/24", "Otra", "Tenant", null, "2027-01-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(hr, HttpMethod.Post, $"{Ranges}/{officeId}/deactivate", ifMatch: office.Etag)).Status.ShouldBe(HttpStatusCode.Forbidden);

            // The same network active at the same level in a crossing period is a 409; at another level, or after the end of the other one, it is not.
            var again = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("201.150.10.0/24", "Oficina otra vez", "WorkSite", site, "2027-06-01"));
            again.Status.ShouldBe(HttpStatusCode.Conflict, again.Body.ToJsonString());
            ((string?)again.Body["code"]).ShouldBe("DuplicateAllowedIpRange");
            again.Body.ToJsonString().ShouldNotContain("Oficina piso 3", Case.Sensitive, "the other row is not repeated");
            (await SendAsync(admin, HttpMethod.Post, Ranges, Draft("201.150.10.0/24", "Toda la empresa", "Tenant", null, "2027-01-01"))).Status
                .ShouldBe(HttpStatusCode.Created);
            (await SendAsync(admin, HttpMethod.Post, Ranges, Draft("2001:db8:10::/48", "VPN 2028", "Tenant", null, "2028-01-01"))).Status
                .ShouldBe(HttpStatusCode.Created, "[ValidFrom, ValidTo): the old one no longer counts on 2028-01-01");

            // Deactivation on the version read: a stale or absent If-Match is refused first; a second one answers the same range.
            (await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{officeId}/deactivate")).Status.ShouldBe((HttpStatusCode)428);
            var stale = await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{officeId}/deactivate", ifMatch: "\"AAAAAAAAAAA\"");
            stale.Status.ShouldBe(HttpStatusCode.PreconditionFailed, stale.Body.ToJsonString());
            var off = await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{officeId}/deactivate", ifMatch: office.Etag);
            off.Status.ShouldBe(HttpStatusCode.OK, off.Body.ToJsonString());
            ((string?)off.Body["status"]).ShouldBe("Inactive");
            ((string?)off.Body["cidr"]).ShouldBe("201.150.10.0/24", "it keeps its text");
            off.Etag.ShouldNotBe(office.Etag);
            var twice = await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{officeId}/deactivate", ifMatch: office.Etag);
            twice.Status.ShouldBe(HttpStatusCode.OK, "already applied (RFC 9110 §13.1.1)");
            twice.Etag.ShouldBe(off.Etag);
            (await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{Guid.CreateVersion7()}/deactivate", ifMatch: office.Etag)).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(hr, HttpMethod.Get, $"{Ranges}?status=Inactive")).Body["items"]!.AsArray().Select(static item => (string?)item!["id"])
                .ShouldBe([officeId]);

            // Once inactive, the same network may be added again at its work site.
            (await SendAsync(admin, HttpMethod.Post, Ranges, Draft("201.150.10.0/24", "Oficina piso 3", "WorkSite", site, "2027-06-01"))).Status
                .ShouldBe(HttpStatusCode.Created);

            // Each change is in the audit log with the network and its level; the refused ones record nothing.
            var rows = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
                .Where(static row => row.EntityType == "AllowedIpRange").ToList();
            rows.Select(static row => (row.Action, row.ActorRole)).ShouldBe(
            [
                ("AllowedIpRangeCreated", "TenantAdmin"),
                ("AllowedIpRangeCreated", "TenantAdmin"),
                ("AllowedIpRangeCreated", "TenantAdmin"),
                ("AllowedIpRangeCreated", "TenantAdmin"),
                ("AllowedIpRangeDeactivated", "TenantAdmin"),
                ("AllowedIpRangeCreated", "TenantAdmin"),
            ]);
            rows[0].ActorUserId.ShouldBe(adminId);
            rows[0].EntityId.ShouldBe(officeId);
            var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            created.Select(static change => (string)change!["field"]!).ShouldBe(["scopeType", "scopeId", "cidr", "label", "validFrom", "status"]);
            ((string?)created[2]!["after"]).ShouldBe("201.150.10.0/24");
            var deactivated = JsonNode.Parse(rows[4].ChangesJson!)!.AsArray();
            deactivated.Select(static change => (string)change!["field"]!).ShouldBe(["status"]);
        }
    }

    [Fact]
    public async Task RF_VER_009_a_range_is_refused_with_the_reason_of_each_field()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var inactive = await WorkSiteAsync(identity, TenantA, "Inactive");
        var other = await WorkSiteAsync(identity, TestDatabase.TenantB.Value, "Active");
        using (admin)
        {
            // Bits after the prefix (a typo, not a wider network), a blank label, a level that is not one, and dates that are not a period.
            var refused = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("201.150.10.45/24", " ", "Building", null, "2027-02-30", null));
            refused.Status.ShouldBe(HttpStatusCode.BadRequest, refused.Body.ToJsonString());
            ((string?)refused.Body["code"]).ShouldBe("ValidationFailed");
            var errors = refused.Body["errors"]!.AsObject();
            errors.Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["cidr", "label", "scopeType", "validFrom"]);
            ((string)errors["cidr"]![0]!).ShouldContain("201.150.10.0");

            var wide = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("0.0.0.0/0", "Todo", "Tenant", Guid.CreateVersion7(), "2027-01-01", "2027-01-01"));
            wide.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["cidr", "scopeId", "validTo"]);
            var noSite = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("198.51.100.0/24", "Sin centro", "WorkSite", null, "2027-01-01"));
            noSite.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["scopeId"]);

            // A work site that is not of the organization is not found, whatever tenant it is of; an inactive one takes no new range.
            (await SendAsync(admin, HttpMethod.Post, Ranges, Draft("198.51.100.0/24", "Ajeno", "WorkSite", other, "2027-01-01"))).Status
                .ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(admin, HttpMethod.Post, Ranges, Draft("198.51.100.0/24", "Ninguno", "WorkSite", Guid.CreateVersion7(), "2027-01-01"))).Status
                .ShouldBe(HttpStatusCode.NotFound);
            // The list of the ranges of one such work site is not found either: it never answers an empty page for an id of another tenant.
            (await SendAsync(admin, HttpMethod.Get, $"{Ranges}?scopeType=WorkSite&scopeId={other}")).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(admin, HttpMethod.Get, $"{Ranges}?scopeId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
            var closed = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("198.51.100.0/24", "Cerrado", "WorkSite", inactive, "2027-01-01"));
            closed.Status.ShouldBe(HttpStatusCode.Conflict, closed.Body.ToJsonString());
            ((string?)closed.Body["code"]).ShouldBe("ReferenceInactive");

            // The filters of the list are checked too.
            var filter = await SendAsync(admin, HttpMethod.Get, $"{Ranges}?scopeType=Tenant&scopeId={Guid.CreateVersion7()}&status=Closed");
            filter.Status.ShouldBe(HttpStatusCode.BadRequest, filter.Body.ToJsonString());
            filter.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["scopeId", "status"]);

            // The table keeps each row one network, whatever writes it.
            await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
            // An IPv6 row with addresses of 4 bytes, a level and its work site that disagree, a family that is not one, an empty period (the range would
            // never count, and the period decides whether a web punch matches it), and a status and a level that are not ones. Each row breaks one CHECK.
            foreach (var (values, constraint) in new[]
            {
                ("'Tenant', NULL, 6, 0xC9960A00, 0xC9960AFF, NULL, 'Active'", "CK_AllowedIpRange_Range"),
                ("'Tenant', NEWID(), 4, 0xC9960A00, 0xC9960AFF, NULL, 'Active'", "CK_AllowedIpRange_ScopeId"),
                ("'WorkSite', NULL, 4, 0xC9960A00, 0xC9960AFF, NULL, 'Active'", "CK_AllowedIpRange_ScopeId"),
                ("'Tenant', NULL, 5, 0xC9960A00, 0xC9960AFF, NULL, 'Active'", "CK_AllowedIpRange_Family"),
                ("'Tenant', NULL, 4, 0xC9960A00, 0xC9960AFF, '2027-01-01', 'Active'", "CK_AllowedIpRange_Validity"),
                ("'Tenant', NULL, 4, 0xC9960A00, 0xC9960AFF, NULL, 'Closed'", "CK_AllowedIpRange_Status"),
                ("'Building', NEWID(), 4, 0xC9960A00, 0xC9960AFF, NULL, 'Active'", "CK_AllowedIpRange_ScopeType"),
            })
            {
                await using var insert = connection.CreateCommand();
                insert.CommandText = $"""
                    INSERT INTO org.AllowedIpRange (Id, TenantId, ScopeType, ScopeId, Family, RangeStart, RangeEnd, ValidTo, Status, Cidr, Label, ValidFrom)
                    VALUES (NEWID(), @tenant, {values}, '201.150.10.0/24', N'Fila', '2027-01-01');
                    """;
                insert.Parameters.AddWithValue("@tenant", TenantA);
                (await Should.ThrowAsync<SqlException>(() => insert.ExecuteNonQueryAsync(Token))).Message.ShouldContain(constraint, Case.Sensitive, values);
            }

            await using var reversed = connection.CreateCommand();
            reversed.CommandText = """
                INSERT INTO org.AllowedIpRange (Id, TenantId, ScopeType, Family, RangeStart, RangeEnd, Cidr, Label, ValidFrom, ValidTo, Status)
                VALUES (NEWID(), @tenant, 'Tenant', 4, 0xC9960AFF, 0xC9960A00, '201.150.10.0/24', N'Fila', '2027-01-01', NULL, 'Active');
                """;
            reversed.Parameters.AddWithValue("@tenant", TenantA);
            (await Should.ThrowAsync<SqlException>(() => reversed.ExecuteNonQueryAsync(Token))).Message.ShouldContain("CK_AllowedIpRange_Range");
        }
    }

    [Fact]
    public async Task SEC_003_the_ranges_of_another_tenant_are_neither_listed_nor_deactivated()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        using (admin)
        {
            var (foreign, etag) = await RangeAsync(identity, TestDatabase.TenantB.Value);
            var list = await SendAsync(admin, HttpMethod.Get, Ranges);
            list.Body["items"]!.AsArray().Select(static item => (string?)item!["id"]).ShouldNotContain(foreign.ToString());
            (await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{foreign}/deactivate", ifMatch: etag)).Status.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task SEC_024_writing_a_range_needs_an_authentication_of_the_last_ten_minutes_and_reading_them_does_not()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, now);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.TenantAdmin.Code);
        var token = await TokenAsync(identity, user);
        using var fresh = api.CreateClient(token);
        var created = await SendAsync(fresh, HttpMethod.Post, Ranges, Draft("201.150.10.0/24", "Oficina", "Tenant", null, "2027-01-01"));
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var id = (string)created.Body["id"]!;

        await using var later = await StartAtAsync(identity, now + Duration.FromMinutes(11));
        using var stale = later.CreateClient(token);
        var refused = await SendAsync(stale, HttpMethod.Post, Ranges, Draft("198.51.100.0/24", "Otra", "Tenant", null, "2027-01-01"));
        refused.Status.ShouldBe(HttpStatusCode.Unauthorized, refused.Body.ToJsonString());
        ((string?)refused.Body["code"]).ShouldBe("ReauthenticationRequired");
        var off = await SendAsync(stale, HttpMethod.Post, $"{Ranges}/{id}/deactivate", ifMatch: created.Etag);
        off.Status.ShouldBe(HttpStatusCode.Unauthorized, off.Body.ToJsonString());
        ((string?)off.Body["code"]).ShouldBe("ReauthenticationRequired");
        (await SendAsync(stale, HttpMethod.Get, Ranges)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("TST", "TST-064")]
    public async Task RF_VER_009_the_current_address_is_the_one_a_web_punch_from_here_would_have_with_the_active_ranges_that_hold_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        string office, corporate, vpn;
        using (admin)
        {
            office = await CreatedIdAsync(admin, Draft("201.150.10.0/24", "Oficina piso 3", "WorkSite", site, "2027-01-01"));
            corporate = await CreatedIdAsync(admin, Draft("201.150.0.0/16", "Red corporativa", "Tenant", null, "2027-01-01", "2028-01-01"));
            vpn = await CreatedIdAsync(admin, Draft("2001:db8:10::/48", "VPN corporativa", "Tenant", null, "2027-01-01"));
            await CreatedIdAsync(admin, Draft("198.51.100.0/24", "Sucursal", "Tenant", null, "2027-01-01"));
            var old = await SendAsync(admin, HttpMethod.Post, Ranges, Draft("201.150.10.0/25", "Oficina anterior", "Tenant", null, "2026-01-01"));
            old.Status.ShouldBe(HttpStatusCode.Created, old.Body.ToJsonString());
            (await SendAsync(admin, HttpMethod.Post, $"{Ranges}/{(string)old.Body["id"]!}/deactivate", ifMatch: old.Etag)).Status.ShouldBe(HttpStatusCode.OK);

            // Without a trusted front end (TestServer has no connection address), the server cannot tell who calls, and says so.
            var unknown = await CurrentAddressAsync(admin, "201.150.10.45");
            unknown.Status.ShouldBe(HttpStatusCode.OK, unknown.Body.ToJsonString());
            unknown.Body.ToJsonString().ShouldBe("""{"address":null,"matches":[]}""");
        }

        // Behind Application Gateway (ADR-IMP-001), the address is the one the gateway appended, whatever the browser wrote before it (SEC-020).
        await using var gateway = await ApiServer.StartAsync(identity, static services =>
            services.Replace(ServiceDescriptor.Singleton(new ClientAddressPolicy(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]))));
        await RangeAsync(identity, TestDatabase.TenantB.Value);
        var (hr, _) = await PersonAsync(identity, gateway, Roles.HrGeneralist);
        using (hr)
        {
            // From the office: the range of the work site first, the one a web punch of a worker of that site would name, then the wider one of the
            // organization, with its days; never the deactivated one.
            var fromOffice = await CurrentAddressAsync(hr, "203.0.113.9, 201.150.10.45, 10.40.0.5");
            fromOffice.Status.ShouldBe(HttpStatusCode.OK, fromOffice.Body.ToJsonString());
            fromOffice.CacheControl.ShouldBe("no-store", "the address of a person is not kept by any cache");
            ((string?)fromOffice.Body["address"]).ShouldBe("201.150.10.45");
            Ids(fromOffice.Body).ShouldBe([office, corporate]);
            ((string?)fromOffice.Body["matches"]![1]!["validTo"]).ShouldBe("2028-01-01");

            // IPv6 in its canonical text, and its own family only.
            var fromVpn = await CurrentAddressAsync(hr, "2001:DB8:10:0::7, 10.40.0.5");
            ((string?)fromVpn.Body["address"]).ShouldBe("2001:db8:10::7");
            Ids(fromVpn.Body).ShouldBe([vpn]);

            // From another network no range holds it, and the range of another tenant that would hold it is not even read (RLS).
            var elsewhere = await CurrentAddressAsync(hr, "203.0.113.9, 10.40.0.5");
            ((string?)elsewhere.Body["address"]).ShouldBe("203.0.113.9");
            Ids(elsewhere.Body).ShouldBeEmpty();
        }
    }

    private static JsonObject Draft(string cidr, string label, string scopeType, Guid? scopeId, string validFrom, string? validTo = null)
    {
        var draft = new JsonObject { ["cidr"] = cidr, ["label"] = label, ["scopeType"] = scopeType, ["validFrom"] = validFrom };
        if (scopeId is not null)
        {
            draft["scopeId"] = scopeId.Value.ToString();
        }

        if (validTo is not null)
        {
            draft["validTo"] = validTo;
        }

        return draft;
    }

    /// <summary>A work site of a tenant, written as its owner (through RLS).</summary>
    private static async Task<Guid> WorkSiteAsync(IdentityServer identity, Guid tenant, string status)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await identity.Database.OpenAsync(SharedKernel.TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@id, @tenant, @code, N'Oficina', 'Office', @address, 'America/Mexico_City', @status);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@code", "IP-" + id.ToString("N")[..12].ToUpperInvariant());
        command.Parameters.AddWithValue("@address", AddressJson);
        command.Parameters.AddWithValue("@status", status);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>An active range of the whole of a tenant, with its ETag.</summary>
    private static async Task<(Guid Id, string Etag)> RangeAsync(IdentityServer identity, Guid tenant)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await identity.Database.OpenAsync(SharedKernel.TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.AllowedIpRange (Id, TenantId, ScopeType, Cidr, Family, RangeStart, RangeEnd, Label, ValidFrom, Status)
            OUTPUT inserted.RowVersion
            VALUES (@id, @tenant, 'Tenant', '203.0.113.0/24', 4, 0xCB007100, 0xCB0071FF, N'Ajeno', '2027-01-01', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant);
        var version = (byte[])(await command.ExecuteScalarAsync(Token))!;
        return (id, Infrastructure.Http.EntityTags.Format(version));
    }

    private static async Task<string> CreatedIdAsync(HttpClient admin, JsonObject draft)
    {
        var created = await SendAsync(admin, HttpMethod.Post, Ranges, draft);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        return (string)created.Body["id"]!;
    }

    /// <summary><c>GET /allowed-ip-ranges/current-address</c>, with <paramref name="forwardedFor"/> as the front end of App Service hands it over.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> CurrentAddressAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Ranges}/current-address");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    private static string[] Ids(JsonObject body) => [.. body["matches"]!.AsArray().Select(static range => (string)range!["id"]!)];

    private static Task<ApiServer> StartAtAsync(IdentityServer identity, Instant now) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now))));

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return tokens.AccessToken!;
    }

    private static async Task<(HttpClient Client, Guid Person)> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code);
        return (api.CreateClient(await TokenAsync(identity, user)), user);
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>) and returns its status, body, <c>Location</c> and <c>ETag</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location, string? Etag)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.ToString(), response.Headers.ETag?.ToString());
    }

    /// <summary>A clock stopped at one instant, for the age of the authentication.</summary>
    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
