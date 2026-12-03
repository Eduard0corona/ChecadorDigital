using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform.Tenants;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The tenants of the platform (BLK-F1-002 part 2f; 06 ENT-Tenant, 07 API-Platform <c>/platform/tenants</c>, RF-PLT-001 assisted onboarding): real tokens
/// of Jornada.Identity, the endpoints of the Platform module in Jornada.Api, the table <c>plat.Tenant</c> of 06 §10.1 and its permissions in
/// <c>060_platform.sql</c>. The roles of the platform come from <see cref="PlatformPeople"/> (the realm of RF-PLT-006 is not built yet).
/// </summary>
public sealed class TenantEndpointsTests(SqlServerFixture sql)
{
    private const string Tenants = "/api/v1/platform/tenants";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_assisted_onboarding_creates_an_active_tenant_in_mexico_central_with_a_free_short_code_and_the_name_of_its_kek()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (admin)
        {
            var key = Guid.NewGuid().ToString();
            var draft = new { displayName = "Comercializadora del Norte", defaultTimeZone = "America/Monterrey" };
            var (status, location, created) = await CreateAsync(admin, draft, key);
            status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
            var id = Guid.Parse((string)created["id"]!);
            location.ShouldBe($"{Tenants}/{id}");
            ((string?)created["displayName"]).ShouldBe("Comercializadora del Norte");
            ((string?)created["status"]).ShouldBe("Active", "a client with a contract starts active, without a trial");
            ((string?)created["trialEndsAt"]).ShouldBeNull();
            ((string?)created["defaultTimeZone"]).ShouldBe("America/Monterrey");
            ((string?)created["dataRegion"]).ShouldBe("mexicocentral", "D12: the data of a tenant lives in Mexico Central");
            ((string?)created["kekKeyName"]).ShouldBe(TenantKekNames.Of(TenantId.From(id)), "the key that wraps the data keys of the tenant (ADR-004)");
            ((string?)created["kekStatus"]).ShouldBe("Active");
            var shortCode = (string)created["shortCode"]!;
            shortCode.ShouldMatch("^[0-9A-HJKMNP-TV-Z]{4}$", "four characters of the alphabet of Crockford");
            DateTimeOffset.Parse((string)created["createdAt"]!, System.Globalization.CultureInfo.InvariantCulture).Offset.ShouldBe(TimeSpan.Zero);

            var (read, detail) = await GetAsync(admin, location!);
            read.ShouldBe(HttpStatusCode.OK);
            detail.ToJsonString().ShouldBe(created.ToJsonString());

            // The same key of idempotency answers the same tenant and creates no other one.
            var (again, _, replay) = await CreateAsync(admin, draft, key);
            again.ShouldBe(HttpStatusCode.Created);
            ((string?)replay["id"]).ShouldBe(id.ToString());

            // Without a zone, the default of 06 §10.1; the short code of the first tenant is taken, so the second one gets another.
            var (secondStatus, _, second) = await CreateAsync(admin, new { displayName = "Servicios del Sureste" }, Guid.NewGuid().ToString());
            secondStatus.ShouldBe(HttpStatusCode.Created, second.ToJsonString());
            ((string?)second["defaultTimeZone"]).ShouldBe("America/Mexico_City");
            ((string?)second["shortCode"]).ShouldNotBe(shortCode);

            await using var connection = await identity.Database.OpenAsync();
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant;")).ShouldBe(2);
            (await ScalarAsync(connection, $"SELECT COUNT(*) FROM plat.Tenant WHERE Id = '{id}' AND ShortCode = '{shortCode}' AND Status = 'Active' AND KekStatus = 'Active';"))
                .ShouldBe(1);
        }
    }

    [Fact]
    public async Task A_short_code_already_taken_is_drawn_again_and_the_tenant_gets_the_first_free_one()
    {
        var codes = new ScriptedShortCodes("K7Q2", "K7Q2", "M4XZ");
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity, codes.Replace);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (admin)
        {
            var (firstStatus, _, first) = await CreateAsync(admin, new { displayName = "Comercializadora del Norte" }, Guid.NewGuid().ToString());
            firstStatus.ShouldBe(HttpStatusCode.Created, first.ToJsonString());
            ((string?)first["shortCode"]).ShouldBe("K7Q2");

            // The second onboarding draws the code of the first one, sees it taken in plat.Tenant and draws again.
            var (secondStatus, _, second) = await CreateAsync(admin, new { displayName = "Servicios del Sureste" }, Guid.NewGuid().ToString());
            secondStatus.ShouldBe(HttpStatusCode.Created, second.ToJsonString());
            ((string?)second["shortCode"]).ShouldBe("M4XZ", "the first free candidate, never the taken one");
            codes.Draws.ShouldBe(3);

            await using var connection = await identity.Database.OpenAsync();
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant WHERE ShortCode IN ('K7Q2', 'M4XZ');")).ShouldBe(2);
        }
    }

    [Fact]
    public async Task When_every_try_draws_a_taken_short_code_the_onboarding_fails_without_writing_a_tenant()
    {
        var codes = new ScriptedShortCodes("K7Q2");
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity, codes.Replace);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (admin)
        {
            (await CreateAsync(admin, new { displayName = "Comercializadora del Norte" }, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.Created);

            var (status, location, problem) = await CreateAsync(admin, new { displayName = "Servicios del Sureste" }, Guid.NewGuid().ToString());
            status.ShouldBe(HttpStatusCode.InternalServerError, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("InternalError");
            location.ShouldBeNull();
            codes.Draws.ShouldBe(1 + CreateTenantHandler.MaxShortCodeTries, "the first onboarding drew once; the second one tried every time and stopped");

            await using var connection = await identity.Database.OpenAsync();
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant;")).ShouldBe(1, "the failed onboarding wrote nothing");
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant WHERE DisplayName = N'Servicios del Sureste';")).ShouldBe(0);
        }
    }

    [Fact]
    public async Task A_tenant_needs_a_commercial_name_and_a_zone_of_mexico()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (admin)
        {
            foreach (var (draft, field) in new (object Draft, string Field)[]
            {
                (new { displayName = (string?)null }, "displayName"),
                (new { displayName = "  " }, "displayName"),
                (new { displayName = " Comercializadora" }, "displayName"),
                (new { displayName = new string('a', 201) }, "displayName"),
                (new { displayName = "Comercializadora", defaultTimeZone = "Europe/Madrid" }, "defaultTimeZone"),
                (new { displayName = "Comercializadora", defaultTimeZone = "america/mexico_city" }, "defaultTimeZone"),
                (new { displayName = "Comercializadora", defaultTimeZone = "Etc/GMT+6" }, "defaultTimeZone"),
            })
            {
                var (status, _, body) = await CreateAsync(admin, draft, Guid.NewGuid().ToString());
                status.ShouldBe(HttpStatusCode.BadRequest, body.ToJsonString());
                body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], body.ToJsonString());
            }

            (await CreateAsync(admin, new { displayName = new string('a', 200), defaultTimeZone = "America/Tijuana" }, Guid.NewGuid().ToString())).Status
                .ShouldBe(HttpStatusCode.Created, "200 characters and a zone of Mexico");
            await using var connection = await identity.Database.OpenAsync();
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant;")).ShouldBe(1, "nothing refused was written");
        }
    }

    [Fact]
    public async Task The_list_goes_by_commercial_name_in_pages_and_refuses_a_page_out_of_bounds_or_a_cursor_that_does_not_decode()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (admin)
        {
            foreach (var name in new[] { "Zapatería Central", "Abarrotes del Bajío", "Maquiladora del Golfo" })
            {
                (await CreateAsync(admin, new { displayName = name }, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.Created);
            }

            var (firstStatus, first) = await GetAsync(admin, $"{Tenants}?limit=2");
            firstStatus.ShouldBe(HttpStatusCode.OK);
            Names(first).ShouldBe(["Abarrotes del Bajío", "Maquiladora del Golfo"]);
            var cursor = (string)first["nextCursor"]!;

            var (_, second) = await GetAsync(admin, $"{Tenants}?limit=2&cursor={Uri.EscapeDataString(cursor)}");
            Names(second).ShouldBe(["Zapatería Central"]);
            second["nextCursor"].ShouldBeNull();

            var (_, all) = await GetAsync(admin, Tenants);
            Names(all).ShouldBe(["Abarrotes del Bajío", "Maquiladora del Golfo", "Zapatería Central"], "50 by default");

            var (invalid, invalidBody) = await GetAsync(admin, $"{Tenants}?limit=0&cursor=no-es-un-cursor");
            invalid.ShouldBe(HttpStatusCode.BadRequest);
            invalidBody["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["cursor", "limit"]);
            (await GetAsync(admin, $"{Tenants}?limit=201")).Status.ShouldBe(HttpStatusCode.BadRequest);
        }

        static List<string> Names(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string)item!["displayName"]!)];
    }

    [Fact]
    [Trait("SEC", "SEC-028")]
    public async Task SEC_028_only_the_platform_sees_the_tenants_and_only_its_administrator_creates_them()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, support) = await platform.PersonAsync(identity, api, Roles.PlatformSupport);
        var tenantAdminId = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(tenantAdminId, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, tenantAdminId, Roles.TenantAdmin.Code, "Tenant");
        using var tenantAdmin = api.CreateClient(await PlatformPeople.TokenAsync(identity, tenantAdminId));
        using (admin)
        using (support)
        {
            var (_, location, _) = await CreateAsync(admin, new { displayName = "Comercializadora del Norte" }, Guid.NewGuid().ToString());

            // The help desk reads (07 §2.3: SUP R) and never creates.
            (await GetAsync(support, Tenants)).Status.ShouldBe(HttpStatusCode.OK);
            (await GetAsync(support, location!)).Status.ShouldBe(HttpStatusCode.OK);
            (await CreateAsync(support, new { displayName = "Otra" }, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.Forbidden);

            // The administrator of a tenant is not the platform: not even the list.
            (await GetAsync(tenantAdmin, Tenants)).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await GetAsync(tenantAdmin, location!)).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await CreateAsync(tenantAdmin, new { displayName = "Otra" }, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.Forbidden);

            (await GetAsync(admin, $"{Tenants}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
            await using var connection = await identity.Database.OpenAsync();
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant;")).ShouldBe(1);
        }
    }

    [Fact]
    [Trait("SEC", "SEC-004")]
    public async Task SEC_004_the_application_creates_tenants_but_never_changes_or_deletes_them_and_the_identity_only_reads_their_names()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_identity", "jornada_identity_role");
        var tenant = Guid.CreateVersion7();

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            await RlsCoverageTests.ExecuteAsync(
                connection, $"INSERT INTO plat.Tenant (Id, ShortCode, DisplayName, Status, KekKeyName) VALUES ('{tenant}', 'T4KQ', N'Comercializadora', 'Active', 'tenant-x');");
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant;")).ShouldBe(1);

            // 229: no permission on the object.
            foreach (var statement in new[]
            {
                "UPDATE plat.Tenant SET Status = 'Suspended';",
                "UPDATE plat.Tenant SET KekStatus = 'Destroyed';",
                "DELETE FROM plat.Tenant;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_identity"))
        {
            (await ScalarAsync(connection, $"SELECT COUNT(*) FROM plat.TenantName WHERE Id = '{tenant}' AND DisplayName = N'Comercializadora';")).ShouldBe(1);
            foreach (var statement in new[]
            {
                "SELECT Status FROM plat.Tenant;",
                "SELECT KekKeyName FROM plat.Tenant;",
                "UPDATE plat.TenantName SET DisplayName = N'Otra';",
                "INSERT INTO plat.Tenant (Id, ShortCode, DisplayName, Status, KekKeyName) VALUES (NEWID(), 'X1Y2', N'x', 'Active', 'k');",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }
    }

    [Fact]
    public async Task The_table_refuses_what_06_forbids()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();
        await RlsCoverageTests.ExecuteAsync(
            connection, "INSERT INTO plat.Tenant (Id, ShortCode, DisplayName, Status, KekKeyName) VALUES (NEWID(), 'T4KQ', N'Primera', 'Active', 'tenant-a');");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM plat.Tenant WHERE DefaultTimeZone = 'America/Mexico_City' AND DataRegion = 'mexicocentral' AND KekStatus = 'Active';"))
            .ShouldBe(1, "the defaults of 06 §10.1");

        // 547: a CHECK constraint; 2601: a duplicate key of a unique index.
        foreach (var (values, error) in new[]
        {
            ("NEWID(), 'T4KQ', N'Otra', 'Active', 'tenant-b', 'Active', 'mexicocentral'", 2601),
            ("NEWID(), 'Q2W3', N'Otra', 'Paused', 'tenant-b', 'Active', 'mexicocentral'", 547),
            ("NEWID(), 'Q2W3', N'Otra', 'active', 'tenant-b', 'Active', 'mexicocentral'", 547),
            ("NEWID(), 'Q2W3', N'Otra', 'Active', 'tenant-b', 'Lost', 'mexicocentral'", 547),
            ("NEWID(), 'Q2W3', N'Otra', 'Active', 'tenant-b', 'Active', 'eastus'", 547),
        })
        {
            var statement = $"INSERT INTO plat.Tenant (Id, ShortCode, DisplayName, Status, KekKeyName, KekStatus, DataRegion) VALUES ({values});";
            (await Should.ThrowAsync<SqlException>(() => RlsCoverageTests.ExecuteAsync(connection, statement))).Number.ShouldBe(error, statement);
        }
    }

    /// <summary>
    /// A source of short codes that gives these candidates in order and then repeats the last one, so a test chooses which ones are taken. It counts the
    /// candidates drawn.
    /// </summary>
    private sealed class ScriptedShortCodes(params string[] codes) : IShortCodeSource
    {
        private int _draws;

        public int Draws => Volatile.Read(ref _draws);

        public string Next() => codes[Math.Min(Interlocked.Increment(ref _draws), codes.Length) - 1];

        /// <summary>Puts this source in place of the random one of the module.</summary>
        public void Replace(IServiceCollection services) => services.Replace(ServiceDescriptor.Singleton<IShortCodeSource>(this));
    }

    private static async Task<(HttpStatusCode Status, string? Location, JsonObject Body)> CreateAsync(HttpClient client, object draft, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Tenants) { Content = JsonContent.Create(draft) };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, response.Headers.Location?.OriginalString, await JsonAsync(response));
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<JsonObject> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        return text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject();
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
