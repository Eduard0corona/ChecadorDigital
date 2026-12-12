using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The rules of verification through the API (BLK-F1-005 part 5b; RF-VER-010, RF-VER-011, RN-141, 07 <c>/verification-rules</c>): real tokens of
/// Jornada.Identity, the endpoints of the Organization module in Jornada.Api, the recent authentication of the changes, the constraints of
/// <c>org.VerificationRule</c> and the audit log.
/// </summary>
public sealed class VerificationRuleEndpointsTests(SqlServerFixture sql)
{
    private const string Rules = "/api/v1/verification-rules";

    /// <summary>The plant of RF-VER-010 CA1: on site only at its kiosk and with a selfie; the browser or the app on remote days (CA2).</summary>
    private const string KioskPlant = """
        {"byWorkMode":{
          "OnSite":{"allowedChannels":["Kiosk"],"default":{"allOf":[{"anyOf":["SelfieEvidence"]}]}},
          "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
          "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}
        """;

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_VER_010_an_administrator_writes_a_rule_by_work_mode_and_each_change_raises_its_version()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        using (admin)
        using (hr)
        {
            var created = await SendAsync(admin, HttpMethod.Post, Rules, Draft("Planta: kiosco y selfie", KioskPlant));
            created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
            var id = (string)created.Body["id"]!;
            created.Location.ShouldBe($"{Rules}/{id}");
            created.Etag.ShouldBe((string?)created.Body["etag"]);
            ((string?)created.Body["name"]).ShouldBe("Planta: kiosco y selfie");
            ((int)created.Body["version"]!).ShouldBe(1);
            ((string?)created.Body["failureAction"]).ShouldBe("Flag", "Flag when absent (D18)");
            ((string?)created.Body["status"]).ShouldBe("Active");
            created.Body["expression"]!.ToJsonString().ShouldBe(Canonical(KioskPlant), "kept in a fixed order");

            // Human resources read the rule (Policy.View), and do not write it (Policy.Configure is the administrator's).
            var read = await SendAsync(hr, HttpMethod.Get, $"{Rules}/{id}");
            read.Status.ShouldBe(HttpStatusCode.OK);
            // The same rule, without the warnings of the save (RF-ADM-003 CA2): only the answer of a save carries them.
            var saved = created.Body.DeepClone().AsObject();
            saved.Remove("warnings").ShouldBeTrue();
            read.Body.ToJsonString().ShouldBe(saved.ToJsonString());
            read.Etag.ShouldBe(created.Etag);
            (await SendAsync(hr, HttpMethod.Post, Rules, Draft("Otra", KioskPlant))).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(hr, HttpMethod.Put, $"{Rules}/{id}", Draft("Otra", KioskPlant), created.Etag)).Status.ShouldBe(HttpStatusCode.Forbidden);

            // A change on the version read raises the version and keeps the id: every level that assigns the rule takes the new text.
            var withPhoto = KioskPlant.Replace("""{"allOf":[{"anyOf":["FreeLocation"]}]}""", """{"allOf":[{"anyOf":["FreeLocation"]},{"anyOf":["SelfieEvidence"]}]}""", StringComparison.Ordinal);
            var changed = await SendAsync(admin, HttpMethod.Put, $"{Rules}/{id}", Draft("Planta: kiosco y selfie", withPhoto), created.Etag);
            changed.Status.ShouldBe(HttpStatusCode.OK, changed.Body.ToJsonString());
            ((string?)changed.Body["id"]).ShouldBe(id);
            ((int)changed.Body["version"]!).ShouldBe(2);
            changed.Body["expression"]!["byWorkMode"]!["Field"]!["default"]!["allOf"]!.AsArray().Count.ShouldBe(2);
            changed.Etag.ShouldNotBe(created.Etag);

            // The ETag of before is stale (412); the same rule, written in another order, changes nothing and keeps the version and the ETag.
            var stale = await SendAsync(admin, HttpMethod.Put, $"{Rules}/{id}", Draft("Planta", withPhoto), created.Etag);
            stale.Status.ShouldBe(HttpStatusCode.PreconditionFailed, stale.Body.ToJsonString());
            ((string?)stale.Body["code"]).ShouldBe("ConcurrencyConflict");
            var reordered = JsonNode.Parse(withPhoto)!.AsObject();
            var modes = reordered["byWorkMode"]!.AsObject();
            var onSite = modes["OnSite"]!.DeepClone();
            modes.Remove("OnSite");
            modes["OnSite"] = onSite;
            var same = await SendAsync(admin, HttpMethod.Put, $"{Rules}/{id}", Draft("Planta: kiosco y selfie", reordered.ToJsonString()), changed.Etag);
            same.Status.ShouldBe(HttpStatusCode.OK, same.Body.ToJsonString());
            ((int)same.Body["version"]!).ShouldBe(2);
            same.Etag.ShouldBe(changed.Etag);

            // A rename is a change too.
            var renamed = await SendAsync(admin, HttpMethod.Put, $"{Rules}/{id}", Draft("Planta Norte", withPhoto), changed.Etag);
            renamed.Status.ShouldBe(HttpStatusCode.OK, renamed.Body.ToJsonString());
            ((int)renamed.Body["version"]!).ShouldBe(3);

            // The name is unique in the tenant, in any case of its letters.
            var second = await SendAsync(admin, HttpMethod.Post, Rules, Draft("Oficinas", KioskPlant));
            second.Status.ShouldBe(HttpStatusCode.Created);
            var taken = await SendAsync(admin, HttpMethod.Post, Rules, Draft("planta norte", KioskPlant));
            taken.Status.ShouldBe(HttpStatusCode.Conflict, taken.Body.ToJsonString());
            ((string?)taken.Body["code"]).ShouldBe("DuplicateVerificationRuleName");
            var takenByRename = await SendAsync(admin, HttpMethod.Put, $"{Rules}/{second.Body["id"]}", Draft("Planta Norte", KioskPlant), second.Etag);
            takenByRename.Status.ShouldBe(HttpStatusCode.Conflict, takenByRename.Body.ToJsonString());

            // The list goes by name; a missing rule is not found; a PUT without If-Match is refused before anything else.
            var list = await SendAsync(hr, HttpMethod.Get, $"{Rules}?limit=1");
            list.Status.ShouldBe(HttpStatusCode.OK, list.Body.ToJsonString());
            ((string?)list.Body["items"]!.AsArray().ShouldHaveSingleItem()!["name"]).ShouldBe("Oficinas");
            var next = await SendAsync(hr, HttpMethod.Get, $"{Rules}?limit=1&cursor={Uri.EscapeDataString((string)list.Body["nextCursor"]!)}");
            ((string?)next.Body["items"]!.AsArray().ShouldHaveSingleItem()!["name"]).ShouldBe("Planta Norte");
            next.Body["nextCursor"].ShouldBeNull();
            (await SendAsync(hr, HttpMethod.Get, $"{Rules}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(admin, HttpMethod.Put, $"{Rules}/{id}", Draft("Planta Norte", withPhoto))).Status.ShouldBe((HttpStatusCode)428);

            // Each change is in the audit log with the whole rule as an object; the PUT that changed nothing and the refused ones record nothing.
            var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            rows.Select(static row => (row.Action, row.EntityType, row.ActorRole)).ShouldBe(
            [
                ("VerificationRuleCreated", "VerificationRule", "TenantAdmin"),
                ("VerificationRuleUpdated", "VerificationRule", "TenantAdmin"),
                ("VerificationRuleUpdated", "VerificationRule", "TenantAdmin"),
                ("VerificationRuleCreated", "VerificationRule", "TenantAdmin"),
            ]);
            rows[0].ActorUserId.ShouldBe(adminId);
            rows[0].EntityId.ShouldBe(id);
            var first = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            first.Select(static change => (string)change!["field"]!).ShouldBe(["name", "version", "expression", "failureAction", "status"]);
            // The rule goes as an object (in the order of keys of the audit, JCS), not as a string.
            JsonNode.DeepEquals(first[2]!["after"].ShouldBeOfType<JsonObject>(), JsonNode.Parse(KioskPlant)).ShouldBeTrue();
            var update = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray();
            update.Select(static change => (string)change!["field"]!).ShouldBe(["version", "expression"]);
            ((int)update[0]!["before"]!).ShouldBe(1);
            ((int)update[0]!["after"]!).ShouldBe(2);
        }
    }

    [Fact]
    public async Task RF_VER_011_CA4_a_rule_that_rejects_a_punch_out_of_a_geofence_an_ip_range_or_with_a_signal_of_risk_does_not_exist()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        using (admin)
        {
            // The action is Flag: "Block" (06, 05, UX-096) is refused, and so is any other value (D18).
            var block = await SendAsync(admin, HttpMethod.Post, Rules, Draft("Bloquear fuera de geocerca", KioskPlant, "Block"));
            block.Status.ShouldBe(HttpStatusCode.BadRequest, block.Body.ToJsonString());
            ((string?)block.Body["code"]).ShouldBe("ValidationFailed");
            block.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["failureAction"]);
            ((string)block.Body["errors"]!["failureAction"]![0]!).ShouldContain("en revisión");
            (await SendAsync(admin, HttpMethod.Post, Rules, Draft("Rechazar", KioskPlant, "Reject"))).Status.ShouldBe(HttpStatusCode.BadRequest);

            // Nor inside the rule: an action of a mode or of a requirement is an unknown field.
            var inside = JsonNode.Parse(KioskPlant)!.AsObject();
            inside["failureAction"] = "Block";
            inside["byWorkMode"]!["OnSite"]!["default"]!["block"] = true;
            var refused = await SendAsync(admin, HttpMethod.Post, Rules, Draft("Bloquear", inside.ToJsonString()));
            refused.Status.ShouldBe(HttpStatusCode.BadRequest, refused.Body.ToJsonString());
            refused.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal)
                .ShouldBe(["expression.byWorkMode.OnSite.default.block", "expression.failureAction"]);

            // The table keeps it too: the only action of a row is Flag.
            await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO org.VerificationRule (Id, TenantId, Name, Version, ExpressionJson, FailureAction, Status)
                VALUES (NEWID(), @tenant, N'Bloquear', 1, N'{}', 'Block', 'Active');
                """;
            insert.Parameters.AddWithValue("@tenant", TenantA);
            var violation = await Should.ThrowAsync<SqlException>(() => insert.ExecuteNonQueryAsync(Token));
            violation.Message.ShouldContain("CK_VerificationRule_FailureAction");
        }
    }

    [Fact]
    public async Task A_rule_is_refused_with_the_path_of_each_field_and_phase_2_with_its_reason()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        using (admin)
        {
            var biometric = KioskPlant.Replace("""["SelfieEvidence"]""", """["FaceVerification"]""", StringComparison.Ordinal);
            var refused = await SendAsync(admin, HttpMethod.Post, Rules, Draft(" Planta", biometric));
            refused.Status.ShouldBe(HttpStatusCode.BadRequest, refused.Body.ToJsonString());
            var errors = refused.Body["errors"]!.AsObject();
            errors.Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["expression.byWorkMode.OnSite.default.allOf[0].anyOf[0]", "name"]);
            ((string)errors["expression.byWorkMode.OnSite.default.allOf[0].anyOf[0]"]![0]!).ShouldContain("fase 2");

            var missing = await SendAsync(admin, HttpMethod.Post, Rules, new JsonObject { ["name"] = "Sin regla" });
            missing.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["expression"]);
            var notARule = await SendAsync(admin, HttpMethod.Post, Rules, new JsonObject { ["name"] = "Texto", ["expression"] = "OnSite" });
            notARule.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["expression"]);
        }
    }

    [Fact]
    public async Task SEC_024_writing_a_rule_needs_an_authentication_of_the_last_ten_minutes_and_reading_it_does_not()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, now);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.TenantAdmin.Code);
        var token = await TokenAsync(identity, user);
        using var fresh = api.CreateClient(token);
        var created = await SendAsync(fresh, HttpMethod.Post, Rules, Draft("Planta", KioskPlant));
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var id = (string)created.Body["id"]!;

        await using var later = await StartAtAsync(identity, now + Duration.FromMinutes(11));
        using var stale = later.CreateClient(token);
        var refused = await SendAsync(stale, HttpMethod.Post, Rules, Draft("Oficinas", KioskPlant));
        refused.Status.ShouldBe(HttpStatusCode.Unauthorized, refused.Body.ToJsonString());
        ((string?)refused.Body["code"]).ShouldBe("ReauthenticationRequired");
        var change = await SendAsync(stale, HttpMethod.Put, $"{Rules}/{id}", Draft("Planta 2", KioskPlant), created.Etag);
        change.Status.ShouldBe(HttpStatusCode.Unauthorized, change.Body.ToJsonString());
        ((string?)change.Body["code"]).ShouldBe("ReauthenticationRequired");
        (await SendAsync(stale, HttpMethod.Get, $"{Rules}/{id}")).Status.ShouldBe(HttpStatusCode.OK);
    }

    private static JsonObject Draft(string name, string expression, string? failureAction = null)
    {
        var draft = new JsonObject { ["name"] = name, ["expression"] = JsonNode.Parse(expression) };
        if (failureAction is not null)
        {
            draft["failureAction"] = failureAction;
        }

        return draft;
    }

    /// <summary>The rule as the API keeps it: the modes in the order OnSite, Remote, Field, and inside each its channels, its default and its variants.</summary>
    private static string Canonical(string expression) => JsonNode.Parse(expression)!.ToJsonString();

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
