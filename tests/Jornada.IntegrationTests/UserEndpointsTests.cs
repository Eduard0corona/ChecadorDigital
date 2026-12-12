using System.Data.SqlTypes;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The people of the tenant for the administrator of its roles (BLK-F1-008 part 8g-1; UX-098, RF-ADM-011): real tokens of Jornada.Identity, the endpoints
/// of <c>/users</c> in Jornada.Api and the view <c>identity.TenantMemberDirectory</c>, which gives the name, the membership, the second factor and the
/// employee record of a person, never their contact.
/// </summary>
public sealed class UserEndpointsTests(SqlServerFixture sql)
{
    private const string Users = "/api/v1/users";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_011_the_administrator_of_the_roles_lists_the_people_of_the_tenant_by_name_never_their_contact()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var ana = await MemberAsync(identity, "Ana López", email: "ana.lopez@example.test", phoneNumber: "+525512345678");
        var employee = await ApiServer.HireAsync(identity.Database, TenantA, ana);
        var bruno = await MemberAsync(identity, "Bruno Díaz");
        await identity.EnableAuthenticatorAsync(bruno);
        var carla = await MemberAsync(identity, "Carla Ruiz", MembershipStatus.Suspended);
        var dora = await identity.CreateUserAsync(displayName: "Dora Gil");
        await identity.AddMembershipAsync(dora, TestDatabase.TenantB.Value);
        var payroll = await InsertRoleAsync(identity.Database, bruno, "Payroll", "2999-01-01", null);
        await InsertRoleAsync(identity.Database, bruno, "Auditor", "2020-01-01", "2020-12-31");
        await InsertRoleAsync(identity.Database, bruno, "HrGeneralist", "2020-01-01", null, revoked: true);

        var all = await GetAsync(admin, Users);
        all.Status.ShouldBe(HttpStatusCode.OK, all.Body.ToJsonString());
        Names(all.Body).ShouldBe(["Ana López", "Bruno Díaz", "Carla Ruiz", "Persona de prueba"], "by name; a person of another tenant is not in this one");
        all.Body["nextCursor"].ShouldBeNull();
        var first = all.Body["items"]![0]!.AsObject();
        ((string?)first["id"]).ShouldBe(ana.ToString());
        ((string?)first["status"]).ShouldBe("Active");
        ((bool?)first["hasMfa"]).ShouldBe(false);
        ((string?)first["employeeId"]).ShouldBe(employee.ToString(), "the employee record of the person in the tenant");
        first.Select(static property => property.Key).ShouldBe(["id", "displayName", "status", "hasMfa", "employeeId", "roles"], ignoreOrder: true);
        first["roles"]!.AsArray().ShouldBeEmpty("a person without roles");
        all.Body.ToJsonString().ShouldNotContain("example.test", customMessage: "never the e-mail");
        all.Body.ToJsonString().ShouldNotContain("12345678", customMessage: "never the phone");
        var second = all.Body["items"]![1]!;
        ((bool?)second["hasMfa"]).ShouldBe(true, "an authenticator app is a second factor");
        second["employeeId"].ShouldBeNull("a person without an employee record, such as an outside auditor");
        var scheduled = second["roles"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)scheduled["id"]).ShouldBe(payroll.ToString(), "a role still to come is a chip; one that ended or was revoked is history");
        ((string?)scheduled["role"]).ShouldBe("Payroll");
        ((string?)scheduled["scopeType"]).ShouldBe("Tenant");
        ((string?)scheduled["validFrom"]).ShouldBe("2999-01-01");
        ((string?)scheduled["status"]).ShouldBe("Scheduled");
        ((string?)all.Body["items"]![2]!["status"]).ShouldBe("Suspended");
        ((string?)all.Body["items"]![3]!["id"]).ShouldBe(adminId.ToString());
        var own = all.Body["items"]![3]!["roles"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)own["role"]).ShouldBe("TenantAdmin");
        ((string?)own["status"]).ShouldBe("Active");

        // The start of the name or of one of its words, and the state of the membership.
        Names((await GetAsync(admin, $"{Users}?search=Bru")).Body).ShouldBe(["Bruno Díaz"]);
        Names((await GetAsync(admin, $"{Users}?search=Ruiz")).Body).ShouldBe(["Carla Ruiz"], "the start of a word of the name");
        Names((await GetAsync(admin, $"{Users}?search=uiz")).Body).ShouldBeEmpty("not the middle of a word");
        Names((await GetAsync(admin, $"{Users}?search={Uri.EscapeDataString("%")}")).Body).ShouldBeEmpty("a wildcard is a character like any other");
        Names((await GetAsync(admin, $"{Users}?status=Suspended")).Body).ShouldBe(["Carla Ruiz"]);
        Names((await GetAsync(admin, $"{Users}?search=Dora")).Body).ShouldBeEmpty();

        // The pages follow the name and then the id; a cursor belongs to its filters.
        var page = await GetAsync(admin, $"{Users}?limit=3");
        Names(page.Body).ShouldBe(["Ana López", "Bruno Díaz", "Carla Ruiz"]);
        var cursor = (string)page.Body["nextCursor"]!;
        var rest = await GetAsync(admin, $"{Users}?limit=3&cursor={Uri.EscapeDataString(cursor)}");
        Names(rest.Body).ShouldBe(["Persona de prueba"]);
        rest.Body["nextCursor"].ShouldBeNull();
        (await GetAsync(admin, $"{Users}?status=Active&cursor={Uri.EscapeDataString(cursor)}")).Status.ShouldBe(HttpStatusCode.BadRequest);

        var invalid = await GetAsync(admin, $"{Users}?search={Uri.EscapeDataString(" Ana")}&status=Gone&limit=0");
        invalid.Status.ShouldBe(HttpStatusCode.BadRequest, invalid.Body.ToJsonString());
        invalid.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["limit", "search", "status"]);

        // One person: someone who left keeps their name for the review of accesses; someone of another tenant, or no one, is not found.
        await identity.SetMembershipStatusAsync(carla, TenantA, MembershipStatus.Revoked);
        var left = await GetAsync(admin, $"{Users}/{carla}");
        left.Status.ShouldBe(HttpStatusCode.OK, left.Body.ToJsonString());
        ((string?)left.Body["displayName"]).ShouldBe("Carla Ruiz");
        ((string?)left.Body["status"]).ShouldBe("Revoked");
        left.Body["roles"]!.AsArray().ShouldBeEmpty();
        ((string?)(await GetAsync(admin, $"{Users}/{bruno}")).Body["roles"]![0]!["role"]).ShouldBe("Payroll", "one person brings their roles too");
        (await GetAsync(admin, $"{Users}/{dora}")).Status.ShouldBe(HttpStatusCode.NotFound, "an id of another tenant is not revealed (07 §2.4)");
        (await GetAsync(admin, $"{Users}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RF_ADM_011_the_pages_go_past_people_with_the_same_name_by_their_id_and_a_role_that_ends_today_is_still_a_chip()
    {
        // The API runs with its clock stopped, so its today is the one of the test even at midnight.
        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(Zone).Date;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now))));
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        Guid[] namesakes = [await MemberAsync(identity, "Juan Pérez"), await MemberAsync(identity, "Juan Pérez"), await MemberAsync(identity, "Juan Pérez")];
        var lastDay = await InsertRoleAsync(identity.Database, namesakes[0], "Auditor", "2020-01-01", Text(today));
        await InsertRoleAsync(identity.Database, namesakes[1], "Auditor", "2020-01-01", Text(today.PlusDays(-1)));

        // The same name: the id breaks the tie, in the order of uniqueidentifier in SQL Server (SqlGuid), as the cursor compares it.
        var all = await GetAsync(admin, Users);
        all.Status.ShouldBe(HttpStatusCode.OK, all.Body.ToJsonString());
        var ordered = Ids(all.Body);
        ordered.ShouldBe([.. namesakes.OrderBy(static id => new SqlGuid(id)), adminId]);
        List<Guid> walked = [];
        string? cursor = null;
        do
        {
            var page = await GetAsync(admin, cursor is null ? $"{Users}?limit=1" : $"{Users}?limit=1&cursor={Uri.EscapeDataString(cursor)}");
            page.Status.ShouldBe(HttpStatusCode.OK, page.Body.ToJsonString());
            walked.AddRange(Ids(page.Body));
            cursor = (string?)page.Body["nextCursor"];
        }
        while (cursor is not null && walked.Count <= ordered.Count);
        walked.ShouldBe(ordered, "a cut between two equal names repeats no one and skips no one");

        // The last day of a role counts whole: it is still a chip; one that ended yesterday is history.
        var chip = RolesOf(all.Body, namesakes[0]).ShouldHaveSingleItem()!;
        ((string?)chip["id"]).ShouldBe(lastDay.ToString());
        ((string?)chip["validTo"]).ShouldBe(Text(today));
        ((string?)chip["status"]).ShouldBe("Active");
        RolesOf(all.Body, namesakes[1]).ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_who_manages_the_roles_lists_the_people()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);
        (await GetAsync(hr, Users)).Status.ShouldBe(HttpStatusCode.Forbidden, "human resources manage the workers, not the roles");
        (await GetAsync(hr, $"{Users}/{hrId}")).Status.ShouldBe(HttpStatusCode.Forbidden, "not even their own row");
        var workerId = await MemberAsync(identity, "Elena Mora");
        using var worker = api.CreateClient(await TokenAsync(identity, workerId));
        (await GetAsync(worker, Users)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static List<string?> Names(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string?)item!["displayName"])];

    private static List<Guid> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!))];

    private static JsonArray RolesOf(JsonObject page, Guid user) =>
        page["items"]!.AsArray().Single(item => (string?)item!["id"] == user.ToString())!["roles"]!.AsArray();

    private static string Text(LocalDate date) => LocalDatePattern.Iso.Format(date);

    /// <summary>A member of tenant A without roles.</summary>
    private static async Task<Guid> MemberAsync(
        IdentityServer identity, string name, MembershipStatus status = MembershipStatus.Active, string? email = null, string? phoneNumber = null)
    {
        var user = await identity.CreateUserAsync(email: email, phoneNumber: phoneNumber, confirmed: true, displayName: name);
        await identity.AddMembershipAsync(user, TenantA, status);
        return user;
    }

    /// <summary>A member of tenant A with the role over the whole tenant, with their client.</summary>
    private static async Task<(HttpClient Client, Guid User)> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await MemberAsync(identity, "Persona de prueba");
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code);
        return (api.CreateClient(await TokenAsync(identity, user)), user);
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return tokens.AccessToken!;
    }

    /// <summary>An assignment of a role over the whole tenant written as the owner of the database, with its days and, if asked, revoked.</summary>
    private static async Task<Guid> InsertRoleAsync(TestDatabase database, Guid user, string role, string from, string? to, bool revoked = false)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc, RevokedAtUtc, RevokedByUserId)
            VALUES (@id, @tenant, @user, @role, 'Tenant', NULL, @from, @to, @user, SYSUTCDATETIME(),
                    CASE WHEN @revoked = 1 THEN SYSUTCDATETIME() END, CASE WHEN @revoked = 1 THEN @user END);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", TenantA);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", (object?)to ?? DBNull.Value);
        command.Parameters.AddWithValue("@revoked", revoked);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    /// <summary>A clock stopped at one instant, for what the API takes as now.</summary>
    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
