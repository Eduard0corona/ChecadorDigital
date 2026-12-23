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
/// <c>POST /corrections</c> (BLK-F1-019 part 19c-2; 07 API-Corrections, RN-160, RN-161, RN-163): the employer proposes a correction to a worker and it waits
/// for the worker (<c>PendingEmployee</c>). Each proposal is a new row with its content sealed by <c>ContentSha256</c>, its reason apart in
/// <c>time.PunchNote</c>, its first event and its entry <c>CorrectionProposed</c> in the chain of the worker with the commitment of the reason and never its
/// text; the punch is never touched. A new proposal for a punch replaces the open one of its proposer, or any one when it comes from HR (RN-160).
/// </summary>
public sealed class CorrectionProposalTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Workday = "2027-01-15";
    private const string Reason = "El trabajador avisó por correo que olvidó marcar la salida.";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the corrections are proposed.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_161_HR_proposes_an_exit_that_waits_for_the_worker_with_its_reason_apart_its_content_sealed_and_its_commitment_in_the_chain()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        var view = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));
        clock.Now = Evening;

        // RN-161: the exit at 18:00 the worker forgot. RN-163: the worker has until the end of the fifth day, 23:59:59.999 of 20-jan in Mexico City
        // (P.Correction.employee_response_days = 5, 03 §12.3).
        var key = Guid.NewGuid();
        var (status, answer, location) = await ProposeAsync(hr, AddPunch(employee, "ClockOut", "2027-01-16T00:00:00.000Z"), key);
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        var correctionId = Guid.Parse((string)answer["correctionId"]!);
        location.ShouldBe($"/api/v1/corrections/{correctionId}");
        var contentSha256 = (string)answer["contentSha256"]!;
        Same(answer, new JsonObject
        {
            ["correctionId"] = correctionId.ToString(),
            ["status"] = "PendingEmployee",
            ["responseDueAt"] = "2027-01-21T05:59:59.999Z",
            ["contentSha256"] = contentSha256,
            ["proposedLocal"] = new JsonObject { ["referenceTime"] = "2027-01-15T18:00:00.000-06:00" },
        });

        // The same key again answers the same proposal (07 §1.4) and keeps nothing more.
        var (replayed, again, _) = await ProposeAsync(hr, AddPunch(employee, "ClockOut", "2027-01-16T00:00:00.000Z"), key);
        replayed.ShouldBe(HttpStatusCode.Created);
        Same(again, answer);

        // The row: its content, who proposed it and from where (origin Hr), and its status; the reason apart, with its salt and its commitment.
        var recordedAt = Evening.ToDateTimeUtc();
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correctionId);
        Pick(row, "EmployeeId", "WorkdayDate", "Kind", "TargetPunchId", "ProposedPunchType", "ProposedOccurredAtUtc", "ProposedWorkdayDate", "ReasonCode", "Origin")
            .ShouldBe([employee, new DateTime(2027, 1, 15), "AddPunch", null, "ClockOut", new DateTime(2027, 1, 16, 0, 0, 0), null, "ForgotToPunch", "Hr"]);
        Pick(row, "ProposedAtUtc", "ParentCorrectionId", "BatchId", "ObjectionCaseId", "IsExtemporaneous", "Status", "StatusChangedAtUtc", "ResponseDueAtUtc")
            .ShouldBe([recordedAt, null, null, null, false, "PendingEmployee", recordedAt, new DateTime(2027, 1, 21, 5, 59, 59, 999)]);
        Pick(row, "AppliedAtUtc", "CreatedPunchId").ShouldBe([null, null]);
        var proposer = (Guid)row["ProposedByUserId"]!;
        var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)row["ReasonNoteId"]!);
        Pick(note, "Kind", "SubjectId", "EmployeeId", "Text", "AuthorUserId", "CreatedAtUtc", "SuppressedAtUtc")
            .ShouldBe(["CorrectionReason", correctionId, employee, Reason, proposer, recordedAt, null]);
        var commitment = HMACSHA256.HashData((byte[])note["Salt"]!, Encoding.UTF8.GetBytes(Reason));
        ((byte[])note["Commitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(text)), ADR-004");

        // RN-161: the hash of the content the worker will accept, SHA-256 over JCS of the correction with the commitment of its reason (never its text).
        var content = new JsonObject
        {
            ["v"] = 1,
            ["correctionId"] = correctionId.ToString(),
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = Workday,
            ["kind"] = "AddPunch",
            ["targetPunchId"] = null,
            ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:00:00.000Z", ["workdayDate"] = null },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonCommitment"] = Base64Url.EncodeToString(commitment),
            ["origin"] = "Hr",
            ["proposedBy"] = proposer.ToString(),
            ["parentCorrectionId"] = null,
        };
        var sealedContent = SHA256.HashData(Jcs.Canonicalize(content));
        ((byte[])row["ContentSha256"]!).ShouldBe(sealedContent);
        contentSha256.ShouldBe(Base64Url.EncodeToString(sealedContent));

        // Its first event: proposed by its proposer, with the seq of its entry.
        var first = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correctionId);
        Pick(first, "EmployeeId", "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "ActorKind", "OnBehalfOfUserId", "RecordedAtUtc", "LedgerSeq")
            .ShouldBe([employee, "Proposed", null, "PendingEmployee", "Proposer", proposer, "User", null, recordedAt, 2L]);
        Pick(first, "DeviceId", "IpCommitment", "ReauthAtUtc", "NoteId", "EvidenceAttachmentId").ShouldBe([null, null, null, null, null]);
        ((byte[])first["ContentSha256"]!).ShouldBe(sealedContent);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(1);

        // The chain of the worker: the punch and the proposal, under the employer of the worker; jornada-verify passes and the reason is not in it.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        chain.Columns[1].Employer.ShouldBe(await EmployerAsync(identity.Database, employee));
        Same(BodyOf(chain.Entries[1]), new JsonObject
        {
            ["correctionId"] = correctionId.ToString(),
            ["kind"] = "AddPunch",
            ["targetPunchId"] = null,
            ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:00:00.000Z", ["workdayDate"] = null },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonCommitment"] = Base64Url.EncodeToString(commitment),
            ["origin"] = "Hr",
            ["proposedBy"] = proposer.ToString(),
            ["parentCorrectionId"] = null,
            ["contentSha256"] = contentSha256,
        });
        Encoding.UTF8.GetString(chain.Entries[1].CanonicalBytes.Span).ShouldNotContain("olvidó", Case.Insensitive, "the chain keeps the commitment, never the text");

        // Nothing of the punch changes until the worker answers (RN-165): an added punch has no punch to hold.
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch)).ShouldBe(view);

        // The event for Notifications and Attendance: ids, a day and a status (05 §3.5).
        (await EventsAsync(identity.Database)).Where(static message => message.Type == nameof(CorrectionProposedV1)).Select(Read<CorrectionProposedV1>)
            .ShouldHaveSingleItem().ShouldBe(new CorrectionProposedV1(correctionId, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.PendingEmployee));

        // The audit log: who proposed what to whom, never the reason (free text).
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionProposed").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorKind, audited.ActorUserId, audited.ActorRole, audited.Reason)
            .ShouldBe(("PunchCorrection", correctionId.ToString("D"), "User", (Guid?)proposer, "HrGeneralist", (string?)null));
        var scope = JsonNode.Parse(audited.ScopeJson!)!;
        ((string?)scope["employeeId"], (string?)scope["targetPunchId"], (string?)scope["kind"]).ShouldBe((employee.ToString("D"), (string?)null, "AddPunch"));
        var statusChange = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)statusChange["field"], (string?)statusChange["before"], (string?)statusChange["after"]).ShouldBe(("Status", (string?)null, "PendingEmployee"));
        (audited.ScopeJson + audited.ChangesJson).ShouldNotContain("olvidó", Case.Insensitive);
    }

    [Fact]
    public async Task RN_160_a_new_proposal_replaces_the_open_one_of_its_proposer_or_any_one_from_HR_and_one_that_breaks_the_sequence_is_refused()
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
        clock.Now = Evening;

        // The direct manager proposes the entry at 08:45 (manager_can_propose by default), and then at 08:50: their own open proposal is replaced.
        var first = await CreatedAsync(manager, Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T14:45:00.000Z" }));
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch))["OpenCorrectionId"].ShouldBe(first);
        clock.Now = Evening + Duration.FromMinutes(1);
        var second = await CreatedAsync(manager, Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T14:50:00.000Z" }));
        var firstRow = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", first);
        Pick(firstRow, "Origin", "Status", "StatusChangedAtUtc").ShouldBe(["Manager", "Withdrawn", clock.Now.ToDateTimeUtc()]);
        var replaced = await WithdrawalAsync(identity.Database, first);
        Pick(replaced, "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "LedgerSeq").ShouldBe(["PendingEmployee", "Withdrawn", "Proposer", firstRow["ProposedByUserId"], 3L]);
        ((byte[])replaced["ContentSha256"]!).ShouldBe((byte[])firstRow["ContentSha256"]!, "the content the person replaced");
        var secondRow = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", second);
        Pick(secondRow, "Origin", "Status", "ParentCorrectionId").ShouldBe(["Manager", "PendingEmployee", first]);

        // HR replaces the proposal of the manager with the invalidation of the punch: the event of the manager's proposal is by HR.
        clock.Now = Evening + Duration.FromMinutes(2);
        var third = await CreatedAsync(hr, Target(employee, "InvalidatePunch", punch));
        var thirdRow = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", third);
        Pick(thirdRow, "Origin", "Status", "ParentCorrectionId", "ProposedOccurredAtUtc").ShouldBe(["Hr", "PendingEmployee", second, null]);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch))["OpenCorrectionId"].ShouldBe(third);
        var byHr = await WithdrawalAsync(identity.Database, second);
        Pick(byHr, "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "NoteId").ShouldBe(["PendingEmployee", "Withdrawn", "Hr", thirdRow["ProposedByUserId"], null]);

        // The chain: each proposal and each replacement, in order; the replacement says who answered and the content they replaced.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(
            ["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionProposed", "CorrectionResponded", "CorrectionProposed"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        Same(BodyOf(chain.Entries[4]), new JsonObject
        {
            ["correctionId"] = second.ToString(),
            ["event"] = "Withdrawn",
            ["actorRole"] = "Hr",
            ["actor"] = ((Guid)thirdRow["ProposedByUserId"]!).ToString(),
            ["contentSha256"] = Base64Url.EncodeToString((byte[])secondRow["ContentSha256"]!),
            ["deviceId"] = null,
            ["ipCommitment"] = null,
            ["reauthAt"] = null,
            ["noteCommitment"] = null,
        });
        ((string?)BodyOf(chain.Entries[5])["parentCorrectionId"]).ShouldBe(second.ToString());

        // The events and the audit log of each replacement.
        (await EventsAsync(identity.Database)).Where(static message => message.Type == nameof(CorrectionRespondedV1)).Select(Read<CorrectionRespondedV1>).ShouldBe(
            [
                new CorrectionRespondedV1(first, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Withdrawn),
                new CorrectionRespondedV1(second, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Withdrawn),
            ]);
        var withdrawn = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionWithdrawn").ToList();
        withdrawn.Select(static entry => entry.EntityId).ShouldBe([first.ToString("D"), second.ToString("D")]);
        ((string?)JsonNode.Parse(withdrawn[1].ScopeJson!)!["supersededBy"]).ShouldBe(third.ToString("D"));
        withdrawn[1].ActorRole.ShouldBe("HrGeneralist");

        // The manager does not replace the open proposal of HR, and nothing is kept.
        var (open, problemOfOpen, _) = await ProposeAsync(manager, Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T14:55:00.000Z" }), Guid.NewGuid());
        open.ShouldBe(HttpStatusCode.Conflict, problemOfOpen.ToJsonString());
        ((string?)problemOfOpen["code"]).ShouldBe("CorrectionAlreadyOpen");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(3);

        // The worker rejected the proposal of HR (part 19d writes it; here, its status): only HR proposes again (RN-187), and its event is from Rejected.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE [time].PunchCorrection SET Status = 'Rejected' WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", third);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        var (rejected, problemOfRejected, _) = await ProposeAsync(manager, Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T14:55:00.000Z" }), Guid.NewGuid());
        rejected.ShouldBe(HttpStatusCode.Conflict, problemOfRejected.ToJsonString());
        ((string?)problemOfRejected["code"]).ShouldBe("CorrectionAlreadyOpen");
        clock.Now = Evening + Duration.FromMinutes(3);
        var fourth = await CreatedAsync(hr, Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T14:55:00.000Z" }));
        Pick(await WithdrawalAsync(identity.Database, third), "FromStatus", "ToStatus", "ActorRole").ShouldBe(["Rejected", "Withdrawn", "Hr"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", fourth), "ParentCorrectionId").ShouldBe([third]);

        // RN-160: an entry that becomes an exit leaves an exit with no entry, so it is not proposed, and nothing is kept.
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;
        var (invalid, problemOfInvalid, _) = await ProposeAsync(hr, Target(employee, "ChangeType", punch, new JsonObject { ["punchType"] = "ClockOut" }), Guid.NewGuid());
        invalid.ShouldBe(HttpStatusCode.UnprocessableEntity, problemOfInvalid.ToJsonString());
        ((string?)problemOfInvalid["code"]).ShouldBe("CorrectionInvalidSequence");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(4);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(entries);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", fourth))["Status"].ShouldBe("PendingEmployee");
    }

    [Fact]
    public async Task A_proposal_is_refused_without_its_reason_or_its_key_on_the_own_record_with_an_objection_case_and_to_a_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, admin, "TenantAdmin", "Tenant", null);
        var adminEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, admin);
        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        clock.Now = Evening;

        // RN-160: the reason of the catalogue and its text, by name; the message never repeats the value.
        var tooLong = new string('a', 1001);
        foreach (var (reasonCode, reasonText, fields) in new (string? Code, string? Text, string[] Fields)[]
        {
            (null, null, ["reasonCode", "reasonText"]),
            ("3", Reason, ["reasonCode"]),
            ("forgottopunch", Reason, ["reasonCode"]),
            ("ForgotToPunch", "   ", ["reasonText"]),
            ("ForgotToPunch", tooLong, ["reasonText"]),
        })
        {
            var body = Target(employee, "InvalidatePunch", punch, reasonCode: reasonCode, reasonText: reasonText);
            var (status, problem, _) = await ProposeAsync(adminClient, body, Guid.NewGuid());
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("ValidationFailed");
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(fields, ignoreOrder: true, problem.ToJsonString());
            problem.ToJsonString().ShouldNotContain(tooLong);
        }

        // A lone surrogate as a client sends it, a JSON escape: System.Text.Json refuses it while it binds the body, the generic 400 without the text.
        var lone = Target(employee, "InvalidatePunch", punch, reasonText: "LONE-SURROGATE").ToJsonString()
            .Replace("LONE-SURROGATE", "antes \\uD83D después", StringComparison.Ordinal);
        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Corrections, UriKind.Relative)) { Content = new StringContent(lone, Encoding.UTF8, "application/json") })
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var response = await adminClient.SendAsync(request, Token);
            var text = await response.Content.ReadAsStringAsync(Token);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
            text.ShouldNotContain("antes");
        }

        // 07 §1.4: a proposal without its key is refused before anything is read.
        using (var response = await adminClient.PostAsJsonAsync(Corrections, Target(employee, "InvalidatePunch", punch), Token))
        {
            var text = await response.Content.ReadAsStringAsync(Token);
            ((int)response.StatusCode).ShouldBe(428, text);
            ((string?)JsonNode.Parse(text)!["code"]).ShouldBe("IdempotencyKeyRequired");
        }

        // RN-201 (1): the administrator who also has a record does not propose to it; without the role of a worker they cannot request it either.
        var (own, problemOfOwn, _) = await ProposeAsync(adminClient, AddPunch(adminEmployee, "ClockIn", "2027-01-15T15:00:00.000Z"), Guid.NewGuid());
        own.ShouldBe(HttpStatusCode.Forbidden, problemOfOwn.ToJsonString());
        ((string?)problemOfOwn["code"]).ShouldBe("ConflictOfInterest");

        // The cases of an objection (RN-169) are of BLK-F1-028 (the link with corrections, part 28f-2): until then the body does not know the member.
        var objection = Target(employee, "InvalidatePunch", punch);
        objection["objectionCaseId"] = Guid.CreateVersion7().ToString();
        (await ProposeAsync(adminClient, objection, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.BadRequest);

        // A worker reaches only their own record (their requests, CorrectionRequestTests): another one does not exist for them.
        (await ProposeAsync(client, AddPunch(adminEmployee, "ClockIn", "2027-01-15T15:00:00.000Z"), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);

        // Nothing was kept: no correction, no note, no entry beyond the punch.
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection;", employee)).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE Kind = 'CorrectionReason' AND EmployeeId IN (@id);", employee)).ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1);
    }

    private static JsonObject AddPunch(Guid employee, string type, string at) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = Workday,
        ["kind"] = "AddPunch",
        ["targetPunchId"] = null,
        ["proposed"] = new JsonObject { ["punchType"] = type, ["occurredAt"] = at },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = Reason,
    };

    private static JsonObject Target(
        Guid employee, string kind, Guid punch, JsonObject? proposed = null, string? reasonCode = "ForgotToPunch", string? reasonText = Reason)
    {
        var body = new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = Workday,
            ["kind"] = kind,
            ["targetPunchId"] = punch.ToString(),
        };
        if (proposed is not null)
        {
            body["proposed"] = proposed;
        }

        if (reasonCode is not null)
        {
            body["reasonCode"] = reasonCode;
        }

        if (reasonText is not null)
        {
            body["reasonText"] = reasonText;
        }

        return body;
    }

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static async Task<Guid> CreatedAsync(HttpClient client, JsonObject body)
    {
        var (status, answer, _) = await ProposeAsync(client, body, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        return Guid.Parse((string)answer["correctionId"]!);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> ProposeAsync(HttpClient client, JsonObject body, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Corrections, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key.ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.OriginalString);
    }

    private static Task<Dictionary<string, object?>> WithdrawalAsync(TestDatabase database, Guid correction) =>
        RowAsync(database, "SELECT * FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id AND EventType = 'Withdrawn';", correction);

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
