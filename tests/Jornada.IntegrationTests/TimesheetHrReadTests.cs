using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reads of HR of the weekly summary (BLK-F1-028 part 28f-1; 07 API-Timesheets, RF-COR-009, RF-REP-010, D29, D54 DD-4, D63): the progress of conformity of
/// a week (<c>GET /timesheets</c>) with the counts of MET-046 over the workers in reach today, and the cases of objection (<c>GET /timesheet-objection-cases</c>
/// and its detail) for HR. The manager reads only their current team; a case out of reach, of another tenant or that does not exist is 404.
/// </summary>
/// <remarks>
/// The world: the week of Monday 11 January 2027, generated on the 18th and due on the 24th, read on Tuesday the 19th. Ana's first version was acknowledged
/// and superseded by a second one still pending; Beto objected two dates and his case is open; Ciro's term ended without an answer the job has not written
/// yet; Dana acknowledged hers, and objected the week before (her case is resolved). Mario leads Ana and Beto.
/// </remarks>
public sealed class TimesheetHrReadTests(SqlServerFixture sql)
{
    private static readonly DateOnly Monday = new(2027, 1, 11);

    private static readonly DateTime Issued = new(2027, 1, 18, 6, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Due = new DateTime(2027, 1, 24, 5, 59, 59, DateTimeKind.Utc).AddMilliseconds(999);

    private static readonly Instant Now = Instant.FromUtc(2027, 1, 19, 18, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_REP_010_HR_reads_the_counts_of_the_week_over_the_latest_version_of_each_worker_and_an_expired_pending_one_as_without_an_answer()
    {
        await using var world = await World.StartAsync(sql);
        using var hr = await world.PersonAsync("HrGeneralist", "Tenant");

        var (status, progress, cacheControl) = await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-11");
        status.ShouldBe(HttpStatusCode.OK, progress.ToJsonString());
        cacheControl.ShouldBe("no-store");
        Same(progress["counts"]!, Counts(issued: 4, pending: 1, acknowledged: 1, objected: 1, noResponse: 1, closed: 3, anyVersion: 2, dates: 2));
        ((string?)progress["weekStart"]).ShouldBe("2027-01-11");
        Workers(progress).ShouldBe(World.Ordered(world.Ana, world.Beto, world.Ciro, world.Dana));
        Same(Item(progress, world.Beto), new JsonObject
        {
            ["timesheetId"] = world.BetoVersion.ToString(),
            ["employee"] = new JsonObject { ["employeeId"] = world.Beto.ToString(), ["displayName"] = "Persona De Prueba" },
            ["version"] = 1,
            ["status"] = "Objected",
            ["deliveredAt"] = "2027-01-18T06:00:00.000Z",
            ["responseDueAt"] = "2027-01-24T05:59:59.999Z",
            ["objectionCaseId"] = world.BetoCase.ToString(),
        });
        ((int?)Item(progress, world.Ana)["version"], (string?)Item(progress, world.Ana)["status"]).ShouldBe((2, "Pending"));
        ((string?)Item(progress, world.Ciro)["status"]).ShouldBe("NoResponse");

        // status filters the items, never the counts; workSiteId keeps the workers adscribed to it today.
        var (_, expired, _) = await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-11&status=NoResponse&status=Objected");
        Workers(expired).ShouldBe(World.Ordered(world.Beto, world.Ciro));
        Same(expired["counts"]!, progress["counts"]!);
        var site = await ReviewPunchTests.SiteAsync(world.Database, world.Ciro);
        var (_, onSite, _) = await GetAsync(hr, $"/api/v1/timesheets?weekStart=2027-01-11&workSiteId={site}");
        Workers(onSite).ShouldBe([world.Ciro]);
        Same(onSite["counts"]!, Counts(issued: 1, pending: 0, acknowledged: 0, objected: 0, noResponse: 1, closed: 1, anyVersion: 0, dates: 0));

        // By pages of a cursor; another week holds only its own versions.
        var (_, first, _) = await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-11&limit=3");
        var cursor = (string)first["nextCursor"]!;
        var (_, second, _) = await GetAsync(hr, $"/api/v1/timesheets?weekStart=2027-01-11&limit=3&cursor={cursor}");
        Workers(first).Concat(Workers(second)).ShouldBe(World.Ordered(world.Ana, world.Beto, world.Ciro, world.Dana));
        second["nextCursor"].ShouldBeNull();
        var (_, before, _) = await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-04");
        Workers(before).ShouldBe([world.Dana]);
        Same(before["counts"]!, Counts(issued: 1, pending: 0, acknowledged: 0, objected: 1, noResponse: 0, closed: 1, anyVersion: 0, dates: 1));

        // 07 §1.5: a missing or malformed week, an unknown status, a cursor of other filters or a size out of range is 400; a work site the tenant does not
        // have is 404.
        foreach (var query in new[] { string.Empty, "weekStart=11/01/2027", "weekStart=2027-01-11&status=Superseded", $"weekStart=2027-01-18&cursor={cursor}", "weekStart=2027-01-11&limit=201" })
        {
            var (refused, problem, _) = await GetAsync(hr, $"/api/v1/timesheets?{query}");
            (refused, (string?)problem["code"]).ShouldBe((HttpStatusCode.BadRequest, "ValidationFailed"), query);
        }

        (await GetAsync(hr, $"/api/v1/timesheets?weekStart=2027-01-11&workSiteId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(hr, $"/api/v1/timesheets?weekStart=2027-01-11&workSiteId={Guid.Empty}")).Status.ShouldBe(HttpStatusCode.NotFound);
        world.NamesNothing();
    }

    [Fact]
    public async Task D63_the_manager_reads_the_progress_of_their_current_team_only_and_a_worker_their_own_week()
    {
        await using var world = await World.StartAsync(sql);
        var manager = await world.ClientAsync(world.MarioUser);

        var (status, progress, _) = await GetAsync(manager, "/api/v1/timesheets?weekStart=2027-01-11");
        status.ShouldBe(HttpStatusCode.OK, progress.ToJsonString());
        Workers(progress).ShouldBe(World.Ordered(world.Ana, world.Beto));
        Same(progress["counts"]!, Counts(issued: 2, pending: 1, acknowledged: 0, objected: 1, noResponse: 0, closed: 1, anyVersion: 1, dates: 2));

        // A work site out of the team gives an empty page, never the workers of the site; the manager reads no case of objection (Timesheet.Manage).
        var site = await ReviewPunchTests.SiteAsync(world.Database, world.Dana);
        var (_, elsewhere, _) = await GetAsync(manager, $"/api/v1/timesheets?weekStart=2027-01-11&workSiteId={site}");
        Workers(elsewhere).ShouldBeEmpty();
        ((int?)elsewhere["counts"]!["issued"]).ShouldBe(0);
        (await GetAsync(manager, "/api/v1/timesheet-objection-cases")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await GetAsync(manager, $"/api/v1/timesheet-objection-cases/{world.BetoCase}")).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Once Beto leaves the team, Mario no longer reads his week (D63: the former manager loses access).
        await world.EndTeamAsync(world.Beto);
        var later = await world.ClientAsync(world.MarioUser);
        Workers((await GetAsync(later, "/api/v1/timesheets?weekStart=2027-01-11")).Body).ShouldBe([world.Ana]);

        // A worker reads only their own week (S).
        var (_, own, _) = await GetAsync(await world.ClientAsync(world.CiroUser), "/api/v1/timesheets?weekStart=2027-01-11");
        Workers(own).ShouldBe([world.Ciro]);
        ((int?)own["counts"]!["issued"]).ShouldBe(1);
        world.NamesNothing();
    }

    [Fact]
    public async Task RF_COR_009_HR_lists_the_cases_of_objection_the_most_recent_first_and_reads_one_with_the_version_it_objects()
    {
        await using var world = await World.StartAsync(sql);
        using var hr = await world.PersonAsync("HrGeneralist", "Tenant");

        var (status, page, cacheControl) = await GetAsync(hr, "/api/v1/timesheet-objection-cases");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        cacheControl.ShouldBe("no-store");
        Cases(page).ShouldBe([world.BetoCase, world.DanaCase]);
        Same(page["items"]![0]!, new JsonObject
        {
            ["objectionCaseId"] = world.BetoCase.ToString(),
            ["timesheetId"] = world.BetoVersion.ToString(),
            ["employee"] = new JsonObject { ["employeeId"] = world.Beto.ToString(), ["displayName"] = "Persona De Prueba" },
            ["weekStart"] = "2027-01-11",
            ["objectedDates"] = new JsonArray("2027-01-12", "2027-01-14"),
            ["status"] = "Open",
            ["assignedTo"] = null,
            ["openedAt"] = "2027-01-18T06:00:00.000Z",
            ["resolvedAt"] = null,
            ["resolutionCode"] = null,
        });

        // status filters, limit pages with a cursor of the same filters.
        Cases((await GetAsync(hr, "/api/v1/timesheet-objection-cases?status=Resolved")).Body).ShouldBe([world.DanaCase]);
        Cases((await GetAsync(hr, "/api/v1/timesheet-objection-cases?status=Open&status=InProgress")).Body).ShouldBe([world.BetoCase]);
        var (_, first, _) = await GetAsync(hr, "/api/v1/timesheet-objection-cases?limit=1");
        Cases(first).ShouldBe([world.BetoCase]);
        var cursor = (string)first["nextCursor"]!;
        var (_, second, _) = await GetAsync(hr, $"/api/v1/timesheet-objection-cases?limit=1&cursor={cursor}");
        Cases(second).ShouldBe([world.DanaCase]);
        second["nextCursor"].ShouldBeNull();
        foreach (var query in new[] { "status=Closed", $"status=Open&cursor={cursor}", "cursor=nada", "limit=0" })
        {
            var (refused, problem, _) = await GetAsync(hr, $"/api/v1/timesheet-objection-cases?{query}");
            (refused, (string?)problem["code"]).ShouldBe((HttpStatusCode.BadRequest, "ValidationFailed"), query);
        }

        // The detail: the case as the list shows it, who took it, and the version as it stands now.
        var (found, detail, _) = await GetAsync(hr, $"/api/v1/timesheet-objection-cases/{world.DanaCase}");
        found.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Same(detail["case"]!["assignedTo"]!, new JsonObject { ["userId"] = world.HrUser.ToString(), ["displayName"] = "Persona de prueba" });
        ((string?)detail["case"]!["status"], (string?)detail["case"]!["resolutionCode"], (string?)detail["case"]!["resolvedAt"])
            .ShouldBe(("Resolved", "NoChangeNeeded", "2027-01-08T12:00:00.000Z"));
        Same(detail["timesheet"]!, new JsonObject
        {
            ["timesheetId"] = world.DanaEarlier.ToString(),
            ["version"] = 1,
            ["status"] = "Objected",
            ["contentSha256"] = await world.ContentHashAsync(world.DanaEarlier),
            ["supersededById"] = null,
        });
        (await GetAsync(hr, $"/api/v1/timesheet-objection-cases/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        world.NamesNothing("2027-01-12", "2027-01-14");
    }

    [Fact]
    public async Task SEC_003_HR_of_a_work_site_reads_only_its_cases_and_a_case_out_of_reach_is_404()
    {
        await using var world = await World.StartAsync(sql);
        using var hr = await world.PersonAsync("HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(world.Database, world.Beto));

        Cases((await GetAsync(hr, "/api/v1/timesheet-objection-cases")).Body).ShouldBe([world.BetoCase]);
        (await GetAsync(hr, $"/api/v1/timesheet-objection-cases/{world.BetoCase}")).Status.ShouldBe(HttpStatusCode.OK);
        var (outOfReach, problem, _) = await GetAsync(hr, $"/api/v1/timesheet-objection-cases/{world.DanaCase}");
        (outOfReach, (string?)problem["code"]).ShouldBe((HttpStatusCode.NotFound, "NotFound"));
        Workers((await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-11")).Body).ShouldBe([world.Beto]);

        // Payroll and audit read the progress (R) but no case; a person without a role reads neither.
        using var payroll = await world.PersonAsync("Payroll", "Tenant");
        (await GetAsync(payroll, "/api/v1/timesheets?weekStart=2027-01-11")).Status.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(payroll, "/api/v1/timesheet-objection-cases")).Status.ShouldBe(HttpStatusCode.Forbidden);
        world.NamesNothing();
    }

    [Fact]
    public async Task D63_a_new_manager_reads_the_weeks_from_the_one_of_the_transfer_and_the_former_manager_none()
    {
        // Fede had Mario as manager until Wednesday 13 January and has Nora from that day: Nora reads the week of the 11th (the transfer is in it) and the
        // later ones, never the week of the 4th; Mario, who no longer leads Fede, reads none of his weeks.
        await using var world = await World.StartAsync(sql);
        var (fede, _) = await world.HireAsync();
        var (nora, noraUser) = await world.HireAsync();
        foreach (var monday in new[] { Monday.AddDays(-7), Monday, Monday.AddDays(7) })
        {
            await TestDatabase.AddTimesheetAsync(world.Database.ConnectionString, TestDatabase.TenantA, fede, monday, Issued, Due);
        }

        await world.ExecuteAsync(
            """
            INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom, ValidTo)
            VALUES (NEWID(), @tenant, @fede, @mario, '2026-01-01', '2027-01-13'), (NEWID(), @tenant, @fede, @nora, '2027-01-13', NULL);
            INSERT INTO org.ManagerClosure (TenantId, AncestorEmployeeId, DescendantEmployeeId, Depth) VALUES (@tenant, @nora, @fede, 1);
            """,
            ("@fede", fede), ("@mario", world.Mario), ("@nora", nora));
        var manager = await world.ClientAsync(noraUser);

        var (status, before, _) = await GetAsync(manager, "/api/v1/timesheets?weekStart=2027-01-04");
        status.ShouldBe(HttpStatusCode.OK, before.ToJsonString());
        Workers(before).ShouldBeEmpty();
        ((int?)before["counts"]!["issued"]).ShouldBe(0);
        var (_, transfer, _) = await GetAsync(manager, "/api/v1/timesheets?weekStart=2027-01-11");
        Workers(transfer).ShouldBe([fede]);
        ((int?)transfer["counts"]!["issued"]).ShouldBe(1);
        Workers((await GetAsync(manager, "/api/v1/timesheets?weekStart=2027-01-18")).Body).ShouldBe([fede]);

        var former = await world.ClientAsync(world.MarioUser);
        Workers((await GetAsync(former, "/api/v1/timesheets?weekStart=2027-01-04")).Body).ShouldBeEmpty();
        Workers((await GetAsync(former, "/api/v1/timesheets?weekStart=2027-01-11")).Body).ShouldBe(World.Ordered(world.Ana, world.Beto));
        world.NamesNothing();
    }

    [Fact]
    public async Task D63_HR_of_a_work_site_reads_a_transferred_worker_and_their_cases_only_from_the_week_of_the_transfer()
    {
        // Gabi moved to Beto's work site on Wednesday 13 January and objected the week of the 4th and the week of the 11th: HR of that site reads the second
        // week and its case, never the first one (its case is the same 404 as one out of reach).
        await using var world = await World.StartAsync(sql);
        var site = await ReviewPunchTests.SiteAsync(world.Database, world.Beto);
        var (gabi, _) = await world.HireAsync();
        await world.ExecuteAsync(
            """
            UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-13' WHERE EmployeeId = @gabi;
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom) VALUES (NEWID(), @tenant, @gabi, @site, '2027-01-13');
            """,
            ("@gabi", gabi), ("@site", site));
        var connection = world.Database.ConnectionString;
        var earlier = await TestDatabase.AddTimesheetAsync(connection, TestDatabase.TenantA, gabi, Monday.AddDays(-7), Issued.AddDays(-7), Due.AddDays(-7), 1, "Objected");
        var earlierCase = (await TestDatabase.AddTimesheetAnswerAsync(connection, TestDatabase.TenantA, earlier, "Objected", """["2027-01-05"]"""))!.Value;
        var later = await TestDatabase.AddTimesheetAsync(connection, TestDatabase.TenantA, gabi, Monday, Issued, Due, 1, "Objected");
        var laterCase = (await TestDatabase.AddTimesheetAnswerAsync(connection, TestDatabase.TenantA, later, "Objected", """["2027-01-13"]"""))!.Value;
        using var hr = await world.PersonAsync("HrGeneralist", "WorkSite", site);

        Workers((await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-04")).Body).ShouldBeEmpty();
        Workers((await GetAsync(hr, "/api/v1/timesheets?weekStart=2027-01-11")).Body).ShouldBe(World.Ordered(world.Beto, gabi));
        Cases((await GetAsync(hr, "/api/v1/timesheet-objection-cases")).Body).ShouldBe([laterCase, world.BetoCase], ignoreOrder: true);
        // By pages of one: the case out of the week is skipped while reading, and the pages still hold one case each and end.
        List<Guid> paged = [];
        string? cursor = null;
        do
        {
            var (_, page, _) = await GetAsync(hr, "/api/v1/timesheet-objection-cases?limit=1" + (cursor is null ? string.Empty : "&cursor=" + cursor));
            Cases(page).Length.ShouldBe(1);
            paged.AddRange(Cases(page));
            cursor = (string?)page["nextCursor"];
        }
        while (cursor is not null && paged.Count < 5);
        paged.ShouldBe([laterCase, world.BetoCase], ignoreOrder: true);
        (await GetAsync(hr, $"/api/v1/timesheet-objection-cases/{laterCase}")).Status.ShouldBe(HttpStatusCode.OK);
        var (hidden, problem, _) = await GetAsync(hr, $"/api/v1/timesheet-objection-cases/{earlierCase}");
        (hidden, (string?)problem["code"]).ShouldBe((HttpStatusCode.NotFound, "NotFound"));

        // HR of the tenant reads both weeks and both cases.
        using var tenantHr = await world.PersonAsync("HrGeneralist", "Tenant");
        Cases((await GetAsync(tenantHr, "/api/v1/timesheet-objection-cases")).Body).ShouldContain(earlierCase);
        world.NamesNothing("2027-01-05", "2027-01-13");
    }

    private static JsonObject Counts(int issued, int pending, int acknowledged, int objected, int noResponse, int closed, int anyVersion, int dates) => new()
    {
        ["issued"] = issued,
        ["pending"] = pending,
        ["acknowledged"] = acknowledged,
        ["objected"] = objected,
        ["noResponse"] = noResponse,
        ["closed"] = closed,
        ["acknowledgedAnyVersion"] = anyVersion,
        ["objectedDates"] = dates,
    };

    private static Guid[] Workers(JsonObject page) =>
        [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["employee"]!["employeeId"]!))];

    private static Guid[] Cases(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["objectionCaseId"]!))];

    private static JsonNode Item(JsonObject page, Guid employee) =>
        page["items"]!.AsArray().Single(item => (string?)item!["employee"]!["employeeId"] == employee.ToString())!;

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    /// <summary>The workers, the manager, their versions and answers, the identity and the API of the tests with the clock on the 19th, and its logs.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly AnchorWorld.CapturedLogs _logs;
        private readonly List<HttpClient> _clients = [];

        // Every person the world seeds, workers and users alike, as each test adds them (Fede, Nora, Gabi, a person of a role...).
        private readonly List<Guid> _people = [];

        private World(IdentityServer identity, ApiServer api, AnchorWorld.CapturedLogs logs)
        {
            Identity = identity;
            Api = api;
            _logs = logs;
        }

        public IdentityServer Identity { get; }

        public ApiServer Api { get; }

        public TestDatabase Database => Identity.Database;

        public Guid Ana { get; private set; }

        public Guid Beto { get; private set; }

        public Guid Ciro { get; private set; }

        public Guid Dana { get; private set; }

        public Guid CiroUser { get; private set; }

        public Guid Mario { get; private set; }

        public Guid MarioUser { get; private set; }

        public Guid HrUser { get; private set; }

        public Guid BetoVersion { get; private set; }

        public Guid BetoCase { get; private set; }

        public Guid DanaEarlier { get; private set; }

        public Guid DanaCase { get; private set; }

        public static async Task<World> StartAsync(SqlServerFixture sql)
        {
            var logs = new AnchorWorld.CapturedLogs();
            var identity = await IdentityServer.StartAsync(sql);
            var api = await ApiServer.StartAsync(identity, services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(Now)));
                services.AddLogging(builder => builder.AddProvider(logs));
            });
            var world = new World(identity, api, logs);
            await world.SeedAsync();
            return world;
        }

        public async Task<HttpClient> ClientAsync(Guid user)
        {
            var client = Api.CreateClient(await TokenAsync(Identity, user));
            _clients.Add(client);
            return client;
        }

        /// <summary>A person of tenant A with <paramref name="role"/> in <paramref name="scope"/>; the HR of the tenant is the one who took Dana's case.</summary>
        public async Task<HttpClient> PersonAsync(string role, string scope, Guid? scopeId = null)
        {
            var user = role == "HrGeneralist" && scope == "Tenant" ? HrUser : await Identity.CreateUserAsync();
            if (user != HrUser)
            {
                _people.Add(user);
                await Identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
            }

            await ApiServer.GrantAsync(Database, TestDatabase.TenantA.Value, user, role, scope, scopeId);
            return Api.CreateClient(await TokenAsync(Identity, user));
        }

        /// <summary>The workers in the order of the pages: by their id.</summary>
        public static Guid[] Ordered(params Guid[] workers) => [.. workers.Order()];

        /// <summary>Ends the direct manager of <paramref name="worker"/> today, as the API leaves the structure (the closure holds only those in force).</summary>
        public async Task EndTeamAsync(Guid worker)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE org.ManagerAssignment SET ValidTo = '2027-01-19' WHERE EmployeeId = @worker;
                DELETE FROM org.ManagerClosure WHERE DescendantEmployeeId = @worker;
                """;
            command.Parameters.AddWithValue("@worker", worker);
            await command.ExecuteNonQueryAsync(Token);
        }

        public async Task<string> ContentHashAsync(Guid version)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT ContentSha256 FROM att.Timesheet WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", version);
            return System.Buffers.Text.Base64Url.EncodeToString((byte[])(await command.ExecuteScalarAsync(Token))!);
        }

        /// <summary>
        /// No line of any log names a person the world seeded (a worker, a manager, a user of HR, a person of a role, by id), the display name the reads
        /// return of an employee ("Persona De Prueba") or of a user ("Persona de prueba"), or a date objected (AI-01 §4 inv. 9).
        /// </summary>
        public void NamesNothing(params string[] dates)
        {
            _people.Count.ShouldBeGreaterThanOrEqualTo(11, "control: the four workers and Mario with their users, and HR");
            string[] names = [.. _people.Select(static person => person.ToString()), "Persona De Prueba", "Persona de prueba"];
            _logs.Snapshot().ShouldAllBe(log =>
                !names.Any(name => log.Message.Contains(name, StringComparison.OrdinalIgnoreCase))
                && !dates.Any(date => log.Message.Contains(date, StringComparison.Ordinal)));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var client in _clients)
            {
                client.Dispose();
            }

            await Api.DisposeAsync();
            await Identity.DisposeAsync();
        }

        private async Task SeedAsync()
        {
            var connection = Database.ConnectionString;
            var tenant = TestDatabase.TenantA;
            // Each one hired as a worker of the tenant with their user, which the world keeps to look for in the logs.
            (Ana, _) = await HireAsync();
            (Beto, _) = await HireAsync();
            (Ciro, CiroUser) = await HireAsync();
            (Dana, _) = await HireAsync();
            (Mario, MarioUser) = await HireAsync();
            HrUser = await Identity.CreateUserAsync();
            _people.Add(HrUser);
            await Identity.AddMembershipAsync(HrUser, tenant.Value);

            // Ana: the first version acknowledged and superseded, the second one pending within its term.
            var anaFirst = await TestDatabase.AddTimesheetAsync(connection, tenant, Ana, Monday, Issued, Due, 1, "Superseded");
            await TestDatabase.AddTimesheetAnswerAsync(connection, tenant, anaFirst, "Acknowledged");
            await TestDatabase.AddTimesheetAsync(connection, tenant, Ana, Monday, Issued, Due, 2);

            // Beto objected two dates; Ciro's term ended on the 19th at noon and the job has not written it yet; Dana acknowledged.
            BetoVersion = await TestDatabase.AddTimesheetAsync(connection, tenant, Beto, Monday, Issued, Due, 1, "Objected");
            BetoCase = (await TestDatabase.AddTimesheetAnswerAsync(connection, tenant, BetoVersion, "Objected", """["2027-01-12","2027-01-14"]"""))!.Value;
            await TestDatabase.AddTimesheetAsync(connection, tenant, Ciro, Monday, Issued, new DateTime(2027, 1, 19, 12, 0, 0, DateTimeKind.Utc));
            var dana = await TestDatabase.AddTimesheetAsync(connection, tenant, Dana, Monday, Issued, Due, 1, "Acknowledged");
            await TestDatabase.AddTimesheetAnswerAsync(connection, tenant, dana, "Acknowledged");

            // Dana objected the week before; HR took her case and closed it without changes.
            DanaEarlier = await TestDatabase.AddTimesheetAsync(
                connection, tenant, Dana, Monday.AddDays(-7), Issued.AddDays(-7), Due.AddDays(-7), 1, "Objected");
            DanaCase = (await TestDatabase.AddTimesheetAnswerAsync(
                connection, tenant, DanaEarlier, "Objected", """["2027-01-05"]""", "Resolved", HrUser, new DateTime(2027, 1, 8, 12, 0, 0, DateTimeKind.Utc)))!.Value;

            // Mario leads Ana and Beto.
            await using var sqlConnection = await Database.OpenAsync(tenant);
            await using var command = sqlConnection.CreateCommand();
            command.CommandText = """
                INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom)
                VALUES (NEWID(), @tenant, @ana, @mario, '2026-01-01'), (NEWID(), @tenant, @beto, @mario, '2026-01-01');
                INSERT INTO org.ManagerClosure (TenantId, AncestorEmployeeId, DescendantEmployeeId, Depth)
                VALUES (@tenant, @mario, @ana, 1), (@tenant, @mario, @beto, 1);
                """;
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@ana", Ana);
            command.Parameters.AddWithValue("@beto", Beto);
            command.Parameters.AddWithValue("@mario", Mario);
            await command.ExecuteNonQueryAsync(Token);
        }

        public async Task ExecuteAsync(string sql, params (string Name, Guid Value)[] parameters)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync(Token);
        }

        public async Task<(Guid Employee, Guid User)> HireAsync()
        {
            var user = await Identity.CreateUserAsync();
            await Identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
            await ApiServer.GrantAsync(Database, TestDatabase.TenantA.Value, user, "Employee", "Self");
            var employee = await ApiServer.HireAsync(Database, TestDatabase.TenantA.Value, user);
            _people.AddRange([employee, user]);
            return (employee, user);
        }
    }
}
