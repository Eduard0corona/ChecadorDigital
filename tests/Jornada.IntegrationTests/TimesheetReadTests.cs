using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>GET /me/timesheets</c> and <c>GET /me/timesheets/{id}</c> (BLK-F1-028 part 28e-2; 07 API-Timesheets, RN-169, RN-188, D14): the worker reads their own
/// versions, the most recent week first by pages of a cursor, and each one with the document shown and the <c>contentSha256</c> its answers take. Another
/// worker's version, or one that does not exist, is 404. The versions are recorded with a document of form 1 in canonical bytes of the reference verifier
/// (<see cref="Jcs"/>), so the hash of what the read shows is checked by an implementation other than the server's.
/// </summary>
public sealed class TimesheetReadTests(SqlServerFixture sql)
{
    private static readonly DateOnly Monday = new(2027, 1, 11);

    private static readonly Instant Issued = Instant.FromUtc(2027, 1, 18, 6, 0);

    private static readonly Instant Due = Instant.FromUtc(2027, 1, 24, 5, 59, 59) + Duration.FromMilliseconds(999);

    private static readonly Instant Now = Instant.FromUtc(2027, 1, 19, 18, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_169_the_worker_reads_the_version_as_it_was_hashed_and_answers_it_with_the_contentSha256_it_read()
    {
        await using var world = await World.StartAsync(sql);
        var document = Document(world.Employee, Monday, version: 1);
        var version = await world.VersionAsync(Monday, document);

        var (status, detail, cacheControl) = await world.GetAsync($"/api/v1/me/timesheets/{version}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        cacheControl.ShouldBe("no-store");
        Same(detail, new JsonObject
        {
            ["timesheetId"] = version.ToString(),
            ["weekStart"] = "2027-01-11",
            ["version"] = 1,
            ["status"] = "Pending",
            ["contentSha256"] = Hash(document),
            ["generatedAt"] = "2027-01-18T06:00:00.000Z",
            ["deliveredAt"] = "2027-01-18T06:00:00.000Z",
            ["responseDueAt"] = "2027-01-24T05:59:59.999Z",
            ["supersededById"] = null,
            ["content"] = document.DeepClone(),
            ["answer"] = null,
            ["objectionCase"] = null,
        });

        // The hash of what the read shows, by the reference verifier, is the one it names: the worker answers over what they saw (RN-188).
        var shown = detail["content"]!.AsObject();
        var read = (string)detail["contentSha256"]!;
        Base64Url.EncodeToString(SHA256.HashData(Jcs.Canonicalize(shown))).ShouldBe(read);
        var answered = await world.PostAsync($"/api/v1/me/timesheets/{version}/acknowledge", new JsonObject { ["contentSha256"] = read });
        answered.ShouldBe(HttpStatusCode.OK);

        var (_, after, _) = await world.GetAsync($"/api/v1/me/timesheets/{version}");
        ((string?)after["status"]).ShouldBe("Acknowledged");
        Same(after["answer"]!, new JsonObject { ["response"] = "Acknowledged", ["recordedAt"] = "2027-01-19T18:30:00.000Z", ["objectedDates"] = null });
        after["objectionCase"].ShouldBeNull();
        world.NamesNothing();
    }

    [Fact]
    public async Task RN_169_the_version_the_generator_writes_with_the_head_of_the_chain_reads_with_the_members_of_form_1_and_the_hash_of_its_JCS()
    {
        // The document as part 28a generates it (TimesheetCanonical.Document), with the head of the chain of the worker, not a hand-written one: what the read
        // shows is what the generator hashed, and it carries the members of form 1 (06 ENT-Timesheet) and no other.
        await using var world = await World.StartAsync(sql);
        var week = TimesheetWeek.Starting(LocalDate.FromDateOnly(Monday), IsoDayOfWeek.Monday);
        var punch = new TimesheetPunch(Guid.CreateVersion7(), "ClockIn", Instant.FromUtc(2027, 1, 12, 15, 0), "Valid", false);
        var workday = new TimesheetWorkday(1, "Workday", false, [punch], 480, 480, 0, 0, [], []);
        var content = new TimesheetContent(
            EmployeeId.From(world.Employee),
            week,
            week.Dates.Select(date => new TimesheetDay(date, date == week.Start.PlusDays(1) ? [workday] : [], [])));
        var head = Enumerable.Repeat((byte)7, 32).ToArray();
        var generated = TimesheetCanonical.Document(content, 1, new ChainCut(7, head));
        var version = await world.VersionAsync(Monday, generated);

        var (status, detail, _) = await world.GetAsync($"/api/v1/me/timesheets/{version}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        var shown = detail["content"]!.AsObject();
        Base64Url.EncodeToString(SHA256.HashData(Jcs.Canonicalize(shown))).ShouldBe((string)detail["contentSha256"]!);
        ((string)detail["contentSha256"]!).ShouldBe(Hash(generated));
        shown.Select(static member => member.Key).Order(StringComparer.Ordinal).ShouldBe(["chainHead", "days", "employeeId", "v", "version", "weekStart"]);
        Same(shown["chainHead"]!, new JsonObject { ["seq"] = 7, ["entryHash"] = Base64Url.EncodeToString(head) });
        world.NamesNothing();
    }

    [Fact]
    public async Task RN_188_an_objected_a_superseded_and_an_expired_version_stay_readable_with_their_answer_and_their_case()
    {
        await using var world = await World.StartAsync(sql);
        var objected = await world.VersionAsync(Monday, Document(world.Employee, Monday, version: 1));
        var objection = new JsonObject
        {
            ["contentSha256"] = Hash(Document(world.Employee, Monday, version: 1)),
            ["days"] = new JsonArray(new JsonObject { ["date"] = "2027-01-14" }, new JsonObject { ["date"] = "2027-01-12" }),
        };
        (await world.PostAsync($"/api/v1/me/timesheets/{objected}/object", objection)).ShouldBe(HttpStatusCode.OK);

        var (status, detail, _) = await world.GetAsync($"/api/v1/me/timesheets/{objected}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((string?)detail["status"]).ShouldBe("Objected");
        Same(detail["answer"]!, new JsonObject
        {
            ["response"] = "Objected",
            ["recordedAt"] = "2027-01-19T18:30:00.000Z",
            ["objectedDates"] = new JsonArray("2027-01-12", "2027-01-14"),
        });
        var caseId = await world.ScalarAsync<Guid>("SELECT Id FROM att.TimesheetObjectionCase WHERE TimesheetId = @id;", objected);
        Same(detail["objectionCase"]!, new JsonObject { ["objectionCaseId"] = caseId.ToString(), ["status"] = "Open" });

        // A superseded version is the evidence of what was shown: it reads with the version that took its place. One whose term ended reads NoResponse.
        var week = Monday.AddDays(7);
        var superseded = await world.VersionAsync(week, Document(world.Employee, week, version: 1), status: "Superseded");
        var (oldStatus, old, _) = await world.GetAsync($"/api/v1/me/timesheets/{superseded}");
        oldStatus.ShouldBe(HttpStatusCode.OK, old.ToJsonString());
        ((string?)old["status"], (Guid?)old["supersededById"]).ShouldBe(
            ("Superseded", await world.ScalarAsync<Guid>("SELECT SupersededById FROM att.Timesheet WHERE Id = @id;", superseded)));
        Same(old["content"]!, Document(world.Employee, week, version: 1));
        var expired = await world.VersionAsync(Monday.AddDays(-7), Document(world.Employee, Monday.AddDays(-7), version: 1), status: "NoResponse");
        var (expiredStatus, gone, _) = await world.GetAsync($"/api/v1/me/timesheets/{expired}");
        (expiredStatus, (string?)gone["status"]).ShouldBe((HttpStatusCode.OK, "NoResponse"));
        world.NamesNothing("2027-01-12", "2027-01-14");
    }

    [Fact]
    public async Task RN_169_the_list_holds_only_the_own_versions_the_most_recent_week_first_by_pages_of_a_cursor_and_filters_by_status_and_from()
    {
        await using var world = await World.StartAsync(sql);
        var earlier = Monday.AddDays(-7);
        var later = Monday.AddDays(7);
        var first = await world.VersionAsync(earlier, Document(world.Employee, earlier, 1), status: "Acknowledged");
        var replaced = await world.VersionAsync(Monday, Document(world.Employee, Monday, 1), status: "Superseded");
        var current = await world.VersionAsync(Monday, Document(world.Employee, Monday, 2), version: 2);
        var last = await world.VersionAsync(later, Document(world.Employee, later, 1));
        var stranger = await ApiServer.HireAsync(world.Database, TestDatabase.TenantA.Value, await world.MemberAsync());
        await TestDatabase.AddTimesheetAsync(world.Database.ConnectionString, TestDatabase.TenantA, stranger, later, Issued.ToDateTimeUtc(), Due.ToDateTimeUtc());

        var (status, page, cacheControl) = await world.GetAsync("/api/v1/me/timesheets?limit=2");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        cacheControl.ShouldBe("no-store");
        Ids(page).ShouldBe([last, current]);
        Same(page["items"]![0]!, new JsonObject
        {
            ["timesheetId"] = last.ToString(),
            ["weekStart"] = "2027-01-18",
            ["version"] = 1,
            ["status"] = "Pending",
            ["deliveredAt"] = "2027-01-18T06:00:00.000Z",
            ["responseDueAt"] = "2027-01-24T05:59:59.999Z",
            ["supersededById"] = null,
        });
        var cursor = (string)page["nextCursor"]!;
        var (_, second, _) = await world.GetAsync($"/api/v1/me/timesheets?limit=2&cursor={cursor}");
        Ids(second).ShouldBe([replaced, first]);
        second["nextCursor"].ShouldBeNull();
        Ids((await world.GetAsync("/api/v1/me/timesheets")).Body).ShouldBe([last, current, replaced, first]);

        // status names one or several statuses; from keeps the weeks that end on that date or after it (the week of the 11th ends on the 17th).
        Ids((await world.GetAsync("/api/v1/me/timesheets?status=Pending")).Body).ShouldBe([last, current]);
        Ids((await world.GetAsync("/api/v1/me/timesheets?status=Superseded&status=Acknowledged")).Body).ShouldBe([replaced, first]);
        Ids((await world.GetAsync("/api/v1/me/timesheets?from=2027-01-17")).Body).ShouldBe([last, current, replaced]);
        Ids((await world.GetAsync("/api/v1/me/timesheets?from=2027-01-18")).Body).ShouldBe([last]);

        // 07 §1.5: a cursor of a list with other filters, or a parameter out of its shape, is 400.
        foreach (var query in new[] { $"status=Pending&cursor={cursor}", "cursor=nada", "status=Accepted", "from=18/01/2027", "from=1999-12-31", "limit=0", "limit=201" })
        {
            var (refused, problem, _) = await world.GetAsync($"/api/v1/me/timesheets?{query}");
            (refused, (string?)problem["code"]).ShouldBe((HttpStatusCode.BadRequest, "ValidationFailed"), query);
        }

        world.NamesNothing();
    }

    [Fact]
    public async Task SEC_003_a_version_of_another_worker_or_that_does_not_exist_is_404_and_a_person_without_an_employee_record_lists_none()
    {
        await using var world = await World.StartAsync(sql);
        var stranger = await ApiServer.HireAsync(world.Database, TestDatabase.TenantA.Value, await world.MemberAsync());
        var theirs = await TestDatabase.AddTimesheetAsync(
            world.Database.ConnectionString, TestDatabase.TenantA, stranger, Monday, Issued.ToDateTimeUtc(), Due.ToDateTimeUtc(), content: Jcs.Canonicalize(Document(stranger, Monday, 1)));

        (await world.GetAsync($"/api/v1/me/timesheets/{theirs}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await world.GetAsync($"/api/v1/me/timesheets/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        var (status, page, _) = await world.GetAsync("/api/v1/me/timesheets");
        (status, page["items"]!.AsArray().Count).ShouldBe((HttpStatusCode.OK, 0));

        // A person of the tenant without an employee record has no summaries, and reads none of the others.
        var member = await world.MemberAsync();
        await ApiServer.GrantAsync(world.Database, TestDatabase.TenantA.Value, member, "Employee", "Self");
        using var client = world.ClientOf(await TokenAsync(world.Identity, member));
        using var response = await client.GetAsync(new Uri("/api/v1/me/timesheets", UriKind.Relative), Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonObject>(Token))!["items"]!.AsArray().ShouldBeEmpty();
        using var detail = await client.GetAsync(new Uri($"/api/v1/me/timesheets/{theirs}", UriKind.Relative), Token);
        detail.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        world.NamesNothing();
    }

    /// <summary>
    /// A document of form 1 (<c>TimesheetCanonical.Document</c>) of the week of <paramref name="monday"/>: a workday on its Tuesday with a punch observed and
    /// an estimated one, a flag, an incident and a correction; no workday on the other dates; a worker without a chain yet.
    /// </summary>
    private static JsonObject Document(Guid employee, DateOnly monday, int version) => new()
    {
        ["v"] = 1,
        ["employeeId"] = employee.ToString("D"),
        ["weekStart"] = Day(monday),
        ["days"] = new JsonArray([.. Enumerable.Range(0, 7).Select(offset => (JsonNode)DayNode(monday.AddDays(offset), offset == 1))]),
        ["version"] = version,
        ["chainHead"] = null,
    };

    private static JsonObject DayNode(DateOnly date, bool worked) => new()
    {
        ["date"] = Day(date),
        ["workdays"] = worked
            ? new JsonArray(new JsonObject
            {
                ["ordinal"] = 1,
                ["dayKind"] = "Workday",
                ["isHoliday"] = false,
                ["punches"] = new JsonArray(
                    new JsonObject
                    {
                        ["punchId"] = "0193f1a0-0000-7000-8000-000000000001",
                        ["type"] = "ClockIn",
                        ["occurredAt"] = Day(date) + "T15:00:00.000Z",
                        ["status"] = "Accepted",
                        ["isEstimated"] = false,
                    },
                    new JsonObject
                    {
                        ["punchId"] = "0193f1a0-0000-7000-8000-000000000002",
                        ["type"] = "ClockOut",
                        ["occurredAt"] = Day(date) + "T23:10:00.000Z",
                        ["status"] = "Accepted",
                        ["isEstimated"] = true,
                    }),
                ["scheduledMinutes"] = 480,
                ["effectiveMinutes"] = 490,
                ["provisionalMinutes"] = 0,
                ["disputedMinutes"] = 0,
                ["flags"] = new JsonArray("Corrected"),
                ["incidents"] = new JsonArray("BreakNotRecorded"),
            })
            : [],
        ["corrections"] = worked
            ? new JsonArray(new JsonObject { ["correctionId"] = "0193f1a0-0000-7000-8000-0000000000c1", ["status"] = "Accepted" })
            : [],
    };

    private static string Day(DateOnly date) => date.ToString("yyyy'-'MM'-'dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string Hash(JsonObject document) => Base64Url.EncodeToString(SHA256.HashData(Jcs.Canonicalize(document)));

    private static Guid[] Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["timesheetId"]!))];

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    /// <summary>A worker hired in tenant A with the identity and the API of the tests, the clock of the API on Tuesday 19 January and its logs.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly ApiServer _api;
        private readonly AnchorWorld.CapturedLogs _logs;

        private World(IdentityServer identity, ApiServer api, AnchorWorld.CapturedLogs logs, Guid employee, HttpClient client)
        {
            Identity = identity;
            _api = api;
            _logs = logs;
            Employee = employee;
            Client = client;
        }

        public IdentityServer Identity { get; }

        public Guid Employee { get; }

        public HttpClient Client { get; }

        public TestDatabase Database => Identity.Database;

        public static async Task<World> StartAsync(SqlServerFixture sql)
        {
            var logs = new AnchorWorld.CapturedLogs();
            var identity = await IdentityServer.StartAsync(sql);
            var api = await ApiServer.StartAsync(identity, services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(Now)));
                services.AddLogging(builder => builder.AddProvider(logs));
            });
            var (employee, client) = await WorkerAsync(identity, api);
            return new World(identity, api, logs, employee, client);
        }

        /// <summary>A version of the worker for the week of <paramref name="monday"/> with <paramref name="document"/> as its canonical content.</summary>
        public Task<Guid> VersionAsync(DateOnly monday, JsonObject document, int version = 1, string status = "Pending") =>
            TestDatabase.AddTimesheetAsync(
                Database.ConnectionString, TestDatabase.TenantA, Employee, monday, Issued.ToDateTimeUtc(), Due.ToDateTimeUtc(), version, status, Jcs.Canonicalize(document));

        /// <summary>A person of tenant A without any role.</summary>
        public async Task<Guid> MemberAsync()
        {
            var user = await Identity.CreateUserAsync();
            await Identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
            return user;
        }

        public HttpClient ClientOf(string token) => _api.CreateClient(token);

        public async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> GetAsync(string path)
        {
            using var response = await Client.GetAsync(new Uri(path, UriKind.Relative), Token);
            var text = await response.Content.ReadAsStringAsync(Token);
            return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
        }

        public async Task<HttpStatusCode> PostAsync(string path, JsonObject body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var response = await Client.SendAsync(request, Token);
            return response.StatusCode;
        }

        public async Task<T> ScalarAsync<T>(string query, Guid id)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            command.Parameters.AddWithValue("@id", id);
            return (T)(await command.ExecuteScalarAsync(Token))!;
        }

        /// <summary>No line of any log names the worker or a date objected (AI-01 §4 inv. 9).</summary>
        public void NamesNothing(params string[] dates) =>
            _logs.Snapshot().ShouldAllBe(log =>
                !log.Message.Contains(Employee.ToString(), StringComparison.OrdinalIgnoreCase) && !dates.Any(date => log.Message.Contains(date, StringComparison.Ordinal)));

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _api.DisposeAsync();
            await Identity.DisposeAsync();
        }
    }
}
