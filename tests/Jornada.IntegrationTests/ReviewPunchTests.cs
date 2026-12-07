using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// A person who reviews punches changes the status of one (BLK-F1-018 part 18c-1; RN-170, RN-180, D18): <c>POST /punches/{punchId}/validate</c> sends a punch
/// "en revisión" back to valid and <c>POST /punches/{punchId}/reopen-review</c> sends a valid one to review. Each change is a new
/// <c>PunchStatusChange</c> with its actor, its entry <c>PunchStatusChanged</c> in the chain of the worker with the commitment of the note and never its
/// text, and its events; the punch is never touched. Nobody reviews their own punches (RN-170).
/// </summary>
public sealed class ReviewPunchTests(SqlServerFixture sql)
{
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_180_HR_of_the_site_validates_a_punch_under_review_with_the_commitment_of_its_comment_in_the_chain_and_only_once()
    {
        const string Comment = "Revisé la incapacidad: el marcaje es correcto.";
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var before = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));

        // Attendance finds the punch on a day of sick leave: "en revisión" (18b).
        await using (var worker = RiskSignalAdditionTests.Worker(identity.Database, clock))
        {
            clock.Now = Nine + Duration.FromMinutes(10);
            await RiskSignalAdditionTests.SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
            await RiskSignalAdditionTests.DeliverAsync(worker, identity.Database);
        }

        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await SiteAsync(identity.Database, employee));
        clock.Now = Nine + Duration.FromMinutes(30);
        var key = Guid.NewGuid();
        var (status, decision) = await ReviewAsync(hr, punch, "validate", new JsonObject { ["comment"] = Comment }, key);
        status.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        var changeId = Guid.Parse((string)decision["changeId"]!);
        JsonNode.DeepEquals(decision, new JsonObject
        {
            ["punchId"] = punch.ToString(),
            ["changeId"] = changeId.ToString(),
            ["fromStatus"] = "UnderReview",
            ["status"] = "Valid",
            ["statusReasonCategory"] = null,
            ["reason"] = "ReviewValidated",
            ["recordedAt"] = "2027-01-15T15:30:00.000Z",
        }).ShouldBeTrue(decision.ToJsonString());

        // The same key again answers the same decision (07 §1.4) and keeps nothing more.
        var (replayed, again) = await ReviewAsync(hr, punch, "validate", new JsonObject { ["comment"] = Comment }, key);
        replayed.ShouldBe(HttpStatusCode.OK);
        JsonNode.DeepEquals(again, decision).ShouldBeTrue(again.ToJsonString());

        // The change of the person, with the seq of its entry, and the comment apart with its salt and its commitment (06 ENT-PunchNote).
        var recordedAt = (Nine + Duration.FromMinutes(30)).ToDateTimeUtc();
        var change = await RowAsync(identity.Database, "SELECT * FROM [time].PunchStatusChange WHERE Id = @id;", changeId);
        Pick(change, "PunchId", "EmployeeId", "FromStatus", "ToStatus", "Reason", "ReferenceId", "ActorKind", "OnBehalfOfUserId", "LedgerSeq", "RecordedAtUtc")
            .ShouldBe([punch, employee, "UnderReview", "Valid", "ReviewValidated", null, "User", null, 4L, recordedAt]);
        change["ActorUserId"].ShouldNotBeNull();
        var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)change["NoteId"]!);
        Pick(note, "Kind", "SubjectId", "EmployeeId", "Text", "AuthorUserId", "CreatedAtUtc", "SuppressedAtUtc")
            .ShouldBe(["ReviewComment", punch, employee, Comment, change["ActorUserId"], recordedAt, null]);
        var commitment = HMACSHA256.HashData((byte[])note["Salt"]!, Encoding.UTF8.GetBytes(Comment));
        ((byte[])note["Commitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(text)), ADR-004");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id;", punch)).ShouldBe(2);

        // The chain of the worker: the punch, its signal, the escalation and the validation, under the employer of the punch; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchSignalAdded", "PunchStatusChanged", "PunchStatusChanged"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        chain.Columns[3].Employer.ShouldBe(await EmployerAsync(identity.Database, employee));
        JsonNode.DeepEquals(BodyOf(chain.Entries[3]), new JsonObject
        {
            ["punchId"] = punch.ToString(),
            ["from"] = "UnderReview",
            ["to"] = "Valid",
            ["reason"] = "ReviewValidated",
            ["referenceId"] = null,
            ["noteCommitment"] = Base64Url.EncodeToString(commitment),
        }).ShouldBeTrue(BodyOf(chain.Entries[3]).ToJsonString());
        Encoding.UTF8.GetString(chain.Entries[3].CanonicalBytes.Span).ShouldNotContain("incapacidad", Case.Insensitive, "the chain keeps the commitment, never the text");

        // The view is valid again, without a category; the signal and its score stay (RN-144: the signal is a fact).
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "CurrentStatus", "StatusReasonCode", "RiskScore", "MaxSeverity", "UpdatedAtUtc").ShouldBe(["Valid", null, (short)60, "High", recordedAt]);

        // The punch is the same row it was (D18).
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(before);

        // The events: the change of status and the days whose workdays count the punch as valid again (RN-030).
        var events = await EventsAsync(identity.Database);
        events.Where(static message => message.Type == nameof(PunchStatusChangedV1)).Select(static message => Read<PunchStatusChangedV1>(message)).Last()
            .ShouldBe(new PunchStatusChangedV1(punch, EmployeeId.From(employee), PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusChangeReasonCode.ReviewValidated));
        events.Where(static message => message.Type == nameof(WorkdayInputsChangedV1)).Select(static message => Read<WorkdayInputsChangedV1>(message)).Last()
            .ShouldBe(new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.PunchStatusChanged));

        // Validating it again, with another key: it is no longer "en revisión" (RN-180), and nothing is kept.
        var (twice, problem) = await ReviewAsync(hr, punch, "validate", new JsonObject(), Guid.NewGuid());
        twice.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id;", punch)).ShouldBe(2);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(4);

        // Whoever reviews reads it valid in its detail.
        var (read, detail) = await PunchReadTests.GetAsync(hr, $"/api/v1/punches/{punch}");
        read.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((string?)detail["status"]).ShouldBe("Valid");
    }

    [Fact]
    public async Task RN_180_the_administrator_reopens_a_valid_punch_with_a_reason_and_the_direct_manager_validates_it_without_a_comment_but_never_reopens()
    {
        const string Reason = "El trabajador avisó que no estaba en la oficina a esa hora.";
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        // The administrator by id, so the audit log can be read for who reopened.
        var adminId = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(adminId, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, adminId, "TenantAdmin", "Tenant", null);
        using var admin = api.CreateClient(await TokenAsync(identity, adminId));

        // The reason is required (RN-180) and it is a text of at most 1,000 characters; an unknown member is refused; the message never repeats it.
        foreach (var body in new[]
        {
            new JsonObject(),
            new JsonObject { ["reason"] = null },
            new JsonObject { ["reason"] = "   " },
            new JsonObject { ["reason"] = new string('x', 1001) },
        })
        {
            var (invalid, problem) = await ReviewAsync(admin, punch, "reopen-review", body, Guid.NewGuid());
            invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("ValidationFailed");
            problem["errors"]!["reason"].ShouldNotBeNull(problem.ToJsonString());
        }

        (await ReviewAsync(admin, punch, "reopen-review", new JsonObject { ["reason"] = Reason, ["comment"] = "x" }, Guid.NewGuid())).Status
            .ShouldBe(HttpStatusCode.BadRequest, "an unknown member is refused");

        // A punch already valid has nothing to validate.
        (await ReviewAsync(admin, punch, "validate", new JsonObject(), Guid.NewGuid())).Body["code"]!.GetValue<string>().ShouldBe("InvalidStateTransition");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id;", punch)).ShouldBe(0);

        clock.Now = Nine + Duration.FromHours(2);
        var (status, decision) = await ReviewAsync(admin, punch, "reopen-review", new JsonObject { ["reason"] = Reason }, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        ((string?)decision["fromStatus"]).ShouldBe("Valid");
        ((string?)decision["status"]).ShouldBe("UnderReview");
        ((string?)decision["statusReasonCategory"]).ShouldBe("ManualReview", "a person sent it to review (RN-143)");
        ((string?)decision["reason"]).ShouldBe("ReviewReopened");

        var reopened = await RowAsync(identity.Database, "SELECT * FROM [time].PunchStatusChange WHERE Id = @id;", Guid.Parse((string)decision["changeId"]!));
        Pick(reopened, "FromStatus", "ToStatus", "Reason", "ActorKind", "LedgerSeq").ShouldBe(["Valid", "UnderReview", "ReviewReopened", "User", 2L]);
        var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)reopened["NoteId"]!);
        Pick(note, "Kind", "Text").ShouldBe(["ReviewComment", Reason]);
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "CurrentStatus", "StatusReasonCode").ShouldBe(["UnderReview", "ManualReview"]);
        Read<PunchStatusChangedV1>((await EventsAsync(identity.Database)).Single(static message => message.Type == nameof(PunchStatusChangedV1)))
            .ShouldBe(new PunchStatusChangedV1(punch, EmployeeId.From(employee), PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusChangeReasonCode.ReviewReopened));

        // RN-180 asks for the audit log when a punch is reopened (row Valid → "Reabrir revisión": "bitácora"): one entry with the change of status and the
        // id of the change, never the reason, which stays in its note.
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static row => row.Action == "PunchReviewReopened").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorKind, audited.Reason).ShouldBe(("Punch", punch.ToString("D"), "User", (string?)null));
        (audited.ActorUserId, audited.ActorRole).ShouldBe(((Guid?)adminId, "TenantAdmin"), "who reopened it");
        ((string?)JsonNode.Parse(audited.ScopeJson!)!["changeId"]).ShouldBe((string?)decision["changeId"]);
        var statusChange = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)statusChange["field"], (string?)statusChange["before"], (string?)statusChange["after"]).ShouldBe(("Status", "Valid", "UnderReview"));
        audited.ChangesJson!.ShouldNotContain(Reason);
        audited.ScopeJson!.ShouldNotContain(Reason);

        // The worker sees it "en revisión" with the category a person gave it (RN-143).
        var (_, mine) = await PunchReadTests.GetAsync(client, "/api/v1/me/punches");
        ((string?)mine["items"]![0]!["status"]).ShouldBe("UnderReview", mine.ToJsonString());

        // Reopening it again: it is no longer valid.
        (await ReviewAsync(admin, punch, "reopen-review", new JsonObject { ["reason"] = Reason }, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Conflict);

        // The direct manager (a role derived from the structure, D38) never reopens (RN-180: "RH"), and validates it without a comment: a change without a
        // note, and its entry without a commitment.
        var boss = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(boss, TestDatabase.TenantA.Value);
        var bossEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, boss);
        var (assigned, assignment) = await PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = bossEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        using var manager = api.CreateClient(await TokenAsync(identity, boss));
        (await ReviewAsync(manager, punch, "reopen-review", new JsonObject { ["reason"] = Reason }, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);
        clock.Now = Nine + Duration.FromHours(3);
        var (validated, back) = await ReviewAsync(manager, punch, "validate", new JsonObject(), Guid.NewGuid());
        validated.ShouldBe(HttpStatusCode.OK, back.ToJsonString());
        var change = await RowAsync(identity.Database, "SELECT * FROM [time].PunchStatusChange WHERE Id = @id;", Guid.Parse((string)back["changeId"]!));
        Pick(change, "FromStatus", "ToStatus", "Reason", "NoteId", "LedgerSeq", "ActorUserId").ShouldBe(["UnderReview", "Valid", "ReviewValidated", null, 3L, boss]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE SubjectId = @id;", punch)).ShouldBe(1);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchStatusChanged", "PunchStatusChanged"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        BodyOf(chain.Entries[2])["noteCommitment"].ShouldBeNull();

        // A validation leaves no entry in the audit log (RN-180 does not ask for it): the reopening is the only one about this punch.
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(row => row.EntityType == "Punch" && row.EntityId == punch.ToString("D")).Select(static row => row.Action).ShouldBe(["PunchReviewReopened"]);
    }

    [Fact]
    public async Task RN_170_nobody_reviews_their_own_punches_and_a_punch_out_of_the_scope_is_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);

        // An administrator who is also a worker of the tenant, with both roles before the token (the roles are read per session).
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "Employee", "Self");
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "TenantAdmin", "Tenant");
        var own = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, person);
        using var self = api.CreateClient(await TokenAsync(identity, person));
        var punch = await RiskSignalAdditionTests.PunchAsync(self, SystemClock.Instance.GetCurrentInstant());

        var (forbidden, problem) = await ReviewAsync(self, punch, "reopen-review", new JsonObject { ["reason"] = "Quiero revisarlo." }, Guid.NewGuid());
        forbidden.ShouldBe(HttpStatusCode.Forbidden, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ConflictOfInterest");
        problem.ToJsonString().ShouldNotContain("Quiero", Case.Sensitive, "the message never repeats the note");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id;", punch)).ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, own)).Columns.Count.ShouldBe(1);

        // A worker holds no permission to review (07 §2.3), nor does an auditor reopen.
        var (_, worker) = await WorkerAsync(identity, api);
        (await ReviewAsync(worker, punch, "validate", new JsonObject(), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);
        using var auditor = await PunchReadTests.PersonAsync(identity, api, "Auditor", "Tenant");
        (await ReviewAsync(auditor, punch, "reopen-review", new JsonObject { ["reason"] = "x" }, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);

        // HR of another site does not find the punch, nor does anyone find an id that is no punch: 404, the same answer.
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.CreateVersion7());
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        foreach (var (caller, id) in new[] { (elsewhere, punch), (admin, Guid.CreateVersion7()) })
        {
            var (notFound, missing) = await ReviewAsync(caller, id, "reopen-review", new JsonObject { ["reason"] = "x" }, Guid.NewGuid());
            notFound.ShouldBe(HttpStatusCode.NotFound, missing.ToJsonString());
            ((string?)missing["code"]).ShouldBe("NotFound");
        }

        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id;", punch)).ShouldBe(0);
    }

    internal static Task<(HttpStatusCode Status, JsonObject Body)> ReviewAsync(HttpClient client, Guid punchId, string action, JsonObject body, Guid key) =>
        PostAsync(client, $"/api/v1/punches/{punchId}/{action}", body, key);

    internal static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, string path, JsonObject body, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Idempotency-Key", key.ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    internal static async Task<Guid> SiteAsync(TestDatabase database, Guid employee) =>
        (Guid)(await RowAsync(database, "SELECT WorkSiteId FROM org.EmployeeAssignment WHERE EmployeeId = @id;", employee))["WorkSiteId"]!;

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
