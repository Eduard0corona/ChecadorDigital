using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The routes of approval through the API (BLK-F2-004 part 4h-2a; 07 API-Admin-Policies <c>/approval-routes</c>; 06 ENT-ApprovalRoute «Versiones y
/// vigencias» and «Validación en servidor»; RN-200, RN-203): the administrator creates version 1 of a route and its later versions, each closing the one
/// before it without rewriting it; the server validates the shape, the class of each level, the employer, the group and the user of the tenant; the list
/// keeps the history; each write leaves its entries in the audit log with ids and codes. Real tokens, roles of <c>org.RoleAssignment</c> and RLS.
/// </summary>
public sealed class ApprovalRouteEndpointsTests(SqlServerFixture sql)
{
    private const string Path = "/api/v1/approval-routes";

    // 09:00 of 15 January 2027 in Mexico City, the zone of tenant A: the first day of a version is the 16th.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly JsonObject Hr48 = new()
    {
        ["mode"] = "Escalation",
        ["window"] = "PT48H",
        ["clock"] = "Business",
        ["destinations"] = new JsonArray("HrOfScope"),
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_200_the_administrator_creates_a_route_and_its_next_version_closes_the_one_before_it_without_rewriting_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA); // created on 2026-02-28 in Mexico City, before Nine
        await WorkerAsync(identity, api);
        var employer = (Guid)(await RowAsync(identity.Database, "SELECT TOP (1) Id FROM org.Employer WHERE Id <> @id ORDER BY Id;", Guid.Empty))["Id"]!;
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        var draft = Draft("Vacation", "Employer", employer, "2027-01-16", [Level(1, "DirectManager")], Hr48);
        (await SendAsync(admin, HttpMethod.Post, Path, draft, key: null, ifMatch: null)).Status.ShouldBe(HttpStatusCode.PreconditionRequired, "07: K");

        // Version 1 from tomorrow; the same key gives it again (07 §1.4).
        var key = Guid.NewGuid();
        var created = await SendAsync(admin, HttpMethod.Post, Path, draft, key, ifMatch: null);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var first = Guid.Parse((string)created.Body["id"]!);
        created.Location.ShouldBe($"{Path}/{first}");
        created.ETag.ShouldBe((string?)created.Body["etag"]);
        ((string?)created.Body["subjectKind"], (string?)created.Body["scopeType"], (Guid?)created.Body["scopeId"], (int)created.Body["version"]!)
            .ShouldBe(("Vacation", "Employer", (Guid?)employer, 1));
        ((string?)created.Body["validFrom"], created.Body["validTo"], (bool)created.Body["appliesAfterCutover"]!, created.Body["note"]).ShouldBe(("2027-01-16", null, false, null));
        created.Body["levels"]!.ToJsonString().ShouldBe("""[{"level":1,"assignee":"DirectManager"}]""");
        created.Body["escalation"]!.ToJsonString().ShouldBe("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"]}""");
        (await SendAsync(admin, HttpMethod.Post, Path, draft, key, ifMatch: null)).Body["id"]!.ToString().ShouldBe(first.ToString());
        var row = await RowAsync(identity.Database, "SELECT * FROM req.ApprovalRoute WHERE Id = @id;", first);
        ((string?)row["LevelsJson"], (string?)row["EscalationJson"], row["CreatedByUserId"] is Guid).ShouldBe((
            """[{"level":1,"assignee":"DirectManager"}]""",
            """{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""",
            true), "the canonical text of 06");

        // A kind that already has a route at that scope takes a new version, never a second version 1; today is too early.
        var again = await SendAsync(admin, HttpMethod.Post, Path, Draft("Vacation", "Employer", employer, "2027-03-01", [Level(1, "DirectManager")], Hr48), Guid.NewGuid(), null);
        (again.Status, (string?)again.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "ApprovalRouteExists"));
        await RefusedAsync(admin, Draft("Leave", "Employer", employer, "2027-01-15", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48), "validFrom");

        // The next version: conditional (428, 412), after the first day of the one it replaces (409) and from tomorrow (400).
        var path = $"{Path}/{first}";
        var next = Version("2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope", ("days", 10))], Hr48);
        (await SendAsync(admin, HttpMethod.Put, path, next, null, null)).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        var stale = await SendAsync(admin, HttpMethod.Put, path, next, null, "\"AAAAAAAAAAA=\"");
        (stale.Status, (string?)stale.Body["code"]).ShouldBe((HttpStatusCode.PreconditionFailed, "ConcurrencyConflict"));
        var early = await SendAsync(admin, HttpMethod.Put, path, Version("2027-01-16", [Level(1, "DirectManager"), Level(2, "HrOfScope", ("days", 5))], Hr48), null, created.ETag);
        (early.Status, (string?)early.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "EffectiveDateConflict"), early.Body.ToJsonString());
        var invalid = await SendAsync(admin, HttpMethod.Put, path, Version("2027-02-01", [Level(1, "HrOfScope")], Hr48), null, created.ETag);
        (invalid.Status, invalid.Body["errors"]!.AsObject().ContainsKey("levels[0].assignee")).ShouldBe((HttpStatusCode.BadRequest, true), invalid.Body.ToJsonString());

        var second = await SendAsync(admin, HttpMethod.Put, path, next, null, created.ETag);
        second.Status.ShouldBe(HttpStatusCode.OK, second.Body.ToJsonString());
        var secondId = Guid.Parse((string)second.Body["id"]!);
        ((int)second.Body["version"]!, (string?)second.Body["validFrom"], (bool)second.Body["appliesAfterCutover"]!, (string?)second.Body["note"])
            .ShouldBe((2, "2027-02-01", true, "El nivel opcional se guarda en esta versión y se aplica solo a los flujos que se abran después del corte de aprobaciones de varios niveles."),
                "06: an optional level before the cutover is accepted with the notice");
        second.ETag.ShouldBe((string?)second.Body["etag"]);
        row = await RowAsync(identity.Database, "SELECT * FROM req.ApprovalRoute WHERE Id = @id;", first);
        ((DateTime?)row["ValidTo"], row["UpdatedByUserId"] is Guid, row["UpdatedAtUtc"] is DateTime, (string?)row["LevelsJson"])
            .ShouldBe((new DateTime(2027, 2, 1), true, true, """[{"level":1,"assignee":"DirectManager"}]"""), "only ValidTo and its seal change");

        // An older version takes no new one; repeating the last one changes nothing.
        var older = await SendAsync(admin, HttpMethod.Put, path, Version("2027-03-01", [Level(1, "DirectManager")], Hr48), null, created.ETag);
        (older.Status, (string?)older.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        var repeated = await SendAsync(admin, HttpMethod.Put, $"{Path}/{secondId}", next, null, second.ETag);
        (repeated.Status, repeated.ETag, (string?)repeated.Body["id"]).ShouldBe((HttpStatusCode.OK, second.ETag, secondId.ToString()));

        // The route of the tenant is the seed's (part 4h-2b-3b): before it, a version 1 of the tenant from tomorrow is refused, since it would leave the days
        // since the creation of the tenant without a route (409 ApprovalRoutesNotProvisioned); the seeded one is written here as the seed writes it.
        var unseeded = await SendAsync(admin, HttpMethod.Post, Path, Draft("Vacation", "Tenant", null, "2027-01-20", [Level(1, "DirectManager")], Hr48), Guid.NewGuid(), null);
        (unseeded.Status, (string?)unseeded.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "ApprovalRoutesNotProvisioned"), unseeded.Body.ToJsonString());
        var tenantId = await SeededAsync(identity.Database, TestDatabase.TenantA, "Vacation");

        // A user of the tenant in the 2nd level of overtime, and what is not of the tenant (404).
        var member = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(member, TestDatabase.TenantA.Value);
        var outsider = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(outsider, TestDatabase.TenantB.Value);
        var overtime = Draft("Overtime", "Employer", employer, "2027-01-20", [Level(1, "DirectManager"), Level(2, "SpecificUser", ("minutes", 120), member)],
            new JsonObject { ["mode"] = "Escalation", ["window"] = "PT4H", ["clock"] = "Business", ["destinations"] = new JsonArray("ManagerOfManager") });
        var withUser = await SendAsync(admin, HttpMethod.Post, Path, overtime, Guid.NewGuid(), null);
        withUser.Status.ShouldBe(HttpStatusCode.Created, withUser.Body.ToJsonString());
        ((Guid?)withUser.Body["levels"]![1]!["userId"]).ShouldBe(member);
        var foreignUser = Draft("OvertimeRatification", "Tenant", null, "2027-01-20", [Level(1, "DirectManager"), Level(2, "SpecificUser", ("minutes", 120), outsider)], Hr48);
        (await SendAsync(admin, HttpMethod.Post, Path, foreignUser, Guid.NewGuid(), null)).Status.ShouldBe(HttpStatusCode.NotFound, "a user of another tenant");
        (await SendAsync(admin, HttpMethod.Post, Path, Draft("Leave", "Employer", Guid.CreateVersion7(), "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48), Guid.NewGuid(), null))
            .Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Path, Draft("Leave", "PolicyGroup", Guid.CreateVersion7(), "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48), Guid.NewGuid(), null))
            .Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Path}/{Guid.CreateVersion7()}", next, null, created.ETag)).Status.ShouldBe(HttpStatusCode.NotFound);

        // The validation of 06 answers in its field: Leave without its HR, a NoticeOnly outside MedicalLeave, a third escalation, a window with seconds,
        // a threshold past int.MaxValue (MINOR 5054822198 of #532), a scope without its id.
        await RefusedAsync(admin, Draft("Leave", "Tenant", null, "2027-02-01", [Level(1, "DirectManager")], Hr48), "levels");
        await RefusedAsync(admin, Draft("Leave", "Tenant", null, "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], new JsonObject { ["mode"] = "NoticeOnly", ["notify"] = "HrOfScope" }), "escalation.mode");
        await RefusedAsync(admin, Draft("Leave", "Tenant", null, "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48.Set("destinations", new JsonArray("HrOfScope", "ManagerOfManager", "HrOfScope"))), "escalation.destinations");
        await RefusedAsync(admin, Draft("Leave", "Tenant", null, "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48.Set("window", "PT90S")), "escalation.window");
        await RefusedAsync(admin, Draft("Overtime", "Employer", employer, "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope", ("minutes", 3_000_000_000))], Hr48), "levels[1].when");
        await RefusedAsync(admin, Draft("Leave", "Employer", null, "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48), "scopeId");
        var unknown = Draft("Leave", "Tenant", null, "2027-02-01", [Level(1, "DirectManager"), Level(2, "HrOfScope")], Hr48);
        unknown["isDefault"] = true;
        (await SendAsync(admin, HttpMethod.Post, Path, unknown, Guid.NewGuid(), null)).Status.ShouldBe(HttpStatusCode.BadRequest, "an unknown member");

        // The list: the history by kind, scope and first day; the filters; and every page with its cursor gives the same list.
        var (status, all) = await PunchReadTests.GetAsync(admin, Path);
        status.ShouldBe(HttpStatusCode.OK, all.ToJsonString());
        Ids(all).ShouldBe([Guid.Parse((string)withUser.Body["id"]!), first, secondId, tenantId], "Overtime, then Vacation of the employer (two versions) and of the tenant");
        Ids((await PunchReadTests.GetAsync(admin, $"{Path}?subjectKind=Vacation&scopeType=Employer&scopeId={employer}")).Body).ShouldBe([first, secondId]);
        Ids((await PunchReadTests.GetAsync(admin, $"{Path}?subjectKind=Vacation&date=2027-01-25")).Body).ShouldBe([first, tenantId]);
        Ids((await PunchReadTests.GetAsync(admin, $"{Path}?subjectKind=Vacation&scopeType=Employer&scopeId={employer}&date=2027-02-01")).Body)
            .ShouldBe([secondId], "[validFrom, validTo): the first day of the second version is no longer one of the first");
        Ids((await PunchReadTests.GetAsync(admin, $"{Path}?subjectKind=Vacation&scopeType=Employer&scopeId={employer}&date=2027-01-16")).Body).ShouldBe([first], "its first day");
        List<Guid> paged = [];
        string? cursor = null;
        do
        {
            var (_, page) = await PunchReadTests.GetAsync(admin, $"{Path}?limit=1" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"));
            paged.AddRange(Ids(page));
            cursor = (string?)page["nextCursor"];
        }
        while (cursor is not null);
        paged.ShouldBe(Ids(all));
        (await PunchReadTests.GetAsync(admin, $"{Path}?cursor=nope")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PunchReadTests.GetAsync(admin, $"{Path}?scopeId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound, "a scope that is not of the tenant");
        (await PunchReadTests.GetAsync(admin, $"{Path}?scopeType=PolicyGroup&scopeId={employer}")).Status.ShouldBe(HttpStatusCode.NotFound, "an employer is no group");
        (await PunchReadTests.GetAsync(admin, $"{Path}?scopeType=Tenant&scopeId={employer}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PunchReadTests.GetAsync(admin, $"{Path}?subjectKind=vacation")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // The audit log: one entry per version and one for the version closed, with ids, codes and texts that name no one.
        var audit = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static entry => entry.EntityType == "ApprovalRoute").ToList();
        audit.Select(static entry => entry.Action).ShouldBe(["ApprovalRouteCreated", "ApprovalRouteEnded", "ApprovalRouteCreated", "ApprovalRouteCreated"], "the seeded route has no author");
        audit[1].EntityId.ShouldBe(first.ToString());
        audit[1].ChangesJson!.ShouldContain("2027-02-01");
        audit.ShouldAllBe(entry => entry.ActorUserId == (Guid?)row["UpdatedByUserId"]);
        audit.ShouldAllBe(static entry => !(entry.ScopeJson + entry.ChangesJson).Contains("Persona", StringComparison.Ordinal), "never a name");
    }

    [Fact]
    public async Task SEC_028_only_the_administrator_reads_or_writes_the_routes_and_a_route_of_another_tenant_does_not_exist()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA); // created on 2026-02-28 in Mexico City, before Nine
        var (_, worker) = await WorkerAsync(identity, api);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "Tenant");
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // A route of tenant B, written as its owner through RLS.
        var foreign = Guid.CreateVersion7();
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantB))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, """
                INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, LevelsJson, EscalationJson, Version, ValidFrom)
                VALUES ('{id}', @tenant, 'Vacation', 'Tenant', N'[{"level":1,"assignee":"DirectManager"}]',
                    N'{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}', 1, '2027-01-04');
                """.Replace("{id}", foreign.ToString(), StringComparison.Ordinal).Replace("@tenant", $"'{TestDatabase.TenantB.Value}'", StringComparison.Ordinal))).ShouldBe(1);
        }

        var draft = Draft("Vacation", "Tenant", null, "2027-02-01", [Level(1, "DirectManager")], Hr48);
        foreach (var client in new[] { hr, worker })
        {
            (await PunchReadTests.GetAsync(client, Path)).Status.ShouldBe(HttpStatusCode.Forbidden, "07: ADM");
            (await SendAsync(client, HttpMethod.Post, Path, draft, Guid.NewGuid(), null)).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(client, HttpMethod.Put, $"{Path}/{foreign}", Version("2027-02-01", [Level(1, "DirectManager")], Hr48), null, "\"AAAAAAAAAAA=\"")).Status
                .ShouldBe(HttpStatusCode.Forbidden);
        }

        // The administrator of A neither sees nor versions the route of B (404); the route of B does not make A provisioned (409 ApprovalRoutesNotProvisioned,
        // not ApprovalRouteExists), and the seeded route of A takes a version 2 of its own, not the next one of B.
        Ids((await PunchReadTests.GetAsync(admin, Path)).Body).ShouldBeEmpty();
        (await SendAsync(admin, HttpMethod.Put, $"{Path}/{foreign}", Version("2027-02-01", [Level(1, "DirectManager")], Hr48), null, "\"AAAAAAAAAAA=\"")).Status
            .ShouldBe(HttpStatusCode.NotFound);
        var own = await SendAsync(admin, HttpMethod.Post, Path, draft, Guid.NewGuid(), null);
        (own.Status, (string?)own.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "ApprovalRoutesNotProvisioned"));
        var seeded = await SeededAsync(identity.Database, TestDatabase.TenantA, "Vacation");
        var (_, page) = await PunchReadTests.GetAsync(admin, Path);
        var next = await SendAsync(admin, HttpMethod.Put, $"{Path}/{seeded}", Version("2027-02-01", [Level(1, "DirectManager")], Hr48), null, (string)page["items"]![0]!["etag"]!);
        (next.Status, (int?)next.Body["version"]).ShouldBe((HttpStatusCode.OK, 2), next.Body.ToJsonString());
        await using var inTenantB = await identity.Database.OpenAsync(TestDatabase.TenantB);
        await using var read = inTenantB.CreateCommand();
        read.CommandText = $"SELECT COUNT(*) FROM req.ApprovalRoute WHERE Id = '{foreign}' AND ValidTo IS NULL AND UpdatedAtUtc IS NULL;";
        ((int)(await read.ExecuteScalarAsync(Token))!).ShouldBe(1, "the route of B is untouched");
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(Nine))));

    // A version 1 of the tenant as the seed writes it (from the 4th of January, without an author), through RLS.
    private static async Task<Guid> SeededAsync(TestDatabase database, TenantId tenant, string kind)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        (await AppendOnlyTests.ExecuteAsync(connection, $$"""
            INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, LevelsJson, EscalationJson, Version, ValidFrom)
            VALUES ('{{id}}', '{{tenant.Value}}', '{{kind}}', 'Tenant', N'[{"level":1,"assignee":"DirectManager"}]',
                N'{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}', 1, '2027-01-04');
            """)).ShouldBe(1);
        return id;
    }

    private static JsonObject Level(int level, string assignee, (string Fact, long Gt)? when = null, Guid? user = null)
    {
        var node = new JsonObject { ["level"] = level, ["assignee"] = assignee };
        if (user is { } id)
        {
            node["userId"] = id.ToString();
        }

        if (when is var (fact, gt))
        {
            node["when"] = new JsonObject { [fact] = new JsonObject { ["gt"] = gt } };
        }

        return node;
    }

    private static JsonObject Draft(string kind, string scope, Guid? scopeId, string validFrom, JsonObject[] levels, JsonObject escalation)
    {
        var draft = Version(validFrom, levels, escalation);
        draft["subjectKind"] = kind;
        draft["scopeType"] = scope;
        if (scopeId is { } id)
        {
            draft["scopeId"] = id.ToString();
        }

        return draft;
    }

    private static JsonObject Version(string validFrom, JsonObject[] levels, JsonObject escalation) => new()
    {
        ["validFrom"] = validFrom,
        ["levels"] = new JsonArray([.. levels.Select(static level => level.DeepClone())]),
        ["escalation"] = escalation.DeepClone(),
    };

    private static List<Guid> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!))];

    private static async Task RefusedAsync(HttpClient client, JsonObject draft, string field)
    {
        var (status, problem, _, _) = await SendAsync(client, HttpMethod.Post, Path, draft, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Location)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body, Guid? key, string? ifMatch)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        }

        if (key is { } idempotency)
        {
            request.Headers.Add("Idempotency-Key", idempotency.ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString(), response.Headers.Location?.OriginalString);
    }
}

/// <summary>A copy of a JSON object with one property replaced, for the bodies of the tests.</summary>
internal static class JsonObjectExtensions
{
    public static JsonObject Set(this JsonObject node, string name, JsonNode? value)
    {
        var copy = node.DeepClone().AsObject();
        copy[name] = value;
        return copy;
    }
}
