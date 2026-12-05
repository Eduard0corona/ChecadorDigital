using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The online punch end to end (BLK-F1-006, which replaced the walking skeleton of 10 BLK-F0-012): real tokens and web sessions of Jornada.Identity,
/// the roles of <c>org.RoleAssignment</c>, the endpoints of the TimeTracking module in Jornada.Api and <c>time.Punch</c> under row-level security,
/// append-only. Some tests still seed a provisional row of the walking skeleton (<see cref="TestDatabase.AddPunchAsync"/>), which the schema keeps until
/// the contract phase.
/// </summary>
public sealed class PunchEndpointsTests(SqlServerFixture sql)
{
    private const string Punches = "/api/v1/punches";

    private const string MyPunches = "/api/v1/me/punches";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    [Fact]
    public async Task SEC_011_a_worker_records_a_web_punch_with_the_time_of_the_server_and_reads_it_back()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var worker = await WorkerAsync(identity, TenantA);
        var employee = await EmployeeAsync(identity, TenantA, worker);
        using var browser = api.CreateBrowser();
        using var webIdp = identity.CreateBrowser();
        await ApiServer.SignInOnTheWebAsync(browser, webIdp, worker, "/api/v1/bff/login?tenantHint=" + TenantA);
        var key = Guid.CreateVersion7();

        // The clock of the browser is on another day than the server: it is kept, never used as the official time (SEC-011, RN-007). Two hours ahead, with
        // its skew and ClockSkewExceeded: PunchPipelineTests.SEC_011_RN_008_….
        var before = Truncated(TimeProvider.System.GetUtcNow());
        using var request = new HttpRequestMessage(HttpMethod.Post, Punches) { Content = JsonContent.Create(Punch(key, wallClock: "2027-01-15T11:02:30.000-06:00")) };
        request.Headers.Add("X-CSRF", "1");
        using var response = await browser.SendAsync(request, TestContext.Current.CancellationToken);
        var after = TimeProvider.System.GetUtcNow();

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var body = await JsonAsync(response);
        ((string?)body["outcome"]).ShouldBe("Accepted");
        var punch = body["punch"]!.AsObject();
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/api/v1/punches/{(string)punch["punchId"]!}", "07 §4: the 201 points to the detail");
        ((string?)punch["clientPunchId"]).ShouldBe(key.ToString());
        ((string?)punch["type"]).ShouldBe("ClockIn");
        ((string?)punch["occurredAtSource"]).ShouldBe("ServerReceipt");
        ((string?)punch["timeEvidenceStatus"]).ShouldBe("ServerObserved");
        ((bool?)punch["isEstimated"]).ShouldBe(false);
        var occurredAt = Instant((string?)punch["occurredAt"]);
        occurredAt.ShouldBeInRange(before, after, "the receipt by the server, not the clock of the browser");
        ((string?)punch["timeBound"]!["notBefore"]).ShouldBe((string?)punch["occurredAt"], "07 §4.7: online, both ends are the receipt");
        ((string?)punch["timeBound"]!["notAfter"]).ShouldBe((string?)punch["occurredAt"]);
        ((string?)punch["local"]!["captureTimeZone"]).ShouldBe("America/Mexico_City");
        DateTimeOffset.Parse((string)punch["local"]!["captureTime"]!, CultureInfo.InvariantCulture).ShouldBe(occurredAt, "the same instant on the wall of the zone");
        ((string?)punch["local"]!["captureTime"]).ShouldEndWith("-06:00", customMessage: "Mexico City has no daylight saving time since 2022 (TZDB)");
        ((string?)body["serverInstant"]).ShouldNotBeNull();

        // Stored as the skeleton records it: web, online, observed by the server, the wall clock kept as it came; the worker is the employee record linked
        // to the person (BLK-F1-002), with the employer and the work site in force (06 ENT-Punch, O-1).
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT p.EmployeeId, p.RecordedByUserId, p.Channel, p.CapturedOffline, p.TrustedTimeSource, p.TimeEvidenceStatus, p.DeviceWallClock,
                       CASE WHEN p.TrustedOccurredAtUtc = p.ReceivedAtUtc THEN 1 ELSE 0 END,
                       CASE WHEN p.EmployerId = e.EmployerId AND p.WorkSiteId = a.WorkSiteId THEN 1 ELSE 0 END
                FROM [time].Punch p
                JOIN org.Employment e ON e.EmployeeId = p.EmployeeId
                JOIN org.EmployeeAssignment a ON a.EmployeeId = p.EmployeeId
                WHERE p.ClientPunchId = @key;
                """;
            command.Parameters.AddWithValue("@key", key);
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            (await reader.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();
            reader.GetGuid(0).ShouldBe(employee, "the employee record, not the person");
            reader.GetGuid(1).ShouldBe(worker, "recorded by the person");
            reader.GetString(2).ShouldBe("Web");
            reader.GetBoolean(3).ShouldBeFalse();
            reader.GetString(4).ShouldBe("ServerReceipt");
            reader.GetString(5).ShouldBe("ServerObserved");
            reader.GetDateTimeOffset(6).EqualsExact(new DateTimeOffset(2027, 1, 15, 11, 2, 30, TimeSpan.FromHours(-6))).ShouldBeTrue("the wall clock with its own offset");
            reader.GetInt32(7).ShouldBe(1);
            reader.GetInt32(8).ShouldBe(1, "the employer of the relation and the work site of the adscription in force");
        }

        using var list = await browser.GetAsync(MyPunches, TestContext.Current.CancellationToken);
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await JsonAsync(list);
        page["items"]!.AsArray().Select(static item => (string?)item!["punchId"]).ShouldBe([(string?)punch["punchId"]]);
        ((string?)page["nextCursor"]).ShouldBeNull();
    }

    [Fact]
    public async Task RF_MAR_005_CA1_the_same_key_and_envelope_answer_the_original_punch_with_its_folio_and_any_difference_answers_409_without_its_data()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var worker = await WorkerAsync(identity, TenantA);
        var other = await WorkerAsync(identity, TenantA);
        using var client = api.CreateClient(await TokenAsync(identity, worker, TenantA));
        using var otherClient = api.CreateClient(await TokenAsync(identity, other, TenantA));
        var key = Guid.CreateVersion7();

        var first = await PostAsync(client, Punch(key));
        first.Status.ShouldBe(HttpStatusCode.Created);
        var original = (string?)first.Body["punch"]!["punchId"];
        var folio = (string?)first.Body["punch"]!["folio"];

        // RN-023 (a): a retry of the same worker with the same envelope gets the original punch, the same folio, and nothing new is recorded. The web has
        // no device; the device of RN-023 enters with the app (TST-095, BLK-F1-013).
        var retry = await PostAsync(client, Punch(key));
        retry.Status.ShouldBe(HttpStatusCode.OK);
        ((string?)retry.Body["outcome"]).ShouldBe("Duplicate");
        ((string?)retry.Body["punch"]!["punchId"]).ShouldBe(original);
        ((string?)retry.Body["punch"]!["folio"]).ShouldBe(folio, "the same folio (RF-MAR-005 CA1)");
        ((string?)retry.Body["punch"]!["occurredAt"]).ShouldBe((string?)first.Body["punch"]!["occurredAt"], "the time of the original, not of the retry");

        // RN-023 (b): another envelope, or another worker, with the same key: 409 and not one datum of the original.
        foreach (var (caller, envelope, why) in new[]
                 {
                     (client, Punch(key, type: "ClockOut"), "another type"),
                     (client, Punch(key, wallClock: "2027-01-15T09:02:31.000-06:00"), "another wall clock"),
                     (client, Punch(key, wallClock: "2027-01-15T10:02:30.000-05:00"), "the same instant with another offset"),
                     (client, Punch(key, zone: "America/Tijuana"), "another zone"),
                     (client, Punch(key, appVersion: "2.0.0"), "another version of the client"),
                     (client, Punch(key, appVersion: null), "no version of the client"),
                     (otherClient, Punch(key), "another worker"),
                 })
        {
            var conflict = await PostAsync(caller, envelope);
            conflict.Status.ShouldBe(HttpStatusCode.Conflict, why);
            ((string?)conflict.Body["code"]).ShouldBe("ClientPunchIdConflict", why);
            conflict.Body.ToJsonString().ShouldNotContain(original!, customMessage: why);
            conflict.Body.ToJsonString().ShouldNotContain(folio!, customMessage: why);
            conflict.Body.ToJsonString().ShouldNotContain(worker.ToString(), customMessage: why);
        }

        (await CountAsync(identity, TestDatabase.TenantA, key)).ShouldBe(1);

        // And the type of break, the one column the cases above leave alone.
        var breakKey = Guid.CreateVersion7();
        (await PostAsync(client, Punch(breakKey, type: "BreakStart", breakType: "Meal"))).Status.ShouldBe(HttpStatusCode.Created);
        var otherBreak = await PostAsync(client, Punch(breakKey, type: "BreakStart", breakType: "Rest"));
        otherBreak.Status.ShouldBe(HttpStatusCode.Conflict, "another type of break");
        ((string?)otherBreak.Body["code"]).ShouldBe("ClientPunchIdConflict");
        (await CountAsync(identity, TestDatabase.TenantA, breakKey)).ShouldBe(1);
    }

    [Fact]
    public async Task A_request_that_loses_the_race_for_a_key_answers_the_punch_that_won_it_or_409_and_records_nothing()
    {
        // The other request holds the lock of the key and has inserted the punch, uncommitted, every time. Under READ COMMITTED SNAPSHOT (Azure SQL
        // Database, 05 §11.3) a lookup does not wait for an insert another transaction has not committed, so without the lock the handler would find nothing,
        // chain its own entry and collide on the unique index. With it, the handler waits for the lock, and its lookup then finds the committed winner.
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var worker = await WorkerAsync(identity, TenantA);
        var employee = await EmployeeAsync(identity, TenantA, worker);
        using var client = api.CreateClient(await TokenAsync(identity, worker, TenantA));

        // A canonical punch of the worker, recorded by the pipeline: the winner of the same worker is a copy of it with the key of the race.
        var template = await PostAsync(client, Punch(Guid.CreateVersion7()));
        template.Status.ShouldBe(HttpStatusCode.Created, template.Body.ToJsonString());
        var templateId = Guid.Parse((string)template.Body["punch"]!["punchId"]!);

        foreach (var (owner, expected, why) in new[]
                 {
                     (employee, HttpStatusCode.OK, "the same worker and envelope: the punch that won (RN-023 a)"),
                     (Guid.CreateVersion7(), HttpStatusCode.Conflict, "another worker: 409 without its data (RN-023 b)"),
                 })
        {
            var key = Guid.CreateVersion7();
            await using var competitor = await identity.Database.OpenAsync(TestDatabase.TenantA);
            var transaction = (SqlTransaction)await competitor.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await using (transaction)
            {
                await HoldKeyAsync(competitor, transaction, key);
                var winner = owner == employee
                    ? await InsertCanonicalCopyAsync(competitor, transaction, templateId, key)
                    : await InsertSamePunchAsync(competitor, transaction, owner, key);
                var post = PostAsync(client, Punch(key));
                await WaitUntilBlockedAsync(identity, competitor, post);
                await transaction.CommitAsync(TestContext.Current.CancellationToken);

                var answer = await post;
                answer.Status.ShouldBe(expected, why);
                if (expected == HttpStatusCode.OK)
                {
                    ((string?)answer.Body["outcome"]).ShouldBe("Duplicate", why);
                    ((string?)answer.Body["punch"]!["punchId"]).ShouldBe(winner.ToString(), why);
                }
                else
                {
                    ((string?)answer.Body["code"]).ShouldBe("ClientPunchIdConflict", why);
                    answer.Body.ToJsonString().ShouldNotContain(winner.ToString(), customMessage: why);
                }
            }

            (await CountAsync(identity, TestDatabase.TenantA, key)).ShouldBe(1, why);
        }
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_key_record_one_punch_and_all_answer_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var worker = await WorkerAsync(identity, TenantA);
        using var client = api.CreateClient(await TokenAsync(identity, worker, TenantA));
        var key = Guid.CreateVersion7();

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAsync(client, Punch(key))));

        answers.ShouldAllBe(static answer => answer.Status == HttpStatusCode.Created || answer.Status == HttpStatusCode.OK);
        answers.Count(static answer => answer.Status == HttpStatusCode.Created).ShouldBe(1, "one of them records it, the others get it as a duplicate");
        answers.Select(static answer => (string?)answer.Body["punch"]!["punchId"]).Distinct().Count().ShouldBe(1);
        (await CountAsync(identity, TestDatabase.TenantA, key)).ShouldBe(1);
    }

    [Fact]
    public async Task SEC_003_the_key_and_the_punches_of_another_tenant_or_of_another_person_are_never_seen()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);

        // The same person in both tenants, and a colleague in A.
        var worker = await WorkerAsync(identity, TenantA, TenantB);
        var colleague = await WorkerAsync(identity, TenantA);
        using var inA = api.CreateClient(await TokenAsync(identity, worker, TenantA));
        using var inB = api.CreateClient(await TokenAsync(identity, worker, TenantB));
        using var colleagueInA = api.CreateClient(await TokenAsync(identity, colleague, TenantA));
        var key = Guid.CreateVersion7();

        var recordedInB = await PostAsync(inB, Punch(key));
        recordedInB.Status.ShouldBe(HttpStatusCode.Created);

        // The key of idempotency is unique per tenant: in A the same key is a new punch, neither the one of B nor a conflict that reveals it.
        var recordedInA = await PostAsync(inA, Punch(key));
        recordedInA.Status.ShouldBe(HttpStatusCode.Created);
        ((string?)recordedInA.Body["punch"]!["punchId"]).ShouldNotBe((string?)recordedInB.Body["punch"]!["punchId"]);
        var colleaguePunch = await PostAsync(colleagueInA, Punch(Guid.CreateVersion7()));
        colleaguePunch.Status.ShouldBe(HttpStatusCode.Created);

        (await ListAsync(inA)).ShouldBe([(string)recordedInA.Body["punch"]!["punchId"]!], "only the own punch of the tenant of the token");
        (await ListAsync(inB)).ShouldBe([(string)recordedInB.Body["punch"]!["punchId"]!]);
        (await ListAsync(colleagueInA)).ShouldBe([(string)colleaguePunch.Body["punch"]!["punchId"]!], "never the punches of another person");
    }

    [Fact]
    public async Task A_member_with_the_role_of_worker_but_without_an_employee_record_records_nothing_and_has_no_punches()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var member = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(member, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, member, "Employee", "Self");
        using var client = api.CreateClient(await TokenAsync(identity, member, TenantA));
        var key = Guid.CreateVersion7();

        // RF-MAR-001 CA3: a punch is of a worker of the company; whom the activation of RF-ADM-008 has not linked to their record is told why and records nothing.
        var (status, problem) = await PostAsync(client, Punch(key));
        status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("PunchNotRecorded");
        problem.ContainsKey("attemptId").ShouldBeFalse("without an employee record there is no chain to keep an attempt in");
        (await CountAsync(identity, TestDatabase.TenantA, key)).ShouldBe(0);
        (await ListAsync(client)).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_invalid_request_answers_400_with_the_fields_and_records_nothing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var worker = await WorkerAsync(identity, TenantA);
        using var client = api.CreateClient(await TokenAsync(identity, worker, TenantA));

        foreach (var (body, field) in new (object Body, string Field)[]
                 {
                     (Signed(Punch(Guid.CreateVersion7())), "signature"),
                     (new { signature = (string?)null }, "envelope"),
                     (Punch(Guid.CreateVersion7(), version: 2), "envelope.v"),
                     (Punch(Guid.Empty), "envelope.clientPunchId"),
                     (Punch(Guid.CreateVersion7(), type: "clockin"), "envelope.type"),
                     (Punch(Guid.CreateVersion7(), breakType: "Meal"), "envelope.breakType"),
                     (Punch(Guid.CreateVersion7(), type: "BreakStart", breakType: "Nap"), "envelope.breakType"),
                     (Punch(Guid.CreateVersion7(), wallClock: "2027-01-15T09:02:30"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: null), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "2027-01-15T09:02:30.000+15:00"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "2027-01-15T15:02:30.000Z"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "2027-01-15T15:02:30.000-00:00"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "2027-01-15T09:02:30-06:00"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "2027-01-15T09:02:30.0001-06:00"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "0001-01-01T00:00:00.000+01:00"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), wallClock: "9999-12-31T23:59:59.000-01:00"), "envelope.time.deviceWallClock"),
                     (Punch(Guid.CreateVersion7(), zone: "Mexico/Nowhere"), "envelope.captureTz"),
                     (Punch(Guid.CreateVersion7(), appVersion: new string('9', 33)), "envelope.appVersion"),
                     (Punch(Guid.CreateVersion7(), appVersion: string.Empty), "envelope.appVersion"),
                     (Punch(Guid.CreateVersion7(), appVersion: "1.6.0-β"), "envelope.appVersion"),
                 })
        {
            var answer = await PostAsync(client, body);
            answer.Status.ShouldBe(HttpStatusCode.BadRequest, field);
            ((string?)answer.Body["code"]).ShouldBe("ValidationFailed", field);
            answer.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldContain(field);
        }

        // A member the web envelope does not take is refused, not ignored: an evidence that is lost after a 201 would also let the same key with another
        // evidence pass as the same envelope (RN-023 b). The body does not bind, so the problem carries no field, and never echoes the payload. The comment
        // is taken since part 6h-2 (PunchCommentTests).
        foreach (var (path, member, value) in new (string Path, string Member, JsonNode? Value)[]
                 {
                     ("envelope", "evidence", new JsonObject { ["location"] = null, ["qr"] = null, ["selfieSha256"] = null, ["kioskIdentification"] = null }),
                     ("envelope", "segmentKind", JsonValue.Create("Work")),
                     ("envelope", "deviceId", JsonValue.Create(Guid.CreateVersion7())),
                     ("envelope", "employeeId", JsonValue.Create(Guid.CreateVersion7())),
                     ("envelope.time", "monotonicNs", JsonValue.Create("812345678901234")),
                     (string.Empty, "batchId", JsonValue.Create(Guid.CreateVersion7())),
                 })
        {
            var body = System.Text.Json.JsonSerializer.SerializeToNode(Punch(Guid.CreateVersion7()))!;
            var target = path.Split('.', StringSplitOptions.RemoveEmptyEntries).Aggregate(body, static (node, segment) => node[segment]!);
            target[member] = value;
            var answer = await PostAsync(client, body);
            answer.Status.ShouldBe(HttpStatusCode.BadRequest, member);
            ((string?)answer.Body["code"]).ShouldBe("ValidationFailed", member);
            answer.Body.ToJsonString().ShouldNotContain("812345678901234", customMessage: member);
        }

        (await PostAsync(client, Punch(Guid.CreateVersion7(), type: "BreakStart", breakType: "Meal"))).Status
            .ShouldBe(HttpStatusCode.Created, "control: a break with its type is valid");
        (await ListAsync(client)).Count.ShouldBe(1, "nothing of the invalid requests was recorded");
    }

    [Fact]
    public async Task The_own_punches_come_newest_first_by_pages_of_a_cursor_and_between_two_instants()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var worker = await WorkerAsync(identity, TenantA);
        using var client = api.CreateClient(await TokenAsync(identity, worker, TenantA));
        List<string> recorded = [];
        foreach (var type in new[] { "ClockIn", "BreakStart", "BreakEnd", "ClockOut" })
        {
            var answer = await PostAsync(client, Punch(Guid.CreateVersion7(), type: type));
            answer.Status.ShouldBe(HttpStatusCode.Created);
            recorded.Add((string)answer.Body["punch"]!["punchId"]!);
        }

        // Newest first, in the order the server keeps (the official time, then the id): the pages split exactly that list.
        var all = await JsonAsync(await client.GetAsync(MyPunches, TestContext.Current.CancellationToken));
        var ids = all["items"]!.AsArray().Select(static item => (string)item!["punchId"]!).ToList();
        var times = all["items"]!.AsArray().Select(static item => (string)item!["occurredAt"]!).ToList();
        ids.ShouldBe(recorded, ignoreOrder: true);
        times.ShouldBe([.. times.OrderByDescending(static time => time, StringComparer.Ordinal)], "newest first");
        var first = await PageAsync(client, MyPunches + "?limit=3");
        first.Items.ShouldBe(ids[..3]);
        first.NextCursor.ShouldNotBeNull();
        var second = await PageAsync(client, MyPunches + "?limit=3&cursor=" + Uri.EscapeDataString(first.NextCursor));
        second.Items.ShouldBe(ids[3..]);
        second.NextCursor.ShouldBeNull();

        // From inclusive, to exclusive, on the official time.
        var from = times[2];
        var to = times[0];
        var window = await PageAsync(client, $"{MyPunches}?fromInstant={Uri.EscapeDataString(from)}&toInstant={Uri.EscapeDataString(to)}");
        window.Items.ShouldBe(
            [.. ids.Where((_, index) => string.CompareOrdinal(times[index], from) >= 0 && string.CompareOrdinal(times[index], to) < 0)]);
        window.Items.ShouldNotContain(ids[0], "the end is excluded");

        foreach (var query in new[]
                 {
                     "?limit=0", "?limit=201", "?cursor=nope", "?fromInstant=2027-01-15", "?fromInstant=2027-01-15T10:00:00.000Z&toInstant=2027-01-15T09:00:00.000Z",
                     "?fromInstant=0000-06-01T00:00:00.000Z", "?toInstant=0000-06-01T00:00:00.000Z",
                 })
        {
            using var invalid = await client.GetAsync(MyPunches + query, TestContext.Current.CancellationToken);
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest, query);
        }
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_a_punch_is_append_only_for_the_application_and_for_the_owner_of_the_database()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].Punch SET PunchType = 'ClockOut';"))).Number
                .ShouldBe(229, "UPDATE is denied to the application");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].Punch;"))).Number
                .ShouldBe(229, "DELETE is denied to the application");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].Punch SET PunchType = 'ClockOut';"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].Punch;"))).Number.ShouldBe(51000);
    }

    /// <summary>The web envelope of a punch (07 §4.1, "Web"), as the fixtures of TST-050 build it, with the fields a test changes.</summary>
    private static object Punch(
        Guid key,
        string type = "ClockIn",
        string? breakType = null,
        string? wallClock = "2027-01-15T09:02:30.000-06:00",
        string zone = "America/Mexico_City",
        string? appVersion = "1.0.0",
        int version = 1) => new
    {
        envelope = new
        {
            v = version,
            clientPunchId = key,
            type,
            breakType,
            time = new { deviceWallClock = wallClock },
            captureTz = zone,
            appVersion,
        },
        signature = (string?)null,
    };

    /// <summary>The same body with a signature: the envelope of the app or the kiosk, which the skeleton does not receive.</summary>
    private static JsonNode Signed(object punch)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(punch)!;
        node["signature"] = new string('A', 96);
        return node;
    }

    /// <summary>
    /// Inserts, in the open transaction of another connection, a copy of the canonical punch <paramref name="template"/> and of its view with the key
    /// <paramref name="key"/> and the hash of the envelope that <see cref="Punch"/> sends with it: the punch the pipeline would have recorded, with the entry
    /// of the chain of the template (a read answers its fingerprint).
    /// </summary>
    private static async Task<Guid> InsertCanonicalCopyAsync(SqlConnection connection, SqlTransaction transaction, Guid template, Guid key)
    {
        var id = Guid.CreateVersion7();
        var envelope = new JsonObject
        {
            ["v"] = 1,
            ["clientPunchId"] = key.ToString("D"),
            ["type"] = "ClockIn",
            ["time"] = new JsonObject { ["deviceWallClock"] = "2027-01-15T09:02:30.000-06:00" },
            ["captureTz"] = "America/Mexico_City",
            ["appVersion"] = "1.0.0",
        };
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, EmployerId, WorkSiteId, ClientPunchId, PunchType, BreakType, Channel, CapturedOffline,
                TrustedOccurredAtUtc, TrustedTimeSource, ReceivedAtUtc, DeviceWallClock, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, AppVersion,
                RecordedAtUtc, Folio, ClockSkewSeconds, SyncDelaySeconds, IsCaptureTimeZoneInferred, ReferenceTimeZone, WorkMode, VerificationOutcome,
                MethodResultsJson, InitialStatus, InitialRiskScore, JustificationRequired, LedgerSeq, EnvelopeSha256)
            SELECT @id, TenantId, EmployeeId, EmployerId, WorkSiteId, @key, PunchType, BreakType, Channel, CapturedOffline,
                DATEADD(millisecond, 1, TrustedOccurredAtUtc), TrustedTimeSource, DATEADD(millisecond, 1, ReceivedAtUtc), DeviceWallClock, TimeEvidenceStatus,
                CaptureTimeZone, RecordedByUserId, AppVersion, RecordedAtUtc, Folio, ClockSkewSeconds, SyncDelaySeconds, IsCaptureTimeZoneInferred,
                ReferenceTimeZone, WorkMode, VerificationOutcome, MethodResultsJson, InitialStatus, InitialRiskScore, JustificationRequired, LedgerSeq, @hash
            FROM [time].Punch WHERE Id = @template;
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, WorkdayDate,
                CurrentStatus, StatusReasonCode, RiskScore, MaxSeverity, IsCorrected, IsDisputed, OpenCorrectionId, HasEvidence, UpdatedAtUtc)
            SELECT @id, TenantId, EmployeeId, DATEADD(millisecond, 1, OriginalOccurredAtUtc), DATEADD(millisecond, 1, EffectiveOccurredAtUtc),
                EffectivePunchType, WorkdayDate, CurrentStatus, StatusReasonCode, RiskScore, MaxSeverity, IsCorrected, IsDisputed, OpenCorrectionId, HasEvidence,
                UpdatedAtUtc
            FROM [time].PunchView WHERE PunchId = @template;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@template", template);
        command.Parameters.AddWithValue("@hash", SHA256.HashData(Jcs.Canonicalize(envelope)));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return id;
    }

    /// <summary>
    /// Inserts, in the open transaction of another connection, the punch that <see cref="Punch"/> sends with that key (the same envelope), of the
    /// worker <paramref name="owner"/>: a provisional row of the walking skeleton, which a request of another worker can never answer.
    /// </summary>
    private static async Task<Guid> InsertSamePunchAsync(SqlConnection connection, SqlTransaction transaction, Guid owner, Guid key)
    {
        var id = Guid.CreateVersion7();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DECLARE @now datetime2(3) = SYSUTCDATETIME();
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc, TrustedTimeSource,
                ReceivedAtUtc, DeviceWallClock, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, AppVersion, RecordedAtUtc)
            VALUES (@id, @tenant, @owner, @key, 'ClockIn', 'Web', 0, @now, 'ServerReceipt', @now, @wallClock, 'ServerObserved', 'America/Mexico_City', @owner,
                '1.0.0', @now);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", TenantA);
        command.Parameters.AddWithValue("@owner", owner);
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@wallClock", new DateTimeOffset(2027, 1, 15, 9, 2, 30, TimeSpan.FromHours(-6)));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return id;
    }

    /// <summary>Takes, in the open transaction of another connection, the lock of the key of idempotency that the handler takes first (<c>PunchLocks.Key</c>).</summary>
    private static async Task HoldKeyAsync(SqlConnection connection, SqlTransaction transaction, Guid key)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "EXEC sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";
        command.Parameters.AddWithValue("@resource", $"time.Punch/{TenantA:N}/key/{key:N}");
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Waits until a request of the API waits on a lock of <paramref name="holder"/>: the lock of the key, while the other punch is uncommitted.</summary>
    private static async Task WaitUntilBlockedAsync(IdentityServer identity, SqlConnection holder, Task request)
    {
        await using var observer = await identity.Database.OpenAsync();
        await using var command = observer.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @holder;";
        command.Parameters.AddWithValue("@holder", holder.ServerProcessId);
        for (var attempt = 0; attempt < 300; attempt++)
        {
            request.IsCompleted.ShouldBeFalse("the request ended before it reached the lock: it did not go through the race");
            if ((int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))! > 0)
            {
                return;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("No request of the API waited on the uncommitted punch.");
    }

    /// <summary>A person who is a worker in each tenant: a member with the role of worker and an employee record linked to the membership.</summary>
    private static async Task<Guid> WorkerAsync(IdentityServer identity, params Guid[] tenants)
    {
        var user = await identity.CreateUserAsync();
        foreach (var tenant in tenants)
        {
            await identity.AddMembershipAsync(user, tenant);
            await ApiServer.GrantAsync(identity.Database, tenant, user, "Employee", "Self");
            await ApiServer.HireAsync(identity.Database, tenant, user);
        }

        return user;
    }

    /// <summary>The employee record linked to the membership of the person in the tenant.</summary>
    private static async Task<Guid> EmployeeAsync(IdentityServer identity, Guid tenant, Guid user)
    {
        await using var connection = await identity.Database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployeeId FROM [identity].TenantMembership WHERE TenantId = @tenant AND UserId = @user;";
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@user", user);
        return (Guid)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user, Guid tenant)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenant.ToString() });
        return tokens.AccessToken!;
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync(Punches, body, TestContext.Current.CancellationToken);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<List<string>> ListAsync(HttpClient client) => (await PageAsync(client, MyPunches)).Items;

    private static async Task<(List<string> Items, string? NextCursor)> PageAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        var page = await JsonAsync(response);
        return ([.. page["items"]!.AsArray().Select(static item => (string)item!["punchId"]!)], (string?)page["nextCursor"]);
    }

    private static async Task<JsonObject> JsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();

    private static async Task<int> CountAsync(IdentityServer identity, Jornada.SharedKernel.TenantId tenant, Guid key)
    {
        await using var connection = await identity.Database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM [time].Punch WHERE ClientPunchId = @key;";
        command.Parameters.AddWithValue("@key", key);
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static DateTimeOffset Instant(string? text) => DateTimeOffset.Parse(text.ShouldNotBeNull(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static DateTimeOffset Truncated(DateTimeOffset value) => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMillisecond));
}
