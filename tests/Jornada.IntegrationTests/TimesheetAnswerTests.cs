using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Persistence;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.ServiceDefaults;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>POST /me/timesheets/{id}/acknowledge</c> and <c>/object</c> (BLK-F1-028 part 28e-1; 07 API-Timesheets, RN-188, D14, D29): the worker answers a
/// version of their weekly summary once, within its term and over the hash they saw. The status, the row of the answer, its entry
/// <c>TimesheetAcknowledged</c>, the case of an objection, the events and the entry of the audit log commit together, or nothing does. The week of Monday 11
/// January 2027 was issued on the 18th at 06:00Z and its term ends with the 23rd in Mexico City (05:59:59.999Z on the 24th).
/// </summary>
public sealed class TimesheetAnswerTests(SqlServerFixture sql)
{
    private const string Address = "189.203.4.12";

    private static readonly ClientAddressPolicy Gateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);

    private static readonly DateOnly Monday = new(2027, 1, 11);

    private static readonly Instant Issued = Instant.FromUtc(2027, 1, 18, 6, 0);

    private static readonly Instant Due = Instant.FromUtc(2027, 1, 24, 5, 59, 59) + Duration.FromMilliseconds(999);

    private static readonly Instant Answered = Instant.FromUtc(2027, 1, 19, 18, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_188_the_worker_agrees_once_with_the_version_seen_with_its_evidence_its_entry_and_its_event()
    {
        await using var world = await World.StartAsync(sql);
        var version = await world.VersionAsync();
        var key = Guid.NewGuid();

        var (status, answer) = await world.SendAsync(Acknowledge(version), Agreement(version), key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Same(answer, new JsonObject { ["timesheetId"] = version.ToString(), ["status"] = "Acknowledged" });

        // 07 §1.4: the same key and body answer the same; the same key with another body is refused, and nothing is written twice.
        var (replayed, again) = await world.SendAsync(Acknowledge(version), Agreement(version), key);
        (replayed, again.ToJsonString()).ShouldBe((HttpStatusCode.OK, answer.ToJsonString()));
        var (reused, problem) = await world.SendAsync(Acknowledge(version), new JsonObject { ["contentSha256"] = Content(Guid.NewGuid()) }, key);
        (reused, (string?)problem["code"]).ShouldBe((HttpStatusCode.UnprocessableContent, "IdempotencyKeyReused"));

        // The version, its one answer by the worker (no device on the web) and the commitment to the address under the salt of the audit log.
        var recordedAt = Answered.ToDateTimeUtc();
        var worker = await world.UserAsync();
        Pick(await RowAsync(world.Database, "SELECT * FROM att.Timesheet WHERE Id = @id;", version), "Status", "UpdatedAtUtc", "UpdatedByUserId", "SupersededById")
            .ShouldBe(["Acknowledged", recordedAt, worker, null]);
        var row = await world.AnswerAsync(version);
        Pick(row, "EmployeeId", "Response", "ObjectedDatesJson", "NoteId", "DeviceId", "LedgerSeq", "RecordedAtUtc", "ActorUserId", "ActorKind", "OnBehalfOfUserId")
            .ShouldBe([world.Employee, "Acknowledged", null, null, null, 1L, recordedAt, worker, "User", null]);
        ((byte[])row["ContentSha256"]!).ShouldBe(Sha256(version));
        var audited = (await AuditLogRows.ReadEntriesAsync(world.Database, TestDatabase.TenantA)).Where(static entry => entry.Action == "TimesheetAcknowledged")
            .ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorUserId).ShouldBe(("Timesheet", version.ToString("D"), (Guid?)worker));
        var change = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"], (string?)change["before"], (string?)change["after"]).ShouldBe(("Status", (string?)"Pending", (string?)"Acknowledged"));
        var (_, salt) = await CorrectionAcceptanceTests.NetworkAsync(world.Database, audited.Id);
        var commitment = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Address));
        ((byte[])row["IpCommitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, canonical IP), ADR-004");
        audited.IpCommitment.ShouldBe(commitment);

        // Its entry: TimesheetAcknowledged with the body of 06 §5.3, its source the answer, the employer of the week; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(world.Database, world.Employee);
        chain.Columns.ShouldBe([("TimesheetAcknowledged", (Guid)row["Id"]!, await EmployerAsync(world.Database, world.Employee), recordedAt)]);
        Same(BodyOf(chain.Entries[0]), Body(version, "Acknowledged", objectedDates: null));
        ChainVerifier.Verify(TestDatabase.TenantA.Value, world.Employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        (await world.EventsAsync<TimesheetRespondedV1>())
            .ShouldBe([new TimesheetRespondedV1(version, EmployeeId.From(world.Employee), LocalDate.FromDateOnly(Monday), TimesheetResponseCode.Acknowledged)]);
        (await world.EventsAsync<TimesheetObjectionCaseOpenedV1>()).ShouldBeEmpty();

        // One answer per version (RN-188): agreeing or objecting again is 422, and writes nothing.
        var (twice, refusal) = await world.SendAsync(Acknowledge(version), Agreement(version), Guid.NewGuid());
        (twice, (string?)refusal["code"]).ShouldBe((HttpStatusCode.UnprocessableContent, "InvalidStateTransition"));
        (await world.SendAsync(Object(version), Objection(version, "2027-01-12"), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await world.CountsAsync()).ShouldBe((1, 1, 0, 1));
        world.NamesNothing();
    }

    [Fact]
    public async Task D29_an_objection_opens_one_case_for_HR_with_every_date_objected_once_and_creates_no_correction()
    {
        await using var world = await World.StartAsync(sql);
        var version = await world.VersionAsync();

        var (status, answer) = await world.SendAsync(Object(version), Objection(version, "2027-01-14", "2027-01-12", "2027-01-14"), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var caseId = Guid.Parse((string)answer["objectionCaseId"]!);
        Same(answer, new JsonObject { ["timesheetId"] = version.ToString(), ["status"] = "Objected", ["objectionCaseId"] = caseId.ToString(), ["objectedDays"] = 2 });

        var recordedAt = Answered.ToDateTimeUtc();
        var worker = await world.UserAsync();
        (await RowAsync(world.Database, "SELECT Status FROM att.Timesheet WHERE Id = @id;", version))["Status"].ShouldBe("Objected");
        var row = await world.AnswerAsync(version);
        Pick(row, "Response", "ObjectedDatesJson", "LedgerSeq", "ActorUserId", "ActorKind").ShouldBe(["Objected", """["2027-01-12","2027-01-14"]""", 1L, worker, "User"]);
        var objection = await RowAsync(world.Database, "SELECT * FROM att.TimesheetObjectionCase WHERE Id = @id;", caseId);
        Pick(objection, "TimesheetId", "EmployeeId", "WeekStart", "ObjectedDatesJson", "Status", "AssignedToUserId", "ResolvedAtUtc", "ResolutionCode", "CreatedAtUtc",
                "CreatedByUserId")
            .ShouldBe([version, world.Employee, Monday.ToDateTime(TimeOnly.MinValue), """["2027-01-12","2027-01-14"]""", "Open", null, null, null, recordedAt, worker]);

        var chain = await LedgerTests.ReadChainAsync(world.Database, world.Employee);
        chain.Columns.ShouldHaveSingleItem().Type.ShouldBe("TimesheetAcknowledged");
        Same(BodyOf(chain.Entries[0]), Body(version, "Objected", ["2027-01-12", "2027-01-14"]));
        ChainVerifier.Verify(TestDatabase.TenantA.Value, world.Employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        var employee = EmployeeId.From(world.Employee);
        (await world.EventsAsync<TimesheetRespondedV1>())
            .ShouldBe([new TimesheetRespondedV1(version, employee, LocalDate.FromDateOnly(Monday), TimesheetResponseCode.Objected)]);
        (await world.EventsAsync<TimesheetObjectionCaseOpenedV1>())
            .ShouldBe([new TimesheetObjectionCaseOpenedV1(caseId, version, employee, LocalDate.FromDateOnly(Monday))]);
        (await AuditLogRows.ReadEntriesAsync(world.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "TimesheetObjected").ShouldBe(1);

        // The objection never creates corrections (06 ENT-TimesheetObjectionCase): HR proposes them later (part 28f).
        (await world.CountAsync("SELECT COUNT(*) FROM [time].PunchCorrection;")).ShouldBe(0);
        world.NamesNothing("2027-01-12", "2027-01-14");
    }

    [Fact]
    public async Task RN_188_a_superseded_version_or_another_hash_is_409_a_term_that_ended_422_and_its_last_millisecond_still_answers()
    {
        await using var world = await World.StartAsync(sql);
        var superseded = await world.VersionAsync(status: "Superseded");
        var latest = await world.VersionAsync(version: 2);

        var (old, problem) = await world.SendAsync(Acknowledge(superseded), Agreement(superseded), Guid.NewGuid());
        (old, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "TimesheetContentMismatch"));
        var (other, mismatch) = await world.SendAsync(Object(latest), new JsonObject
        {
            ["contentSha256"] = Content(superseded),
            ["days"] = new JsonArray(new JsonObject { ["date"] = "2027-01-12" }),
        }, Guid.NewGuid());
        (other, (string?)mismatch["code"]).ShouldBe((HttpStatusCode.Conflict, "TimesheetContentMismatch"));

        // After its term, even while TimesheetDeadlineJob has not written NoResponse: never a late answer (D14).
        world.Clock.Now = Due + Duration.FromMilliseconds(1);
        var (late, refusal) = await world.SendAsync(Acknowledge(latest), Agreement(latest), Guid.NewGuid());
        (late, (string?)refusal["code"]).ShouldBe((HttpStatusCode.UnprocessableContent, "InvalidStateTransition"));
        (await world.CountsAsync()).ShouldBe((0, 0, 0, 0));

        // Its last millisecond still belongs to the worker.
        world.Clock.Now = Due;
        (await world.SendAsync(Acknowledge(latest), Agreement(latest), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.CountsAsync()).ShouldBe((1, 1, 0, 1));
    }

    [Fact]
    public async Task SEC_003_a_summary_of_another_worker_or_that_does_not_exist_is_404_and_a_body_out_of_its_shape_is_400_writing_nothing()
    {
        await using var world = await World.StartAsync(sql);
        var mine = await world.VersionAsync();
        var stranger = await ApiServer.HireAsync(world.Database, TestDatabase.TenantA.Value, await world.MemberAsync());
        var theirs = await TestDatabase.AddTimesheetAsync(world.Database.ConnectionString, TestDatabase.TenantA, stranger, Monday, Issued.ToDateTimeUtc(), Due.ToDateTimeUtc());

        (await world.SendAsync(Acknowledge(theirs), Agreement(theirs), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await world.SendAsync(Object(theirs), Objection(theirs, "2027-01-12"), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        var missing = Guid.CreateVersion7();
        (await world.SendAsync(Acknowledge(missing), Agreement(missing), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);

        JsonObject[] invalid =
        [
            [],
            new() { ["contentSha256"] = Content(mine) + "=" },
            new() { ["contentSha256"] = Content(mine), ["days"] = new JsonArray() },
            new() { ["contentSha256"] = Content(mine), ["days"] = new JsonArray(new JsonObject { ["date"] = "12/01/2027" }) },
            new() { ["contentSha256"] = Content(mine), ["days"] = new JsonArray(new JsonObject { ["date"] = "2027-01-18" }) },
            new() { ["contentSha256"] = Content(mine), ["days"] = new JsonArray([.. Enumerable.Range(11, 8).Select(static day => (JsonNode)new JsonObject { ["date"] = $"2027-01-{day}" })]) },
            new() { ["contentSha256"] = Content(mine), ["days"] = new JsonArray(new JsonObject { ["date"] = "2027-01-12", ["reasonCode"] = "MissingOvertime" }) },
            new() { ["contentSha256"] = Content(mine), ["days"] = new JsonArray(new JsonObject { ["date"] = "2027-01-12", ["comment"] = "No tomé comida." }) },
        ];
        foreach (var body in invalid)
        {
            var (status, problem) = await world.SendAsync(Object(mine), body, Guid.NewGuid());
            status.ShouldBe(HttpStatusCode.BadRequest, body.ToJsonString() + " → " + problem.ToJsonString());
        }

        // 07 §1.4: the answer is a transition that the app retries, and this API asks for its key.
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Acknowledge(mine), UriKind.Relative)) { Content = JsonContent.Create(Agreement(mine)) };
        using var response = await world.Client.SendAsync(request, Token);
        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await world.CountsAsync()).ShouldBe((0, 0, 0, 0));
        (await RowAsync(world.Database, "SELECT Status FROM att.Timesheet WHERE Id = @id;", mine))["Status"].ShouldBe("Pending");
    }

    [Fact]
    public async Task PA_028_16_an_answer_waits_for_the_lock_of_the_week_and_without_it_writes_nothing_and_the_same_request_answers_later()
    {
        await using var world = await World.StartAsync(sql);
        var version = await world.VersionAsync();
        var key = Guid.NewGuid();

        // The end of a term or a new version holds the lock of the week (the one IssueTimesheetsJob and TimesheetDeadlineJob take).
        await using (var connection = new SqlConnection(world.Database.ConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
            await using (var take = connection.CreateCommand())
            {
                take.Transaction = transaction;
                take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
                take.Parameters.AddWithValue("@resource", TimesheetLocks.Week(TestDatabase.TenantA, EmployeeId.From(world.Employee), LocalDate.FromDateOnly(Monday)));
                ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
            }

            var (busy, problem) = await world.SendAsync(Object(version), Objection(version, "2027-01-12"), key);
            (busy, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "TimesheetBusy"));
            await transaction.RollbackAsync(Token);
        }

        (await world.CountsAsync()).ShouldBe((0, 0, 0, 0));
        (await RowAsync(world.Database, "SELECT Status FROM att.Timesheet WHERE Id = @id;", version))["Status"].ShouldBe("Pending");
        var (status, answer) = await world.SendAsync(Object(version), Objection(version, "2027-01-12"), key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        (await world.CountsAsync()).ShouldBe((1, 1, 1, 1));
    }

    [Theory]
    [InlineData("NoResponse", HttpStatusCode.UnprocessableEntity, "InvalidStateTransition")]
    [InlineData("Superseded", HttpStatusCode.Conflict, "TimesheetContentMismatch")]
    public async Task PA_028_16_an_answer_that_waited_for_the_lock_decides_with_what_the_holder_wrote_and_never_answers_a_version_closed_meanwhile(
        string closedAs, HttpStatusCode refused, string code)
    {
        await using var world = await World.StartAsync(sql);
        var version = await world.VersionAsync();

        // The end of the term (TimesheetDeadlineJob) or a new version (IssueTimesheetsJob) holds the lock of the week and closes the version while the
        // answer waits; the answer must read the version again after the lock, not decide with what it read before it.
        HttpStatusCode status;
        JsonObject problem;
        await using (var connection = new SqlConnection(world.Database.ConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
            await using (var take = connection.CreateCommand())
            {
                take.Transaction = transaction;
                take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
                take.Parameters.AddWithValue("@resource", TimesheetLocks.Week(TestDatabase.TenantA, EmployeeId.From(world.Employee), LocalDate.FromDateOnly(Monday)));
                ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
            }

            var answer = world.SendAsync(Object(version), Objection(version, "2027-01-12"), Guid.NewGuid());
            await Task.Delay(TimeSpan.FromSeconds(2), Token);
            answer.IsCompleted.ShouldBeFalse("the answer waits for the lock of the week");

            await using (var close = connection.CreateCommand())
            {
                close.Transaction = transaction;
                close.CommandText = """
                    EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;
                    UPDATE att.Timesheet SET Status = @status, SupersededById = IIF(@status = 'Superseded', NEWID(), NULL) WHERE Id = @id;
                    """;
                close.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
                close.Parameters.AddWithValue("@status", closedAs);
                close.Parameters.AddWithValue("@id", version);
                (await close.ExecuteNonQueryAsync(Token)).ShouldBe(1);
            }

            await transaction.CommitAsync(Token);
            (status, problem) = await answer;
        }

        (status, (string?)problem["code"]).ShouldBe((refused, code), problem.ToJsonString());
        (await world.CountsAsync()).ShouldBe((0, 0, 0, 0));
        (await RowAsync(world.Database, "SELECT Status FROM att.Timesheet WHERE Id = @id;", version))["Status"].ShouldBe(closedAs);
        (await world.EventsAsync<TimesheetRespondedV1>()).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_answer_whose_commit_fails_after_everything_is_saved_leaves_no_status_answer_entry_case_event_nor_audit_and_answers_on_retry()
    {
        var fault = new TimesheetIssuingTests.CommitFault();
        await using var world = await World.StartAsync(sql, services => services.AddSingleton<ICommitParticipant>(fault));
        var version = await world.VersionAsync();
        var key = Guid.NewGuid();

        fault.Armed = true;
        (await world.SendAsync(Object(version), Objection(version, "2027-01-12"), key)).Status.ShouldBe(HttpStatusCode.InternalServerError);
        fault.Armed = false;
        (await RowAsync(world.Database, "SELECT Status FROM att.Timesheet WHERE Id = @id;", version))["Status"].ShouldBe("Pending");
        (await world.CountsAsync()).ShouldBe((0, 0, 0, 0));
        (await world.EventsAsync<TimesheetRespondedV1>()).ShouldBeEmpty();
        (await AuditLogRows.ReadEntriesAsync(world.Database, TestDatabase.TenantA)).Where(static entry => entry.Action.StartsWith("Timesheet", StringComparison.Ordinal))
            .ShouldBeEmpty();

        var (status, answer) = await world.SendAsync(Object(version), Objection(version, "2027-01-12"), key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        (await world.CountsAsync()).ShouldBe((1, 1, 1, 1));
    }

    private static string Acknowledge(Guid version) => $"/api/v1/me/timesheets/{version}/acknowledge";

    private static string Object(Guid version) => $"/api/v1/me/timesheets/{version}/object";

    private static byte[] Sha256(Guid version) => SHA256.HashData(Encoding.ASCII.GetBytes(version.ToString("D").ToUpperInvariant()));

    private static string Content(Guid version) => Base64Url.EncodeToString(Sha256(version));

    private static JsonObject Agreement(Guid version) => new() { ["contentSha256"] = Content(version) };

    private static JsonObject Objection(Guid version, params string[] dates) => new()
    {
        ["contentSha256"] = Content(version),
        ["days"] = new JsonArray([.. dates.Select(static date => (JsonNode)new JsonObject { ["date"] = date })]),
    };

    private static JsonObject Body(Guid version, string response, string[]? objectedDates) => new()
    {
        ["timesheetId"] = version.ToString("D"),
        ["weekStart"] = "2027-01-11",
        ["version"] = 1,
        ["response"] = response,
        ["contentSha256"] = Content(version),
        ["objectedDates"] = objectedDates is null ? null : new JsonArray([.. objectedDates.Select(static date => (JsonNode)JsonValue.Create(date))]),
        ["deviceId"] = null,
    };

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    /// <summary>A worker hired in tenant A with the identity and the API of the tests, the clock of the API on Tuesday 19 January and its logs.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly IdentityServer _identity;
        private readonly ApiServer _api;
        private readonly AnchorWorld.CapturedLogs _logs;

        private World(IdentityServer identity, ApiServer api, AnchorWorld.CapturedLogs logs, FieldEncryptionTests.MutableClock clock, Guid employee, HttpClient client)
        {
            _identity = identity;
            _api = api;
            _logs = logs;
            Clock = clock;
            Employee = employee;
            Client = client;
        }

        public FieldEncryptionTests.MutableClock Clock { get; }

        public Guid Employee { get; }

        public HttpClient Client { get; }

        public TestDatabase Database => _identity.Database;

        public static async Task<World> StartAsync(SqlServerFixture sql, Action<IServiceCollection>? configure = null)
        {
            var clock = new FieldEncryptionTests.MutableClock(Answered);
            var logs = new AnchorWorld.CapturedLogs();
            var identity = await IdentityServer.StartAsync(sql);
            var api = await ApiServer.StartAsync(identity, services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
                services.Replace(ServiceDescriptor.Singleton(Gateway));
                services.AddLogging(builder => builder.AddProvider(logs));
                configure?.Invoke(services);
            });
            var (employee, client) = await WorkerAsync(identity, api);
            return new World(identity, api, logs, clock, employee, client);
        }

        /// <summary>A version of the week of the worker, issued on the 18th and answerable until the end of the 23rd.</summary>
        public Task<Guid> VersionAsync(int version = 1, string status = "Pending") =>
            TestDatabase.AddTimesheetAsync(Database.ConnectionString, TestDatabase.TenantA, Employee, Monday, Issued.ToDateTimeUtc(), Due.ToDateTimeUtc(), version, status);

        /// <summary>A person of tenant A without any role.</summary>
        public async Task<Guid> MemberAsync()
        {
            var user = await _identity.CreateUserAsync();
            await _identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
            return user;
        }

        public async Task<Guid> UserAsync() =>
            (Guid)(await RowAsync(Database, "SELECT UserId FROM [identity].TenantMembership WHERE EmployeeId = @id;", Employee))["UserId"]!;

        public Task<Dictionary<string, object?>> AnswerAsync(Guid version) =>
            RowAsync(Database, "SELECT * FROM att.TimesheetAcknowledgement WHERE TimesheetId = @id;", version);

        public async Task<(HttpStatusCode Status, JsonObject Body)> SendAsync(string path, JsonObject body, Guid key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
            request.Headers.Add("Idempotency-Key", key.ToString());

            // Through the gateway the API trusts, as CorrectionAcceptanceTests: the address the commitment covers.
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", Address + ", 10.40.0.5");
            using var response = await Client.SendAsync(request, Token);
            var text = await response.Content.ReadAsStringAsync(Token);
            return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
        }

        public async Task<int> CountAsync(string query)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            return (int)(await command.ExecuteScalarAsync(Token))!;
        }

        /// <summary>The answers, the entries of the chain of the worker, the cases and the events <c>TimesheetRespondedV1</c> in tenant A.</summary>
        public async Task<(int Answers, int Entries, int Cases, int Events)> CountsAsync() =>
            (await CountAsync("SELECT COUNT(*) FROM att.TimesheetAcknowledgement;"),
                await CountAsync("SELECT COUNT(*) FROM integ.LedgerEntry WHERE EntryType = 'TimesheetAcknowledged';"),
                await CountAsync("SELECT COUNT(*) FROM att.TimesheetObjectionCase;"),
                (await EventsAsync<TimesheetRespondedV1>()).Count);

        public async Task<List<T>> EventsAsync<T>() =>
            [.. (await PunchPipelineTests.EventsAsync(Database)).Where(static message => message.Type == typeof(T).Name).Select(Read<T>)];

        /// <summary>No line of any log names the worker or a date objected (AI-01 §4 inv. 9).</summary>
        public void NamesNothing(params string[] dates) =>
            _logs.Snapshot().ShouldAllBe(log =>
                !log.Message.Contains(Employee.ToString(), StringComparison.OrdinalIgnoreCase) && !dates.Any(date => log.Message.Contains(date, StringComparison.Ordinal)));

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _api.DisposeAsync();
            await _identity.DisposeAsync();
        }
    }
}
