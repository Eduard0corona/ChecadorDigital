using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Http;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The legal holds through the API (BLK-F1-033 part 33d; RF-AUT-008, D28 limited by D56, 07 <c>/legal-holds</c>): real tokens of Jornada.Identity, the
/// endpoints of the Compliance module in Jornada.Api, the subjects of Organization, the lock of the legal holds of the tenant that the pipeline of personal
/// data takes, the row-level security of <c>compl</c>, the outbox and the audit log.
/// </summary>
public sealed class LegalHoldEndpointsTests(SqlServerFixture sql)
{
    private const string Holds = "/api/v1/legal-holds";

    private const string AddressJson =
        """{"street":"Calle 60","exteriorNumber":"1","neighborhood":"Centro","postalCode":"97000","municipality":"Merida","stateCode":"31"}""";

    private const string CaseReference = "JL-77/2027 Ana Pérez";

    private const string Reason = "Demanda laboral de Ana Pérez";

    private const string ReleaseReason = "Sentencia firme a favor de Ana Pérez";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_hold_is_placed_listed_and_released_once_with_its_events_and_an_audit_log_that_keeps_only_digests_of_its_free_text()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (adminClient, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var admin = adminClient;
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);

        var (status, placed, etag, location) = await SendAsync(
            admin, HttpMethod.Post, Holds, Draft("WorkSite", site, ["Selfie", "TimeRecord"], "2027-01-01", "2027-06-30", "  " + CaseReference + " "));

        status.ShouldBe(HttpStatusCode.Created, placed.ToJsonString());
        var id = (string)placed["id"]!;
        location.ShouldBe($"{Holds}?scopeType=WorkSite&scopeId={site:D}");
        etag.ShouldBe((string?)placed["etag"]);
        ((string?)placed["scopeType"], (string?)placed["scopeId"], (string?)placed["status"]).ShouldBe(("WorkSite", site.ToString("D"), "Active"));
        placed["categories"]!.AsArray().Select(static c => (string)c!).ShouldBe(["TimeRecord", "Selfie"], "in the order of the categories");
        ((string?)placed["periodFrom"], (string?)placed["periodTo"]).ShouldBe(("2027-01-01", "2027-06-30"));
        ((string?)placed["caseReference"]).ShouldBe(CaseReference, "kept without the spaces at its ends");
        ((string?)placed["placedByUserId"]).ShouldBe(adminId.ToString("D"));
        placed["releasedAt"].ShouldBeNull();

        // The list: every hold of the tenant, and the ones of a subject, of a kind or of a state.
        var (_, all, _, _) = await SendAsync(admin, HttpMethod.Get, Holds);
        all["items"]!.AsArray().Select(static item => (string)item!["id"]!).ShouldBe([id]);
        ((string?)all["items"]![0]!["placedAt"]).ShouldBe((string?)placed["placedAt"], "what is recorded is what was answered");
        all["nextCursor"].ShouldBeNull();
        (await IdsAsync(admin, $"{Holds}?status=Active&scopeType=WorkSite&scopeId={site}")).ShouldBe([id]);
        (await IdsAsync(admin, $"{Holds}?status=Released")).ShouldBeEmpty();
        (await IdsAsync(admin, $"{Holds}?scopeType=Employee")).ShouldBeEmpty();

        // The release needs the version read (428 without it, 412 with another one) and a reason; then it applies once.
        var release = $"{Holds}/{id}/release";
        (await SendAsync(admin, HttpMethod.Post, release, Release(ReleaseReason))).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await SendAsync(admin, HttpMethod.Post, release, Release(ReleaseReason), EntityTagOf(9))).Status.ShouldBe(HttpStatusCode.PreconditionFailed);
        var (missing, missingBody, _, _) = await SendAsync(admin, HttpMethod.Post, release, Release(" "), etag);
        missing.ShouldBe(HttpStatusCode.BadRequest);
        missingBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["reason"]);

        var (releasedStatus, released, releasedTag, _) = await SendAsync(admin, HttpMethod.Post, release, Release(ReleaseReason), etag);
        releasedStatus.ShouldBe(HttpStatusCode.OK, released.ToJsonString());
        ((string?)released["status"], (string?)released["releaseReason"], (string?)released["releasedByUserId"]).ShouldBe(("Released", ReleaseReason, adminId.ToString("D")));
        released["releasedAt"].ShouldNotBeNull();
        releasedTag.ShouldNotBe(etag);
        (await IdsAsync(admin, $"{Holds}?status=Released")).ShouldBe([id]);

        var (again, againBody, _, _) = await SendAsync(admin, HttpMethod.Post, release, Release("Otra vez"), releasedTag);
        again.ShouldBe(HttpStatusCode.Conflict);
        ((string?)againBody["code"]).ShouldBe("InvalidStateTransition");

        // The row: its content as it was placed; only the columns of the release changed.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT h.ScopeType, h.CaseReference, h.Reason, h.Status, h.ReleasedByUserId, h.ReleaseReason, h.UpdatedByUserId, h.CreatedByUserId,
                    (SELECT STRING_AGG(c.DataCategory, ',') WITHIN GROUP (ORDER BY c.DataCategory) FROM compl.LegalHoldCategory AS c WHERE c.LegalHoldId = h.Id)
                FROM compl.LegalHold AS h WHERE h.Id = @id;
                """;
            command.Parameters.AddWithValue("@id", Guid.Parse(id));
            await using var reader = await command.ExecuteReaderAsync(Token);
            (await reader.ReadAsync(Token)).ShouldBeTrue();
            (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)).ShouldBe(("WorkSite", CaseReference, Reason, "Released"));
            (reader.GetGuid(4), reader.GetString(5), reader.GetGuid(6), reader.GetGuid(7)).ShouldBe((adminId, ReleaseReason, adminId, adminId));
            reader.GetString(8).ShouldBe("Selfie,TimeRecord");
        }

        // The events carry ids and the kind of scope (its fixed number), never the case or the reason.
        var events = await OutboxAsync(identity.Database);
        events.Select(static e => e.Type).ShouldBe(["LegalHoldPlacedV1", "LegalHoldReleasedV1"]);
        foreach (var (_, payload) in events)
        {
            payload.Select(static pair => pair.Key).Order(StringComparer.Ordinal).ShouldBe(["legalHoldId", "scopeId", "scopeType"]);
            ((string?)payload["legalHoldId"], (int)payload["scopeType"]!, (string?)payload["scopeId"]).ShouldBe((id, 1, site.ToString("D")));
        }

        // The audit log: the placement and the release, chained; the case, the reason and the reason of the release only as digests.
        var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        rows.Select(static row => (row.Action, row.EntityType, row.EntityId, row.ActorRole)).ShouldBe(
        [
            ("LegalHoldPlaced", "LegalHold", id, "TenantAdmin"),
            ("LegalHoldReleased", "LegalHold", id, "TenantAdmin"),
        ]);
        var placement = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
        placement.Select(static change => (string)change!["field"]!).ShouldBe(["scopeType", "scopeId", "categories", "periodFrom", "periodTo", "status", "caseReference", "reason"]);
        placement[2]!["after"]!.AsArray().Select(static c => (string)c!).ShouldBe(["TimeRecord", "Selfie"]);
        foreach (var personal in new[] { placement[6]!, placement[7]! })
        {
            ((bool)personal["changed"]!).ShouldBeTrue();
            ((string?)personal["digest"]).ShouldNotBeNullOrEmpty();
        }

        var releaseChanges = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray();
        releaseChanges.Select(static change => (string)change!["field"]!).ShouldBe(["status", "releaseReason"]);
        ((string?)releaseChanges[0]!["before"], (string?)releaseChanges[0]!["after"]).ShouldBe(("Active", "Released"));
        ((string?)releaseChanges[1]!["digest"]).ShouldNotBeNullOrEmpty();
        foreach (var row in rows)
        {
            foreach (var clear in new[] { "JL-77/2027", "Ana Pérez", "Demanda laboral", "Sentencia firme" })
            {
                row.ChangesJson!.ShouldNotContain(clear, Case.Insensitive);
            }
        }

        var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.ToString());
    }

    [Fact]
    public async Task A_hold_needs_a_known_subject_of_the_tenant_and_a_refused_one_writes_nothing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (adminClient, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var admin = adminClient;
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
        var otherTenantSite = await WorkSiteAsync(identity.Database, TestDatabase.TenantB);
        var employer = await EmployerAsync(identity.Database, TestDatabase.TenantA);
        var otherTenantEmployer = await EmployerAsync(identity.Database, TestDatabase.TenantB);

        // The body: each problem on its field, all at once.
        var (invalid, invalidBody, _, _) = await SendAsync(
            admin, HttpMethod.Post, Holds, new JsonObject { ["scopeType"] = "worksite", ["categories"] = new JsonArray("Location", "Location"), ["periodFrom"] = "2027-02-30" });
        invalid.ShouldBe(HttpStatusCode.BadRequest, invalidBody.ToJsonString());
        invalidBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["scopeType", "categories", "periodFrom", "caseReference", "reason"], ignoreOrder: true);
        await ExpectInvalidAsync(admin, Draft("WorkSite", site, []), "categories");
        await ExpectInvalidAsync(admin, Draft("WorkSite", null, ["Location"]), "scopeId");
        await ExpectInvalidAsync(admin, Draft("WorkSite", site, ["Location"], "2027-07-01", "2027-06-30"), "periodTo");

        // A subject of another tenant, or of another kind, or that does not exist: 404, the same answer for all.
        (await SendAsync(admin, HttpMethod.Post, Holds, Draft("WorkSite", otherTenantSite, ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Holds, Draft("Employer", otherTenantEmployer, ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Holds, Draft("Employee", site, ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Holds, Draft("Employer", Guid.CreateVersion7(), ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Holds, Draft("Tenant", TestDatabase.TenantB.Value, ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHold;")).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHoldCategory;")).ShouldBe(0);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await OutboxAsync(identity.Database)).ShouldBeEmpty();

        // A worker, an employer and the tenant of the caller (named or not).
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TenantA);
        var employee = await ApiServer.HireAsync(identity.Database, TenantA, worker);
        var onEmployee = await PlacedAsync(admin, Draft("Employee", employee, ["TimeRecord"]));
        var onEmployer = await PlacedAsync(admin, Draft("Employer", employer, ["Requests", "Audit"]));
        var onTenant = await PlacedAsync(admin, Draft("Tenant", null, ["Notifications"]));
        ((string?)onTenant["scopeId"]).ShouldBe(TenantA.ToString("D"), "a hold of the tenant names the tenant of the caller");
        ((string?)(await PlacedAsync(admin, Draft("Tenant", TenantA, ["Account"])))["scopeId"]).ShouldBe(TenantA.ToString("D"));
        ((string?)onEmployee["scopeId"], (string?)onEmployer["scopeId"]).ShouldBe((employee.ToString("D"), employer.ToString("D")));

        // The list: a subject needs its kind; one of another tenant is not found, one without holds is an empty page.
        var (noKind, noKindBody, _, _) = await SendAsync(admin, HttpMethod.Get, $"{Holds}?scopeId={site}");
        noKind.ShouldBe(HttpStatusCode.BadRequest);
        noKindBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["scopeType"]);
        (await SendAsync(admin, HttpMethod.Get, $"{Holds}?scopeType=WorkSite&scopeId={otherTenantSite}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Holds}?scopeType=Employee&scopeId={site}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await IdsAsync(admin, $"{Holds}?scopeType=WorkSite&scopeId={site}")).ShouldBeEmpty();
        (await IdsAsync(admin, $"{Holds}?scopeType=Employer&scopeId={employer}")).ShouldBe([(string)onEmployer["id"]!]);

        // Pages of two, the newest first, with a cursor tied to its filters.
        var (_, first, _, _) = await SendAsync(admin, HttpMethod.Get, $"{Holds}?limit=2");
        var cursor = (string)first["nextCursor"]!;
        var (_, second, _, _) = await SendAsync(admin, HttpMethod.Get, $"{Holds}?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        second["nextCursor"].ShouldBeNull();
        first["items"]!.AsArray().Concat(second["items"]!.AsArray()).Select(static item => (string)item!["id"]!)
            .ShouldBe(await IdsAsync(admin, Holds), "the two pages are the list, the newest first");
        (await IdsAsync(admin, Holds)).Count.ShouldBe(4);
        (await SendAsync(admin, HttpMethod.Get, $"{Holds}?limit=2&status=Active&cursor={Uri.EscapeDataString(cursor)}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Select(static row => row.ActorUserId).Distinct().ShouldBe([adminId]);
    }

    [Fact]
    public async Task Only_the_administrator_places_and_releases_a_hold_and_each_reader_sees_the_holds_of_what_it_reaches()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = (await PersonAsync(identity, api, Roles.TenantAdmin)).Client;
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
        var otherSite = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
        using var hr = (await PersonAsync(identity, api, Roles.HrGeneralist)).Client;
        using var siteHr = (await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", site)).Client;
        using var auditor = (await PersonAsync(identity, api, Roles.Auditor)).Client;
        using var payroll = (await PersonAsync(identity, api, Roles.Payroll)).Client;
        using var employee = (await PersonAsync(identity, api, Roles.Employee, "Self")).Client;

        var (worker, siteEmployer) = await WorkerAsync(identity.Database, TestDatabase.TenantA, site);
        var (otherWorker, _) = await WorkerAsync(identity.Database, TestDatabase.TenantA, otherSite);

        var onSite = await PlacedAsync(admin, Draft("WorkSite", site, ["Location"]));
        var onOtherSite = await PlacedAsync(admin, Draft("WorkSite", otherSite, ["Location"]));
        var onTenant = await PlacedAsync(admin, Draft("Tenant", null, ["Location"]));
        var onWorker = await PlacedAsync(admin, Draft("Employee", worker, ["TimeRecord"]));
        var onOtherWorker = await PlacedAsync(admin, Draft("Employee", otherWorker, ["TimeRecord"]));
        var onEmployer = await PlacedAsync(admin, Draft("Employer", siteEmployer, ["Requests"]));

        // HR holds LegalHold.Manage only by an explicit grant, which reaches nothing yet: it fails closed with 404 and writes nothing. The release is of
        // Retention.Manage, the administrator's; the auditor and payroll never place one.
        var holdsBefore = await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHold;");
        (await SendAsync(hr, HttpMethod.Post, Holds, Draft("WorkSite", site, ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(siteHr, HttpMethod.Post, Holds, Draft("WorkSite", site, ["Location"]))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHold;")).ShouldBe(holdsBefore);
        foreach (var refused in new[] { auditor, payroll, employee })
        {
            (await SendAsync(refused, HttpMethod.Post, Holds, Draft("WorkSite", site, ["Location"]))).Status.ShouldBe(HttpStatusCode.Forbidden);
        }

        foreach (var refused in new[] { hr, auditor, payroll, employee })
        {
            (await SendAsync(refused, HttpMethod.Post, $"{Holds}/{(string)onSite["id"]!}/release", Release("No"), (string)onSite["etag"]!)).Status
                .ShouldBe(HttpStatusCode.Forbidden);
        }

        // Who reaches the whole tenant sees every hold. HR of a work site sees the hold of its site and the one of the worker assigned to it, and not the one
        // of the employer that operates there: a scope of a work site reaches no employer (ListLegalHoldsHandler.VisibleAsync). Payroll and the worker have
        // no Retention.View.
        string[] every =
        [
            (string)onEmployer["id"]!, (string)onOtherWorker["id"]!, (string)onWorker["id"]!, (string)onTenant["id"]!, (string)onOtherSite["id"]!,
            (string)onSite["id"]!,
        ];
        (await IdsAsync(hr, Holds)).ShouldBe(every);
        (await IdsAsync(auditor, Holds)).ShouldBe(every);
        (await IdsAsync(siteHr, Holds)).ShouldBe([(string)onWorker["id"]!, (string)onSite["id"]!]);
        (await IdsAsync(siteHr, $"{Holds}?scopeType=Employee&scopeId={worker}")).ShouldBe([(string)onWorker["id"]!]);

        // A subject the scope does not reach is not found, the same answer as one that does not exist (SEC-003).
        (await SendAsync(siteHr, HttpMethod.Get, $"{Holds}?scopeType=Employee&scopeId={otherWorker}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(siteHr, HttpMethod.Get, $"{Holds}?scopeType=Employer&scopeId={siteEmployer}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(siteHr, HttpMethod.Get, $"{Holds}?scopeType=WorkSite&scopeId={otherSite}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(siteHr, HttpMethod.Get, $"{Holds}?scopeType=Tenant&scopeId={TenantA}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(payroll, HttpMethod.Get, Holds)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(employee, HttpMethod.Get, Holds)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_holds_of_another_tenant_are_neither_listed_nor_released()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = (await PersonAsync(identity, api, Roles.TenantAdmin)).Client;
        var (foreign, etag) = await InsertHoldAsync(identity.Database, TestDatabase.TenantB, await WorkSiteAsync(identity.Database, TestDatabase.TenantB));

        (await IdsAsync(admin, Holds)).ShouldBeEmpty();
        (await SendAsync(admin, HttpMethod.Post, $"{Holds}/{foreign}/release", Release("Ajena"), etag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHold WHERE Status = 'Active';", TestDatabase.TenantB)).ShouldBe(1, "untouched");
        (await OutboxAsync(identity.Database)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Placing_and_releasing_a_hold_wait_for_the_lock_of_the_legal_holds_of_the_tenant_and_give_up_without_writing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = (await PersonAsync(identity, api, Roles.TenantAdmin)).Client;
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA);
        var (held, etag) = await InsertHoldAsync(identity.Database, TestDatabase.TenantA, site);

        // Another operation of the tenant (the pipeline of personal data) holds the lock for longer than the wait: neither call writes anything.
        await using (await LockAsync(identity.Database))
        {
            var (busy, busyBody, _, _) = await SendAsync(admin, HttpMethod.Post, Holds, Draft("WorkSite", site, ["Location"]));
            busy.ShouldBe(HttpStatusCode.Conflict, busyBody.ToJsonString());
            ((string?)busyBody["code"]).ShouldBe("RetentionBusy");
            var (busyRelease, busyReleaseBody, _, _) = await SendAsync(admin, HttpMethod.Post, $"{Holds}/{held}/release", Release("Fin"), etag);
            busyRelease.ShouldBe(HttpStatusCode.Conflict);
            ((string?)busyReleaseBody["code"]).ShouldBe("RetentionBusy");
        }

        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHold;")).ShouldBe(1);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM compl.LegalHold WHERE Status = 'Released';")).ShouldBe(0);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await OutboxAsync(identity.Database)).ShouldBeEmpty();

        // Held for a moment: the placement waits for it and then goes through.
        var lockHolder = await LockAsync(identity.Database);
        var placing = SendAsync(admin, HttpMethod.Post, Holds, Draft("WorkSite", site, ["Location"]));
        await Task.Delay(TimeSpan.FromSeconds(1), Token);
        placing.IsCompleted.ShouldBeFalse("the placement waits for the lock");
        await lockHolder.DisposeAsync();
        (await placing).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{Holds}/{held}/release", Release("Fin"), etag)).Status.ShouldBe(HttpStatusCode.OK);
        (await OutboxAsync(identity.Database)).Select(static e => e.Type).ShouldBe(["LegalHoldPlacedV1", "LegalHoldReleasedV1"]);
    }

    private static JsonObject Draft(string scopeType, Guid? scopeId, string[] categories, string? from = null, string? to = null, string caseReference = CaseReference) => new()
    {
        ["scopeType"] = scopeType,
        ["scopeId"] = scopeId?.ToString(),
        ["categories"] = new JsonArray([.. categories.Select(static category => (JsonNode)JsonValue.Create(category))]),
        ["periodFrom"] = from,
        ["periodTo"] = to,
        ["caseReference"] = caseReference,
        ["reason"] = Reason,
    };

    private static JsonObject Release(string reason) => new() { ["reason"] = reason };

    private static string EntityTagOf(byte last) => EntityTags.Format([0, 0, 0, 0, 0, 0, 0, last]);

    private static async Task<JsonObject> PlacedAsync(HttpClient client, JsonObject draft)
    {
        var (status, body, _, _) = await SendAsync(client, HttpMethod.Post, Holds, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, JsonObject body, string field)
    {
        var (status, reply, _, _) = await SendAsync(client, HttpMethod.Post, Holds, body);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], field);
    }

    /// <summary>The ids of a page, in its order.</summary>
    private static async Task<List<string>> IdsAsync(HttpClient client, string path)
    {
        var (status, page, _, _) = await SendAsync(client, HttpMethod.Get, path);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return [.. page["items"]!.AsArray().Select(static item => (string)item!["id"]!)];
    }

    /// <summary>The legal holds' events in the outbox, in the order they were written.</summary>
    private static async Task<List<(string Type, JsonObject Payload)>> OutboxAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT o.Type, o.PayloadJson FROM outbox.OutboxMessage AS o WHERE o.Type LIKE 'LegalHold%' ORDER BY o.Id;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, JsonObject)> events = [];
        while (await reader.ReadAsync(Token))
        {
            events.Add((reader.GetString(0), JsonNode.Parse(reader.GetString(1))!.AsObject()));
        }

        return events;
    }

    /// <summary>
    /// The lock of the legal holds of tenant A, held by another session (as the pipeline of personal data holds it) until it is disposed. The lock is of the
    /// session, and a pooled connection keeps its session when it is closed, so the disposal releases it first.
    /// </summary>
    private static async Task<HeldLock> LockAsync(TestDatabase database)
    {
        var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @granted;";
        command.Parameters.AddWithValue("@resource", HeldLock.Resource);
        ((int)(await command.ExecuteScalarAsync(Token))!).ShouldBeGreaterThanOrEqualTo(0);
        return new HeldLock(connection);
    }

    private static async Task<int> CountAsync(TestDatabase database, string query, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>An active hold of a work site for the coordinates (as the owner, through RLS), placed long ago, with its entity tag.</summary>
    private static async Task<(Guid Id, string Etag)> InsertHoldAsync(TestDatabase database, TenantId tenant, Guid site)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @version TABLE (RowVersion binary(8));
            INSERT INTO compl.LegalHold (Id, TenantId, ScopeType, ScopeId, CaseReference, Reason, Status, PlacedByUserId, PlacedAtUtc)
            OUTPUT inserted.RowVersion INTO @version
            VALUES (@id, @tenant, 'WorkSite', @site, N'JL-1/2026', N'Demanda', 'Active', NEWID(), '2026-06-01T12:00:00');
            INSERT INTO compl.LegalHoldCategory (TenantId, LegalHoldId, DataCategory) VALUES (@tenant, @id, 'Location');
            SELECT RowVersion FROM @version;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", site);
        var version = (byte[])(await command.ExecuteScalarAsync(Token))!;
        return (id, EntityTags.Format(version));
    }

    /// <summary>An active employer of the tenant (as the owner, through RLS).</summary>
    private static async Task<Guid> EmployerAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, FiscalAddressJson, Jurisdiction, Status)
            VALUES (@id, @tenant, N'Retenciones', @rfc, 'Moral', @address, 'Federal', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@rfc", Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ") + "990101" + Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        command.Parameters.AddWithValue("@address", AddressJson);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>An active work site of the tenant with a new employer that operates at it (as the owner, through RLS).</summary>
    private static async Task<Guid> WorkSiteAsync(TestDatabase database, TenantId tenant)
    {
        var employer = await EmployerAsync(database, tenant);
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@id, @tenant, @code, N'Centro', 'Office', @address, 'America/Mexico_City', 'Active');
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @id, @employer, '2026-01-01');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", "RET-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        command.Parameters.AddWithValue("@address", AddressJson);
        command.Parameters.AddWithValue("@employer", employer);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>
    /// A worker of the tenant assigned to <paramref name="site"/> since 2026-01-01, with a labour relation with the employer that operates there (as the owner,
    /// through RLS). Returns the worker and that employer.
    /// </summary>
    private static async Task<(Guid Employee, Guid Employer)> WorkerAsync(TestDatabase database, TenantId tenant, Guid site)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @employer uniqueidentifier = (SELECT EmployerId FROM org.WorkSiteEmployer WHERE TenantId = @tenant AND WorkSiteId = @site);
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@id, @tenant, N'Persona', N'Retenida', N'Persona', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), @tenant, @id, @employer, @number, '2026-01-01', '2026-01-01', 0, 'Weekly');
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom) VALUES (NEWID(), @tenant, @id, @site, '2026-01-01');
            SELECT @employer;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@number", "R-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        var employer = (Guid)(await command.ExecuteScalarAsync(Token))!;
        return (id, employer);
    }

    private static string Random(int length, string alphabet) =>
        string.Create(length, alphabet, static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static async Task<(HttpClient Client, Guid Person)> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>) and returns its status, body, ETag and location.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Etag, string? Location)> SendAsync(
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
        var etag = response.Headers.TryGetValues("ETag", out var values) ? values.Single() : null;
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), etag, response.Headers.Location?.OriginalString);
    }

    /// <summary>The lock of <see cref="LockAsync"/>: released, then its connection closed.</summary>
    private sealed class HeldLock(SqlConnection connection) : IAsyncDisposable
    {
        public static readonly string Resource = $"compl.LegalHold/{TenantA:N}";

        public async ValueTask DisposeAsync()
        {
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";
                command.Parameters.AddWithValue("@resource", Resource);
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }

            await connection.DisposeAsync();
        }
    }
}
