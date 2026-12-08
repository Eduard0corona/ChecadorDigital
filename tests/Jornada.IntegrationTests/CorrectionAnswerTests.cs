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
/// <c>POST /corrections/{id}/reject</c> and <c>POST /corrections/{id}/withdraw</c> (BLK-F1-019 part 19d; 07 API-Corrections, RN-187, RN-164): the worker
/// rejects a proposal of the employer with a comment, and its proposer or HR withdraws a correction. Each step is a new event with its entry
/// <c>CorrectionResponded</c> in the chain of the worker (the comment apart, only its commitment in the chain); the punch and its value in force never change,
/// and the punch is free for another correction once the correction is no longer open.
/// </summary>
public sealed class CorrectionAnswerTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Workday = "2027-01-15";
    private const string Comment = "Ese día sí marqué a las 9:00; la hora que proponen no es la mía.";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the corrections are proposed and answered.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_187_the_worker_rejects_a_proposal_with_a_comment_apart_its_commitment_in_the_chain_and_the_punch_free_for_another_one()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var correction = await ProposedAsync(hr, EntryAt(employee, punch, "2027-01-15T14:45:00.000Z"));
        var view = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        view["OpenCorrectionId"].ShouldBe(correction);
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-187: PendingEmployee → Rejected, with the comment of the worker; the same key answers the same rejection (07 §1.4).
        clock.Now = Evening + Duration.FromMinutes(5);
        var key = Guid.NewGuid();
        var (status, answer) = await SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = Comment }, key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var eventId = Guid.Parse((string)answer["eventId"]!);
        Same(answer, new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["eventId"] = eventId.ToString(),
            ["fromStatus"] = "PendingEmployee",
            ["status"] = "Rejected",
            ["recordedAt"] = "2027-01-16T02:05:00.000Z",
            ["counterProposalId"] = null,
        });
        var (replayed, again) = await SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = Comment }, key);
        replayed.ShouldBe(HttpStatusCode.OK);
        Same(again, answer);

        // The row waits for HR now; its event, by the worker, with the content they rejected and their comment apart, with its salt and its commitment.
        var recordedAt = (Evening + Duration.FromMinutes(5)).ToDateTimeUtc();
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "Status", "StatusChangedAtUtc", "AppliedAtUtc").ShouldBe(["Rejected", recordedAt, null]);
        var rejected = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", eventId);
        var worker = (Guid)rejected["ActorUserId"]!;
        worker.ShouldNotBe((Guid)row["ProposedByUserId"]!, "the worker answers, not HR");
        Pick(rejected, "CorrectionId", "EmployeeId", "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "ActorKind", "RecordedAtUtc", "LedgerSeq")
            .ShouldBe([correction, employee, "Rejected", "PendingEmployee", "Rejected", "AffectedEmployee", worker, "User", recordedAt, 3L]);
        Pick(rejected, "DeviceId", "IpCommitment", "ReauthAtUtc", "EvidenceAttachmentId", "OnBehalfOfUserId").ShouldBe([null, null, null, null, null]);
        ((byte[])rejected["ContentSha256"]!).ShouldBe((byte[])row["ContentSha256"]!);
        var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)rejected["NoteId"]!);
        Pick(note, "Kind", "SubjectId", "EmployeeId", "Text", "AuthorUserId", "CreatedAtUtc").ShouldBe(["CorrectionResponse", correction, employee, Comment, worker, recordedAt]);
        var commitment = HMACSHA256.HashData((byte[])note["Salt"]!, Encoding.UTF8.GetBytes(Comment));
        ((byte[])note["Commitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(text)), ADR-004");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correction)).ShouldBe(2);

        // The chain: the punch, the proposal and the answer, under the employer of the record; jornada-verify passes and the comment is not in it.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        chain.Columns[2].Employer.ShouldBe(await EmployerAsync(identity.Database, employee));
        Same(BodyOf(chain.Entries[2]), new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["event"] = "Rejected",
            ["actorRole"] = "AffectedEmployee",
            ["actor"] = worker.ToString(),
            ["contentSha256"] = Base64Url.EncodeToString((byte[])row["ContentSha256"]!),
            ["deviceId"] = null,
            ["ipCommitment"] = null,
            ["reauthAt"] = null,
            ["noteCommitment"] = Base64Url.EncodeToString(commitment),
        });
        Encoding.UTF8.GetString(chain.Entries[2].CanonicalBytes.Span).ShouldNotContain("marqué", Case.Insensitive, "the chain keeps the commitment, never the text");

        // The punch is as it was (RN-165) and free for another correction (RN-160).
        view["OpenCorrectionId"] = null;
        var after = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        after.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")).ShouldBe(view.Where(static column => column.Key is not ("UpdatedAtUtc" or "RowVersion")));

        // The event for Notifications and Attendance (05 §3.5), and the audit log without the comment.
        var published = await EventsAsync(identity.Database);
        published.Count.ShouldBe(events + 1);
        published.Where(static message => message.Type == nameof(CorrectionRespondedV1)).Select(Read<CorrectionRespondedV1>)
            .ShouldHaveSingleItem().ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Rejected));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionRejected").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorKind, audited.ActorUserId).ShouldBe(("PunchCorrection", correction.ToString("D"), "User", (Guid?)worker));
        var change = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"], (string?)change["before"], (string?)change["after"]).ShouldBe(("Status", (string?)"PendingEmployee", (string?)"Rejected"));
        ((audited.ScopeJson ?? string.Empty) + audited.ChangesJson).ShouldNotContain("marqué", Case.Insensitive);

        // Once rejected there is nothing more for the worker to answer (RN-187).
        var (twice, problem) = await SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid());
        twice.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
    }

    [Fact]
    public async Task RN_187_the_proposer_withdraws_a_waiting_proposal_HR_one_the_worker_rejected_and_nobody_else_sees_them()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, admin, "TenantAdmin", "Tenant", null);
        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        var boss = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(boss, TestDatabase.TenantA.Value);
        var bossEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, boss);
        var (assigned, assignment) = await ReviewPunchTests.PostAsync(
            adminClient, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = bossEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        using var manager = api.CreateClient(await TokenAsync(identity, boss));
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        var (other, _) = await WorkerAsync(identity, api);
        var elsewhere = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(elsewhere, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, elsewhere, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, other));
        using var hrElsewhere = api.CreateClient(await TokenAsync(identity, elsewhere));
        clock.Now = Evening;
        var byManager = await ProposedAsync(manager, EntryAt(employee, punch, "2027-01-15T14:45:00.000Z"));

        // Waiting for the worker, only its proposer withdraws it (RN-187): HR sees it and gets 403, HR of another site and the worker do not reach it.
        (await StatusAsync(hr, byManager, "withdraw")).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(hrElsewhere, byManager, "withdraw")).ShouldBe(HttpStatusCode.NotFound);
        (await StatusAsync(client, byManager, "withdraw")).ShouldBe(HttpStatusCode.Forbidden, "the worker has no Correction.Propose");
        (await StatusAsync(adminClient, Guid.CreateVersion7(), "withdraw")).ShouldBe(HttpStatusCode.NotFound);

        clock.Now = Evening + Duration.FromMinutes(1);
        var (withdrawn, answer) = await SendAsync(manager, $"{Corrections}/{byManager}/withdraw", null, Guid.NewGuid());
        withdrawn.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        ((string?)answer["fromStatus"], (string?)answer["status"]).ShouldBe(("PendingEmployee", "Withdrawn"));
        var step = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)answer["eventId"]!));
        Pick(step, "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "NoteId", "LedgerSeq")
            .ShouldBe(["Withdrawn", "PendingEmployee", "Withdrawn", "Proposer", boss, null, 3L]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", byManager), "Status").ShouldBe(["Withdrawn"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "OpenCorrectionId").ShouldBe([null]);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        ((string?)BodyOf(chain.Entries[2])["event"], (string?)BodyOf(chain.Entries[2])["actorRole"], BodyOf(chain.Entries[2])["noteCommitment"])
            .ShouldBe(("Withdrawn", (string?)"Proposer", (JsonNode?)null));
        (await EventsAsync(identity.Database)).Where(static message => message.Type == nameof(CorrectionRespondedV1)).Select(Read<CorrectionRespondedV1>)
            .ShouldHaveSingleItem().Status.ShouldBe(CorrectionStatusCode.Withdrawn);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(entry => entry.Action == "CorrectionWithdrawn" && entry.EntityId == byManager.ToString("D")).ShouldHaveSingleItem().ActorUserId.ShouldBe(boss);
        (await StatusAsync(manager, byManager, "withdraw")).ShouldBe(HttpStatusCode.Conflict, "a withdrawn correction has no step left");

        // The worker rejects the proposal of HR: then HR withdraws it (RN-164), and the manager, who did not propose it, does not reach it.
        clock.Now = Evening + Duration.FromMinutes(2);
        var byHr = await ProposedAsync(hr, EntryAt(employee, punch, "2027-01-15T14:50:00.000Z"));
        (await SendAsync(client, $"{Corrections}/{byHr}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(manager, byHr, "withdraw")).ShouldBe(HttpStatusCode.NotFound);
        var (fromRejected, hrAnswer) = await SendAsync(hr, $"{Corrections}/{byHr}/withdraw", null, Guid.NewGuid());
        fromRejected.ShouldBe(HttpStatusCode.OK, hrAnswer.ToJsonString());
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", Guid.Parse((string)hrAnswer["eventId"]!)), "FromStatus", "ToStatus", "ActorRole")
            .ShouldBe(["Rejected", "Withdrawn", "Hr"]);

        // Without an answer (NoResponse, part 19f writes it; here, its status), HR withdraws it and its proposer, the manager, does not (RN-164).
        clock.Now = Evening + Duration.FromMinutes(3);
        var silent = await ProposedAsync(manager, EntryAt(employee, punch, "2027-01-15T14:55:00.000Z"));
        await SetStatusAsync(identity.Database, silent, "NoResponse");
        (await StatusAsync(manager, silent, "withdraw")).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(adminClient, silent, "withdraw")).ShouldBe(HttpStatusCode.OK);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(8);
    }

    [Fact]
    public async Task A_rejection_is_refused_without_its_comment_with_a_counterproposal_out_of_time_and_to_anyone_but_its_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, otherClient) = await WorkerAsync(identity, api);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var correction = await ProposedAsync(hr, EntryAt(employee, punch, "2027-01-15T14:45:00.000Z"));
        var path = $"{Corrections}/{correction}/reject";

        // The comment (RN-187: "comentario"), by its field and never repeating it (a lone surrogate does not survive JSON: RejectCorrectionValidatorTests);
        // a counterproposal that changes nothing is refused before anything is written (part 19h-4, CorrectionCounterProposalTests).
        foreach (var (comment, message) in new (string? Comment, string Message)[]
        {
            (null, "Escribe por qué rechazas la corrección."),
            ("  \n ", "Escribe por qué rechazas la corrección."),
            (new string('a', 1001), "El texto tiene más de 1,000 caracteres."),
        })
        {
            var (status, problem) = await SendAsync(client, path, new JsonObject { ["comment"] = comment }, Guid.NewGuid());
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            ((string?)problem["errors"]!["comment"]![0]).ShouldBe(message);
        }

        var counter = new JsonObject { ["comment"] = Comment, ["counterProposal"] = new JsonObject { ["occurredAt"] = "2027-01-15T15:00:00.000Z" } };
        var (unchanged, problemOfUnchanged) = await SendAsync(client, path, counter, Guid.NewGuid());
        unchanged.ShouldBe(HttpStatusCode.BadRequest, problemOfUnchanged.ToJsonString());
        problemOfUnchanged["errors"]!.AsObject().ContainsKey("counterProposal.occurredAt").ShouldBeTrue(problemOfUnchanged.ToJsonString());
        var (keyless, problemOfKeyless) = await SendAsync(client, path, new JsonObject { ["comment"] = Comment }, null);
        keyless.ShouldBe((HttpStatusCode)428, problemOfKeyless.ToJsonString());

        // Only its worker answers it: another worker and a correction that does not exist are not found, and HR has no Correction.RespondOwn.
        (await SendAsync(otherClient, path, new JsonObject { ["comment"] = Comment }, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(client, $"{Corrections}/{Guid.CreateVersion7()}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid())).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, path, new JsonObject { ["comment"] = Comment }, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);

        // RN-163: past the end of the fifth day (23:59:59.999 of 20-jan in Mexico City) the time to answer is over, even before the job marks it.
        clock.Now = Instant.FromUtc(2027, 1, 21, 6, 0);
        var (late, problemOfLate) = await SendAsync(client, path, new JsonObject { ["comment"] = Comment }, Guid.NewGuid());
        late.ShouldBe(HttpStatusCode.Conflict, problemOfLate.ToJsonString());
        ((string?)problemOfLate["code"]).ShouldBe("InvalidStateTransition");

        // A valid counterproposal does not save a late rejection: the state and the time come before it (part 19h-4), so no request opens (RN-163).
        var (lateCounter, problemOfLateCounter) = await SendAsync(client, path, CounterProposal("2027-01-15T14:55:00.000Z"), Guid.NewGuid());
        lateCounter.ShouldBe(HttpStatusCode.Conflict, problemOfLateCounter.ToJsonString());
        ((string?)problemOfLateCounter["code"]).ShouldBe("InvalidStateTransition");

        // Nothing was kept: the proposal still waits, with its one event, nothing else was proposed, and the chain has the punch and the proposal only.
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status").ShouldBe(["PendingEmployee"]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(1);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correction)).ShouldBe(1);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE Kind = 'CorrectionResponse' AND EmployeeId = @id;", employee)).ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(2);

        // The other side of the limit (RN-163): at the last millisecond of the fifth day (ResponseDueAtUtc, as CorrectionDeadlineTests fixes it) the worker
        // still answers, so the comparison is "after the deadline" and never "at it".
        clock.Now = Instant.FromUtc(2027, 1, 21, 5, 59, 59) + Duration.FromMilliseconds(999);
        var (onTime, answerOnTime) = await SendAsync(client, path, new JsonObject { ["comment"] = Comment }, Guid.NewGuid());
        onTime.ShouldBe(HttpStatusCode.OK, answerOnTime.ToJsonString());
        ((string?)answerOnTime["status"]).ShouldBe("Rejected");

        // RN-187: rejected, the proposal takes no counterproposal either; a second rejection with a valid one is 409 and opens nothing.
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;
        var (again, problemOfAgain) = await SendAsync(client, path, CounterProposal("2027-01-15T14:50:00.000Z"), Guid.NewGuid());
        again.ShouldBe(HttpStatusCode.Conflict, problemOfAgain.ToJsonString());
        ((string?)problemOfAgain["code"]).ShouldBe("InvalidStateTransition");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status").ShouldBe(["Rejected"]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(entries);
    }

    // A rejection with a counterproposal that POST /corrections would admit for the punch at 15:00 proposed at 14:45 (part 19h-4).
    private static JsonObject CounterProposal(string at) =>
        new() { ["comment"] = Comment, ["counterProposal"] = new JsonObject { ["occurredAt"] = at } };

    [Fact]
    public async Task RN_187_an_added_punch_keeps_the_employer_of_its_proposal_so_its_worker_rejects_it_after_a_termination_dated_back()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var correction = await ProposedAsync(hr, new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = Workday,
            ["kind"] = "AddPunch",
            ["targetPunchId"] = null,
            ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:05:00.000Z" },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonText"] = "El trabajador olvidó marcar su salida.",
        });

        // A termination dated back (TerminateEmployeeHandler admits it): from the 15th the worker has no labour relation in force at the proposed time.
        clock.Now = Evening + Duration.FromMinutes(5);
        var (ended, change) = await SendAsync(hr, $"/api/v1/employees/{employee}/terminate", new JsonObject { ["terminationDate"] = "2027-01-14", ["reasonCode"] = "Resignation" }, Guid.NewGuid());
        ended.ShouldBe(HttpStatusCode.OK, change.ToJsonString());

        // The worker still rejects it (RN-187, D14): the answer goes to the daily root of the employer the proposal was chained with (05 §5.4), never to one
        // derived again from the structure in force.
        clock.Now = Evening + Duration.FromMinutes(10);
        var (status, answer) = await SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        var envelopes = chain.Entries.Select(static entry => LedgerEntryV1.Parse(entry.CanonicalBytes)).ToList();
        envelopes.Select(static envelope => envelope.Type)
            .ShouldBe([LedgerEntryTypes.PunchRecorded, LedgerEntryTypes.CorrectionProposed, LedgerEntryTypes.CorrectionResponded]);
        envelopes[2].Employer.ShouldBe(envelopes[1].Employer);
        envelopes[1].Employer.ShouldBe(envelopes[0].Employer);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_187_two_answers_at_the_same_time_leave_one_step_after_another_each_with_its_one_entry_in_the_chain()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;

        // Two rejections at once, with two keys: the lock of the worker orders them and the second finds the proposal already rejected (RN-187).
        var first = await ProposedAsync(hr, EntryAt(employee, punch, "2027-01-15T14:45:00.000Z"));
        var twice = await Task.WhenAll(
            SendAsync(client, $"{Corrections}/{first}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid()),
            SendAsync(client, $"{Corrections}/{first}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid()));
        twice.Select(static answer => answer.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await StepsAsync(identity.Database, first)).ShouldBe([("Proposed", (string?)null, "PendingEmployee"), ("Rejected", "PendingEmployee", "Rejected")]);

        // The worker rejects while HR, who proposed it, withdraws it. Either may go first (HR also withdraws a rejected one, RN-164), but each step leaves
        // the status the one before it wrote, and each answer that succeeded has its one event and its one entry in the chain.
        // The new proposal replaces the rejected one, which it withdraws with its own entry (RN-160): count from here.
        var second = await ProposedAsync(hr, EntryAt(employee, punch, "2027-01-15T14:50:00.000Z"));
        var responses = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count(static column => column.Type == "CorrectionResponded");
        var race = await Task.WhenAll(
            SendAsync(client, $"{Corrections}/{second}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid()),
            SendAsync(hr, $"{Corrections}/{second}/withdraw", null, Guid.NewGuid()));
        race.ShouldAllBe(static answer => answer.Status == HttpStatusCode.OK || answer.Status == HttpStatusCode.Conflict);
        var succeeded = race.Count(static answer => answer.Status == HttpStatusCode.OK);
        succeeded.ShouldBeGreaterThanOrEqualTo(1);
        var steps = await StepsAsync(identity.Database, second);
        steps.Count.ShouldBe(1 + succeeded);
        steps[0].ShouldBe(("Proposed", (string?)null, "PendingEmployee"));
        for (var index = 1; index < steps.Count; index++)
        {
            steps[index].From.ShouldBe(steps[index - 1].To);
        }

        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", second), "Status").ShouldBe([steps[^1].To]);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Count(static column => column.Type == "CorrectionResponded").ShouldBe(responses + succeeded);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    private static JsonObject EntryAt(Guid employee, Guid punch, string at) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = Workday,
        ["kind"] = "ChangeTime",
        ["targetPunchId"] = punch.ToString(),
        ["proposed"] = new JsonObject { ["occurredAt"] = at },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "El trabajador avisó que entró antes.",
    };

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static async Task<Guid> ProposedAsync(HttpClient client, JsonObject body)
    {
        var (status, answer) = await SendAsync(client, Corrections, body, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        return Guid.Parse((string)answer["correctionId"]!);
    }

    internal static async Task<HttpStatusCode> StatusAsync(HttpClient client, Guid correction, string verb) =>
        (await SendAsync(client, $"{Corrections}/{correction}/{verb}", null, Guid.NewGuid())).Status;

    internal static async Task<(HttpStatusCode Status, JsonObject Body)> SendAsync(HttpClient client, string path, JsonObject? body, Guid? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (key is { } value)
        {
            request.Headers.Add("Idempotency-Key", value.ToString());
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task SetStatusAsync(TestDatabase database, Guid correction, string status)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE [time].PunchCorrection SET Status = @status WHERE Id = @id;";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@id", correction);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    // The steps of a correction in the order of the chain: its type, the status it leaves and the one it writes.
    private static async Task<List<(string Type, string? From, string To)>> StepsAsync(TestDatabase database, Guid correction)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EventType, FromStatus, ToStatus FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id ORDER BY LedgerSeq;";
        command.Parameters.AddWithValue("@id", correction);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var steps = new List<(string, string?, string)>();
        while (await reader.ReadAsync(Token))
        {
            steps.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2)));
        }

        return steps;
    }

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
