using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The audit log through the API (BLK-F1-003 part 3c-3c; 07 API-Admin-Policies <c>GET /audit-entries</c>, RF-ADM-017, SEC-045): newest first by pages, its
/// filters, the bytes of each entry that a verifier rebuilds and checks against the head, the scope of <c>Audit.View</c> (07 §2.3) and 404 for a person or
/// an entity out of reach. The entries are those the real commands write, with the real tokens of Jornada.Identity.
/// </summary>
public sealed class AuditLogEndpointTests(SqlServerFixture sql)
{
    private const string AuditEntries = "/api/v1/audit-entries";

    private const string Employers = "/api/v1/employers";

    private const string WorkSites = "/api/v1/work-sites";

    private const string Workers = "/api/v1/employees";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_017_the_audit_log_reads_newest_first_by_pages_and_filters_and_a_verifier_rebuilds_each_entry_from_the_api_up_to_the_head()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (auditor, _) = await PersonAsync(identity, api, Roles.Auditor);
        var employer = await CreatedIdAsync(admin, Employers, MoralEmployer("CPR990101AB1"));
        var site = await CreatedIdAsync(admin, WorkSites, WorkSite("CDMX-01", employer));
        var (status, gloria, etag) = await SendAsync(hr, HttpMethod.Post, Workers, Worker("E-001", employer, site, "Gloria", "gloria@example.com"));
        status.ShouldBe(HttpStatusCode.Created, gloria.ToJsonString());
        var gloriaId = (string)gloria["id"]!;
        var brunoId = await CreatedIdAsync(hr, Workers, Worker("E-002", employer, site, "Bruno", email: null));
        (await SendAsync(hr, HttpMethod.Put, $"{Workers}/{gloriaId}", Person("Gloria", "gloria.hernandez@example.com"), etag)).Status.ShouldBe(HttpStatusCode.OK);

        // The auditor reads all of it, newest first; the text of the answer has no personal value in clear (06 ENT-AuditEntry).
        var (read, page, _) = await SendAsync(auditor, HttpMethod.Get, AuditEntries);
        read.ShouldBe(HttpStatusCode.OK);
        page.ToJsonString().ShouldNotContain("gloria", Case.Insensitive);
        page.ToJsonString().ShouldNotContain("Hern");
        page["nextCursor"].ShouldBeNull();
        var all = Items(page);
        all.Select(static entry => ((long)entry["seq"]!, (string)entry["action"]!, (string)entry["entityId"]!)).ShouldBe(
        [
            (5, "EmployeeUpdated", gloriaId), (4, "EmployeeCreated", brunoId), (3, "EmployeeCreated", gloriaId), (2, "WorkSiteCreated", site),
            (1, "EmployerCreated", employer),
        ]);
        all.Take(3).ShouldAllBe(entry => (string)entry["actor"]!["userId"]! == hrId.ToString() && (string)entry["actor"]!["role"]! == "HrGeneralist");
        all.Skip(3).ShouldAllBe(entry => (string)entry["actor"]!["userId"]! == adminId.ToString() && (string)entry["actor"]!["role"]! == "TenantAdmin");
        all.ShouldAllBe(entry => (string)entry["actor"]!["kind"]! == "User" && !(bool)entry["actor"]!["assistedAccess"]!);
        var email = all[0]["changes"]!.AsArray().Single(static change => (string)change!["field"]! == "email")!;
        email["changed"]!.GetValue<bool>().ShouldBeTrue();
        email["before"].ShouldBeNull("a personal field says it changed and its digest, never its value");

        // The bytes of the API rebuild the log: each entry follows the one before it from the genesis, and the last one is the head of the tenant.
        var verification = AuditChainVerifier.Verify(TenantA, all.AsEnumerable().Reverse().Select(Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.ToString());

        // By pages of two: the same entries, in the same order, and the last page has no cursor.
        List<JsonObject> paged = [];
        string? cursor = null;
        do
        {
            var (pageStatus, next, _) = await SendAsync(auditor, HttpMethod.Get, $"{AuditEntries}?limit=2{(cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}")}");
            pageStatus.ShouldBe(HttpStatusCode.OK);
            Items(next).Count.ShouldBeLessThanOrEqualTo(2);
            paged.AddRange(Items(next));
            cursor = (string?)next["nextCursor"];
        }
        while (cursor is not null);
        paged.Select(static entry => (long)entry["seq"]!).ShouldBe([5, 4, 3, 2, 1]);

        // Each filter, alone and together, against the same entries filtered here.
        await ExpectAsync(auditor, $"?actor={hrId}", all.Where(entry => (string)entry["actor"]!["userId"]! == hrId.ToString()));
        await ExpectAsync(auditor, $"?entityType=Employee&entityId={gloriaId}", all.Where(entry => (string)entry["entityId"]! == gloriaId));
        await ExpectAsync(auditor, $"?entityId={site}", all.Where(entry => (string)entry["entityId"]! == site));
        await ExpectAsync(auditor, "?action=EmployeeCreated", all.Where(static entry => (string)entry["action"]! == "EmployeeCreated"));
        await ExpectAsync(auditor, $"?actor={adminId}&action=WorkSiteCreated", all.Where(static entry => (long)entry["seq"]! == 2));
        var from = Instant(all[2]);
        var to = Instant(all[0]);
        await ExpectAsync(auditor, $"?fromInstant={Text(from)}", all.Where(entry => Instant(entry) >= from));
        await ExpectAsync(auditor, $"?toInstant={Text(from)}", all.Where(entry => Instant(entry) < from));
        await ExpectAsync(auditor, $"?fromInstant={Text(from)}&toInstant={Text(to)}", all.Where(entry => Instant(entry) >= from && Instant(entry) < to));
        await ExpectAsync(auditor, $"?fromInstant={Uri.EscapeDataString(from.ToOffset(TimeSpan.FromHours(-6)).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture))}", all.Where(entry => Instant(entry) >= from));
        await ExpectAsync(auditor, $"?actor={hrId}&entityType=WorkSite", []);
    }

    [Fact]
    public async Task The_audit_log_refuses_a_filter_a_page_or_a_cursor_it_cannot_read_and_a_cursor_of_another_query()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        await CreatedIdAsync(admin, Employers, MoralEmployer("CPR990101AB1"));
        await CreatedIdAsync(admin, Employers, MoralEmployer("SAL010101AB2"));

        foreach (var (query, field) in new[]
        {
            ($"actor={Guid.Empty}", "actor"),
            ("entityType=1Employee", "entityType"),
            ("entityType=Employee-Record", "entityType"),
            ($"entityId={new string('a', 65)}", "entityId"),
            ("entityId=con%20espacio", "entityId"),
            ("entityId=%C3%B1", "entityId"),
            ("action=Employee_Updated", "action"),
            ($"action={new string('A', 65)}", "action"),
            ("fromInstant=2026-13-01T00:00:00Z", "fromInstant"),
            ("fromInstant=2026-12-01", "fromInstant"),
            ("toInstant=2026-12-01T00:00:00", "toInstant"),
            ("fromInstant=0000-06-01T00:00:00Z", "fromInstant"), // NodaTime reads the year 0; the column does not (MAJOR of #123)
            ("toInstant=0001-01-01T00:00:00%2B01:00", "toInstant"), // before 0001-01-01T00:00:00Z
            ("toInstant=9999-12-31T23:00:00-05:00", "toInstant"), // past the instants NodaTime holds: ToInstant would overflow
            ("fromInstant=2026-12-01T00:00:00Z&toInstant=2026-12-01T00:00:00Z", "toInstant"),
            ("fromInstant=2026-12-01T00:00:00Z&toInstant=2026-11-30T23:59:59.999Z", "toInstant"),
            ("limit=0", "limit"),
            ("limit=201", "limit"),
            ("cursor=no-es-un-cursor", "cursor"),
        })
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?{query}");
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            body["errors"]!.AsObject().Select(static error => error.Key).ShouldContain(field, query);
        }

        // A cursor is of its query: the one of the whole log does not page the entries of a person, nor one made by hand that names no position.
        var (_, first, _) = await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?limit=1");
        var cursor = Uri.EscapeDataString((string)first["nextCursor"]!);
        (await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?limit=1&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?limit=1&actor={adminId}&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?limit=1&action=EmployerCreated&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        foreach (var made in new[] { "0", "-1", "9223372036854775808", "1.5", "01x" })
        {
            var forged = Uri.EscapeDataString(new Jornada.Infrastructure.Http.NameCursor(made, Guid.Empty).Encode(Filters()));
            (await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?cursor={forged}")).Status.ShouldBe(HttpStatusCode.BadRequest, made);
        }

        var later = Uri.EscapeDataString(new Jornada.Infrastructure.Http.NameCursor("2", Guid.Empty).Encode(Filters()));
        var (_, after, _) = await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?cursor={later}");
        Items(after).Select(static entry => (long)entry["seq"]!).ShouldBe([1], "a cursor only says where a page of what the caller reaches starts");
    }

    [Fact]
    public async Task A_person_who_never_belonged_or_an_entity_without_entries_in_reach_is_not_found_and_without_the_permission_the_answer_is_403()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await CreatedIdAsync(admin, Employers, MoralEmployer("CPR990101AB1"));
        var (other, otherId) = await PersonAsync(identity, api, Roles.TenantAdmin, TenantB);
        var elsewhere = await CreatedIdAsync(other, Employers, MoralEmployer("SAL010101AB2"));

        // A person of another tenant, or a made-up one, does not exist here (07 §1.7); nor an entity of another tenant, a made-up one or one never audited.
        foreach (var query in new[] { $"actor={otherId}", $"actor={Guid.CreateVersion7()}", $"entityId={elsewhere}", $"entityId={Guid.CreateVersion7()}", $"entityType=WorkSite&entityId={employer}" })
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?{query}");
            status.ShouldBe(HttpStatusCode.NotFound, query);
            body["code"]!.GetValue<string>().ShouldBe("NotFound");
        }

        var (own, page, _) = await SendAsync(other, HttpMethod.Get, AuditEntries);
        own.ShouldBe(HttpStatusCode.OK);
        Items(page).Select(static entry => (string)entry["entityId"]!).ShouldBe([elsewhere], "each tenant reads its own log only (SEC-003)");

        // The history of a person who left stays theirs: a revoked membership still names someone who belonged.
        var (gone, goneId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var departed = await CreatedIdAsync(gone, Employers, MoralEmployer("DEP020202AB3"));
        await identity.SetMembershipStatusAsync(goneId, TenantA, MembershipStatus.Revoked);
        var (left, history, _) = await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?actor={goneId}");
        left.ShouldBe(HttpStatusCode.OK);
        Items(history).Select(static entry => (string)entry["entityId"]!).ShouldBe([departed]);
        (await SendAsync(admin, HttpMethod.Get, $"{AuditEntries}?actor={adminId}&entityId={employer}")).Status.ShouldBe(HttpStatusCode.OK);

        // Payroll does not hold Audit.View (07 §2.3): 403 before anything is read.
        var (payroll, _) = await PersonAsync(identity, api, Roles.Payroll);
        (await SendAsync(payroll, HttpMethod.Get, AuditEntries)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, $"{AuditEntries}?actor={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task With_a_scope_smaller_than_the_tenant_only_the_entries_of_the_workers_reached_today_are_visible_and_a_conditional_grant_sees_none()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await CreatedIdAsync(admin, Employers, MoralEmployer("CPR990101AB1"));
        var monterrey = await CreatedIdAsync(admin, WorkSites, WorkSite("MTY-01", employer));
        var guadalajara = await CreatedIdAsync(admin, WorkSites, WorkSite("GDL-01", employer));
        var ana = await CreatedIdAsync(admin, Workers, Worker("E-001", employer, monterrey, "Ana", email: null));
        var bruno = await CreatedIdAsync(admin, Workers, Worker("E-002", employer, guadalajara, "Bruno", email: null));

        // HR and the auditor of Monterrey see only the entries of Ana; Bruno, the structure and the roles are outside their scope (404 by id).
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist, scope: "WorkSite", scopeId: Guid.Parse(monterrey));
        var (auditor, _) = await PersonAsync(identity, api, Roles.Auditor, scope: "WorkSite", scopeId: Guid.Parse(monterrey));
        foreach (var caller in new[] { hr, auditor })
        {
            var (status, page, _) = await SendAsync(caller, HttpMethod.Get, AuditEntries);
            status.ShouldBe(HttpStatusCode.OK);
            Items(page).Select(static entry => ((string)entry["action"]!, (string)entry["entityId"]!)).ShouldBe([("EmployeeCreated", ana)]);
            (await SendAsync(caller, HttpMethod.Get, $"{AuditEntries}?entityId={ana}")).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(caller, HttpMethod.Get, $"{AuditEntries}?entityId={bruno}")).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(caller, HttpMethod.Get, $"{AuditEntries}?entityId={monterrey}")).Status.ShouldBe(HttpStatusCode.NotFound);
            var (byActor, mine, _) = await SendAsync(caller, HttpMethod.Get, $"{AuditEntries}?actor={adminId}&entityType=Employer");
            byActor.ShouldBe(HttpStatusCode.OK, "the person exists; the entries of the structure are outside the scope");
            Items(mine).ShouldBeEmpty();
        }

        // The auditor of the whole tenant sees everything.
        var (everything, _) = await PersonAsync(identity, api, Roles.Auditor);
        var (_, all, _) = await SendAsync(everything, HttpMethod.Get, AuditEntries);
        Items(all).Select(static entry => (string)entry["entityId"]!).ShouldBe([bruno, ana, guadalajara, monterrey, employer]);

        // The device administrator holds Audit.View on the entries about devices only (07 §2.3), a condition nobody resolves yet: it sees none.
        var (devices, _) = await PersonAsync(identity, api, Roles.DeviceAdmin);
        var (allowed, none, _) = await SendAsync(devices, HttpMethod.Get, AuditEntries);
        allowed.ShouldBe(HttpStatusCode.OK);
        Items(none).ShouldBeEmpty();
        (await SendAsync(devices, HttpMethod.Get, $"{AuditEntries}?entityId={ana}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Nor does it tell a member of the tenant from a stranger: every person has no entries in its reach (MINOR of #123).
        foreach (var person in new[] { adminId, Guid.CreateVersion7() })
        {
            var (status, page, _) = await SendAsync(devices, HttpMethod.Get, $"{AuditEntries}?actor={person}");
            status.ShouldBe(HttpStatusCode.OK);
            Items(page).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task The_fixture_of_TST_050_chains_its_entries_as_the_audit_chain_does_and_the_audit_log_still_verifies()
    {
        // Each entry takes its instant from the server with milliseconds that may not end in 0, 3 or 7: sent as datetime, most of them would no longer
        // rebuild the bytes of their hash (MINOR of #123).
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true);
        var actor = Guid.CreateVersion7();
        for (var entry = 1; entry <= 20; entry++)
        {
            (await TestDatabase.AddAuditedActionAsync(database.ConnectionString, TestDatabase.TenantA, actor, "EmployeeUpdated", "Employee", Guid.CreateVersion7().ToString()))
                .ShouldBe(entry);
        }

        var verification = AuditChainVerifier.Verify(
            TestDatabase.TenantA.Value,
            (await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA)).Select(AuditLogRows.Rebuild),
            await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(20);
    }

    [Fact]
    public async Task RNF_023_a_query_of_thirty_days_in_a_year_of_two_hundred_thousand_entries_answers_within_five_seconds()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (auditor, _) = await PersonAsync(identity, api, Roles.Auditor);
        var (_, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);

        // A year of synthetic entries of tenant A (one every ~158 s) and a quarter as many of tenant B over the same year: RLS keeps them apart.
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await SyntheticYearAsync(identity.Database, TestDatabase.TenantA, start, 200_000, hrId, "0000");
        await SyntheticYearAsync(identity.Database, TestDatabase.TenantB, start, 50_000, Guid.CreateVersion7(), "bbbb");
        (await SendAsync(auditor, HttpMethod.Get, $"{AuditEntries}?limit=1")).Status.ShouldBe(HttpStatusCode.OK, "the first request compiles the query");

        // 30 days at the end, in the middle and at the start of the year; with a person, with an action and with an entity; a page of the maximum size.
        var worker = Synthetic("0000", 7);
        foreach (var (from, filter) in new[]
        {
            (start.AddDays(335), string.Empty), (start.AddDays(150), string.Empty), (start, string.Empty),
            (start.AddDays(150), $"&actor={hrId}"), (start.AddDays(150), "&action=EmployeeReassigned"), (start.AddDays(150), $"&entityType=Employee&entityId={worker}"),
        })
        {
            var to = from.AddDays(30);
            var query = $"{AuditEntries}?limit=200&fromInstant={Text(from)}&toInstant={Text(to)}{filter}";
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var (status, page, _) = await SendAsync(auditor, HttpMethod.Get, query);
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            status.ShouldBe(HttpStatusCode.OK, query);
            TestContext.Current.TestOutputHelper?.WriteLine($"RNF-023 {from:yyyy-MM-dd}+30d{filter}: {elapsed.TotalMilliseconds:F0} ms");
            elapsed.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(5), query);
            var items = Items(page);
            items.ShouldNotBeEmpty(query);
            items.ShouldAllBe(entry => Instant(entry) >= from && Instant(entry) < to && ((string)entry["entityId"]!).StartsWith("0000", StringComparison.Ordinal));
            items.Select(static entry => (long)entry["seq"]!).ShouldBeInOrder(SortDirection.Descending);
        }

        // The entries of one person in those 30 days, page after page to the last one, all of them within the same five seconds.
        var window = $"fromInstant={Text(start.AddDays(150))}&toInstant={Text(start.AddDays(180))}&actor={hrId}";
        List<long> seqs = [];
        string? cursor = null;
        var reading = System.Diagnostics.Stopwatch.GetTimestamp();
        do
        {
            var (status, page, _) = await SendAsync(auditor, HttpMethod.Get, $"{AuditEntries}?limit=200&{window}{(cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}")}");
            status.ShouldBe(HttpStatusCode.OK);
            seqs.AddRange(Items(page).Select(static entry => (long)entry["seq"]!));
            cursor = (string?)page["nextCursor"];
        }
        while (cursor is not null);
        var read = System.Diagnostics.Stopwatch.GetElapsedTime(reading);
        TestContext.Current.TestOutputHelper?.WriteLine($"RNF-023 the {seqs.Count} entries of one person in 30 days: {read.TotalMilliseconds:F0} ms");
        read.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(5));
        seqs.Count.ShouldBe(await CountAsync(identity.Database, start.AddDays(150), start.AddDays(180), hrId));
        seqs.ShouldBeUnique();

        // An auditor of one work site where 2,500 workers are adscribed today, beyond the 2,100 parameters of SQL Server: their ids go as one parameter,
        // the 30 days answer within the same five seconds and only with the entries of those workers (500 of the workers with entries are elsewhere).
        var (site, adscribed) = await SyntheticWorkSiteAsync(identity.Database, TestDatabase.TenantA, first: 500, count: 2_500, "0000");
        var (siteAuditor, _) = await PersonAsync(identity, api, Roles.Auditor, scope: "WorkSite", scopeId: site);
        (await SendAsync(siteAuditor, HttpMethod.Get, $"{AuditEntries}?limit=1")).Status.ShouldBe(HttpStatusCode.OK, "the first request compiles the query");

        // The newest page of the site, without a window: the 200 newest entries of its workers, chosen from the index alone. Chosen from whole entries,
        // it read 150,000 of them, and on a busy server it went past the 30 s of a command (CI of #342).
        var newest = System.Diagnostics.Stopwatch.GetTimestamp();
        var (newestStatus, newestPage, _) = await SendAsync(siteAuditor, HttpMethod.Get, $"{AuditEntries}?limit=200");
        var newestElapsed = System.Diagnostics.Stopwatch.GetElapsedTime(newest);
        newestStatus.ShouldBe(HttpStatusCode.OK);
        TestContext.Current.TestOutputHelper?.WriteLine($"RNF-023 the newest page of a work site of {adscribed.Count} workers: {newestElapsed.TotalMilliseconds:F0} ms");
        newestElapsed.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(5));
        Items(newestPage).Select(static entry => (long)entry["seq"]!).ShouldBe(await NewestAsync(identity.Database, adscribed, 200));
        ((string?)newestPage["nextCursor"]).ShouldNotBeNull();

        var ofTheSite = $"{AuditEntries}?limit=200&fromInstant={Text(start.AddDays(150))}&toInstant={Text(start.AddDays(180))}";
        var asking = System.Diagnostics.Stopwatch.GetTimestamp();
        var (siteStatus, sitePage, _) = await SendAsync(siteAuditor, HttpMethod.Get, ofTheSite);
        var answered = System.Diagnostics.Stopwatch.GetElapsedTime(asking);
        siteStatus.ShouldBe(HttpStatusCode.OK);
        TestContext.Current.TestOutputHelper?.WriteLine($"RNF-023 30 days of a work site of {adscribed.Count} workers: {answered.TotalMilliseconds:F0} ms");
        answered.ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(5));
        var ofItsWorkers = Items(sitePage);
        ofItsWorkers.Count.ShouldBe(200);
        ofItsWorkers.ShouldAllBe(entry => (string)entry["entityType"]! == "Employee" && adscribed.Contains((string)entry["entityId"]!));
    }

    /// <summary>
    /// Writes <paramref name="count"/> entries of a tenant spread over a year from <paramref name="start"/> with one set-based insert, as the owner through
    /// row-level security, with random hashes (the chain is not under test here): one in twenty of <paramref name="person"/>, the others of other people,
    /// about 2,000 workers whose ids start with <paramref name="prefix"/>, a change of one field each.
    /// </summary>
    private static async Task SyntheticYearAsync(TestDatabase database, Jornada.SharedKernel.TenantId tenant, DateTime start, int count, Guid person, string prefix)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 600;
        command.CommandText = """
            WITH n AS (SELECT TOP (@count) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS bigint) AS i FROM sys.all_columns AS a CROSS JOIN sys.all_columns AS b)
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorKind, ActorUserId, ActorRole, Action, EntityType, EntityId, ChangesJson, PrevHash, EntryHash)
            SELECT @tenant, i, DATEADD(millisecond, CAST(i % 1000 AS int), DATEADD(second, CAST(i * 31536000 / @count AS int), @start)), 'User',
                CASE WHEN i % 20 = 0 THEN @person ELSE NEWID() END, 'HrGeneralist',
                CHOOSE(CAST(i % 4 AS int) + 1, 'EmployeeUpdated', 'EmployeeReassigned', 'ManagerAssigned', 'TeamMemberAdded'), 'Employee',
                CONCAT(@prefix, '0000-0000-0000-0000-', RIGHT(CONCAT('000000000000', i % 2000), 12)),
                N'[{"field":"assignment.0190a1b2c3d4e5f6a7b8c9d0e1f2a3b4","before":null,"after":{"position":"Supervisora","workSiteId":"0190a1b2-c3d4-e5f6-a7b8-c9d0e1f2a3b4"}}]',
                CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32)
            FROM n;
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@count", (long)count);
        command.Parameters.AddWithValue("@start", start);
        command.Parameters.AddWithValue("@person", person);
        command.Parameters.AddWithValue("@prefix", prefix);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// An active work site of a tenant where the synthetic workers <paramref name="first"/> to <paramref name="first"/> + <paramref name="count"/> - 1
    /// (<see cref="Synthetic"/>) are adscribed since 1-jan-2026, for the kiosk only, with one set-based insert; its id and theirs.
    /// </summary>
    private static async Task<(Guid Site, HashSet<string> Workers)> SyntheticWorkSiteAsync(
        TestDatabase database, Jornada.SharedKernel.TenantId tenant, int first, int count, string prefix)
    {
        var site = Guid.CreateVersion7();
        var workers = Enumerable.Range(first, count).Select(worker => Synthetic(prefix, worker)).ToHashSet(StringComparer.Ordinal);
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 600;
        command.CommandText = """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@site, @tenant, 'RNF-023', N'RNF-023', 'Office', @address, 'America/Mexico_City', 'Active');
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            SELECT CAST([value] AS uniqueidentifier), @tenant, N'RNF', N'023', N'RNF 023', 1, 0, 'Active' FROM OPENJSON(@workers);
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom)
            SELECT NEWID(), @tenant, CAST([value] AS uniqueidentifier), @site, '2026-01-01' FROM OPENJSON(@workers);
            """;
        command.Parameters.AddWithValue("@site", site);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@address", """{"street":"Calle Uno","exteriorNumber":"1","neighborhood":"Centro","postalCode":"06000","municipality":"Cuauhtemoc","stateCode":"09"}""");
        command.Parameters.AddWithValue("@workers", System.Text.Json.JsonSerializer.Serialize(workers));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return (site, workers);
    }

    /// <summary>The id of a synthetic worker, as <see cref="SyntheticYearAsync"/> writes it.</summary>
    private static string Synthetic(string prefix, int worker) => $"{prefix}0000-0000-0000-0000-{worker:D12}";

    /// <summary>The seq of the newest entries about some workers of tenant A, newest first, read straight from the table.</summary>
    private static async Task<List<long>> NewestAsync(TestDatabase database, IEnumerable<string> workers, int count)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (@count) Seq FROM compl.AuditEntry
            WHERE EntityType = 'Employee' AND EntityId IN (SELECT [value] FROM OPENJSON(@workers) WITH ([value] varchar(64) '$'))
            ORDER BY Seq DESC;
            """;
        command.Parameters.AddWithValue("@count", count);
        command.Parameters.AddWithValue("@workers", System.Text.Json.JsonSerializer.Serialize(workers));
        List<long> seqs = [];
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            seqs.Add(reader.GetInt64(0));
        }

        return seqs;
    }

    private static async Task<int> CountAsync(TestDatabase database, DateTime from, DateTime to, Guid person)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM compl.AuditEntry WHERE ActorUserId = @person AND OccurredAtUtc >= @from AND OccurredAtUtc < @to;";
        command.Parameters.AddWithValue("@person", person);
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", to);
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>The entry of the API as the verifier reads it: every key of the canonical entry of <c>jornada-audit/v1</c> comes from the answer.</summary>
    private static StoredLedgerEntry Rebuild(JsonObject entry)
    {
        var actor = entry["actor"]!.AsObject();
        var bytes = AuditEntryV1.Canonicalize(
            TenantA,
            (long)entry["seq"]!,
            Instant(entry),
            new AuditActorV1((string)actor["kind"]!, Id(actor["userId"]), (string?)actor["role"], Id(actor["supportGrantId"])),
            (string)entry["action"]!,
            (string)entry["entityType"]!,
            (string)entry["entityId"]!,
            entry["scope"]?.DeepClone().AsObject(),
            entry["changes"]?.DeepClone().AsArray(),
            (string?)entry["reason"],
            entry["ipCommitment"] is { } commitment ? Convert.FromHexString((string)commitment!) : null);
        return new StoredLedgerEntry((long)entry["seq"]!, bytes, Convert.FromHexString((string)entry["prevHash"]!), Convert.FromHexString((string)entry["entryHash"]!));
    }

    private static Guid? Id(JsonNode? node) => node is null ? null : Guid.Parse((string)node!, CultureInfo.InvariantCulture);

    private static DateTimeOffset Instant(JsonObject entry)
    {
        var text = (string)entry["occurredAt"]!;
        text.ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z\z", "RFC 3339 UTC with milliseconds");
        return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
    }

    private static string Text(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>The filters of a query without any, as its cursor keeps them (<c>ListAuditEntriesHandler.Filters</c>).</summary>
    private static string Filters() => "actor=&entityType=&entityId=&action=&fromInstant=&toInstant=";

    private static List<JsonObject> Items(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => item!.AsObject())];

    private static async Task ExpectAsync(HttpClient client, string query, IEnumerable<JsonObject> expected)
    {
        var (status, page, _) = await SendAsync(client, HttpMethod.Get, AuditEntries + query);
        status.ShouldBe(HttpStatusCode.OK, query);
        Items(page).Select(static entry => (long)entry["seq"]!).ShouldBe(expected.Select(static entry => (long)entry["seq"]!), query);
    }

    private static async Task<(HttpClient Client, Guid Person)> PersonAsync(
        IdentityServer identity, ApiServer api, Role role, Guid? tenant = null, string scope = "Tenant", Guid? scopeId = null)
    {
        var tenantId = tenant ?? TenantA;
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, tenantId);
        await ApiServer.GrantAsync(identity.Database, tenantId, user, role.Code, scope, scopeId);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenantId.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>) and returns its status, body and <c>ETag</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Etag)> SendAsync(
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
        var parsed = text.Length == 0 ? new JsonObject() : JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        return (response.StatusCode, parsed, response.Headers.ETag?.ToString());
    }

    private static async Task<string> CreatedIdAsync(HttpClient client, string path, JsonObject body)
    {
        var (status, created, _) = await SendAsync(client, HttpMethod.Post, path, body);
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        return (string)created["id"]!;
    }

    private static JsonObject MoralEmployer(string rfc) => new()
    {
        ["legalName"] = $"Razón social {rfc}",
        ["rfc"] = rfc,
        ["personType"] = "Moral",
        ["taxRegime"] = "601",
        ["fiscalAddress"] = Address(),
        ["jurisdiction"] = "Federal",
    };

    private static JsonObject WorkSite(string code, string employerId) => new()
    {
        ["code"] = code, ["name"] = $"Centro {code}", ["kind"] = "Office", ["address"] = Address(), ["employerIds"] = new JsonArray(JsonValue.Create(employerId)),
    };

    private static JsonObject Person(string givenNames, string? email) => new()
    {
        ["givenNames"] = givenNames,
        ["familyName"] = "Hernández",
        ["email"] = email,
        ["usesKioskOnly"] = email is null,
    };

    private static JsonObject Worker(string number, string employerId, string workSiteId, string givenNames, string? email) => new()
    {
        ["person"] = Person(givenNames, email),
        ["employment"] = new JsonObject
        {
            ["employerId"] = employerId, ["employeeNumber"] = number, ["hireDate"] = "2026-01-05", ["payPeriodFrequency"] = "Weekly",
        },
        ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
    };

    private static JsonObject Address() => new()
    {
        ["street"] = "Avenida Insurgentes Sur",
        ["exteriorNumber"] = "1602",
        ["neighborhood"] = "Crédito Constructor",
        ["postalCode"] = "06600",
        ["municipality"] = "Benito Juárez",
        ["stateCode"] = "09",
    };
}
