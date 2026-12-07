using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Contracts.Approvals;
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
/// The worker rejects a proposal of the employer with a counterproposal (BLK-F1-019 part 19h-4; 07 <c>POST /corrections/{id}/reject</c>, RN-187:
/// "Rejected (+ PendingApproval ligada si hay contrapropuesta)"): the proposal is rejected as without one, and the same transaction adds the values of the
/// worker as a request of their own linked to it, chained in the chain of the worker, that its approver finds in the inbox as any request (ADR-020).
/// </summary>
public sealed class CorrectionCounterProposalTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Comment = "Entré a las 8:55, no a las 8:45: lo dice el registro de la caseta.";

    // 09:00 in Mexico City, when the worker clocks in; 18:00, when they clock out; 20:00, when HR proposes; five minutes later, when the worker answers;
    // 21:30, when the approver decides; a minute later, when the worker delivers the decision to TimeTracking.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Six = Instant.FromUtc(2027, 1, 16, 0, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Answered = Instant.FromUtc(2027, 1, 16, 2, 5);
    private static readonly Instant Decided = Instant.FromUtc(2027, 1, 16, 3, 30);
    private static readonly Instant Applied = Instant.FromUtc(2027, 1, 16, 3, 31);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_187_the_worker_rejects_a_proposal_with_a_counterproposal_linked_to_it_that_its_approver_approves_as_any_request()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var events = (await EventsAsync(identity.Database)).Count;

        // RN-187: PendingEmployee → Rejected, and the counterproposal of the worker; the same key answers the same rejection (07 §1.4).
        clock.Now = Answered;
        var path = $"{Corrections}/{correction}/reject";
        var key = Guid.NewGuid();
        var (status, answer) = await CorrectionAnswerTests.SendAsync(client, path, Rejection("2027-01-15T14:55:00.000Z"), key);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        var eventId = Guid.Parse((string)answer["eventId"]!);
        var counter = Guid.Parse((string)answer["counterProposalId"]!);
        Same(answer, new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["eventId"] = eventId.ToString(),
            ["fromStatus"] = "PendingEmployee",
            ["status"] = "Rejected",
            ["recordedAt"] = "2027-01-16T02:05:00.000Z",
            ["counterProposalId"] = counter.ToString(),
        });
        var (replayed, again) = await CorrectionAnswerTests.SendAsync(client, path, Rejection("2027-01-15T14:55:00.000Z"), key);
        replayed.ShouldBe(HttpStatusCode.OK, again.ToJsonString());
        Same(again, answer);

        // The proposal waits for HR (RN-164); the counterproposal is a correction of its own, by the worker, with the kind, the punch, the workday and the
        // code of the reason of the proposal, linked to it, waiting for approval with no time of its own (ADR-020: its step has one).
        var recordedAt = Answered.ToDateTimeUtc();
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status").ShouldBe(["Rejected"]);
        var worker = (Guid)(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE Id = @id;", eventId))["ActorUserId"]!;
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", counter);
        Pick(row, "EmployeeId", "WorkdayDate", "Kind", "TargetPunchId", "ProposedPunchType", "ProposedOccurredAtUtc", "ProposedWorkdayDate", "ReasonCode", "Origin")
            .ShouldBe([employee, new DateTime(2027, 1, 15), "ChangeTime", punch, null, new DateTime(2027, 1, 15, 14, 55, 0, DateTimeKind.Utc), null, "ForgotToPunch", "Employee"]);
        Pick(row, "ProposedByUserId", "ProposedAtUtc", "ParentCorrectionId", "BatchId", "ObjectionCaseId", "IsExtemporaneous", "Status", "StatusChangedAtUtc")
            .ShouldBe([worker, recordedAt, correction, null, null, false, "PendingApproval", recordedAt]);
        Pick(row, "ResponseDueAtUtc", "AppliedAtUtc", "CreatedPunchId").ShouldBe([null, null, null]);
        var first = (await ApprovalApplicationTests.StepsAsync(identity.Database, counter)).ShouldHaveSingleItem();
        Pick(first, "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "ActorKind", "RecordedAtUtc", "NoteId")
            .ShouldBe(["CounterProposed", null, "PendingApproval", "Proposer", worker, "User", recordedAt, null]);
        ((byte[])first["ContentSha256"]!).ShouldBe((byte[])row["ContentSha256"]!);

        // Its reason is the comment of the rejection, in a note of its own: the rejection keeps its comment too, each with its salt.
        var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)row["ReasonNoteId"]!);
        Pick(note, "Kind", "SubjectId", "EmployeeId", "Text", "AuthorUserId", "CreatedAtUtc").ShouldBe(["CorrectionReason", counter, employee, Comment, worker, recordedAt]);
        var commitment = HMACSHA256.HashData((byte[])note["Salt"]!, Encoding.UTF8.GetBytes(Comment));
        ((byte[])note["Commitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(text)), ADR-004");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE Kind = 'CorrectionResponse' AND SubjectId = @id;", correction)).ShouldBe(1);

        // RN-160: the counterproposal holds the punch; the punch and its value in force did not change (RN-165).
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "EffectiveOccurredAtUtc", "IsCorrected", "OpenCorrectionId").ShouldBe([Nine.ToDateTimeUtc(), false, counter]);

        // The chain: the punch, the proposal, its rejection and the counterproposal, under the employer of the record; the comment is not in it.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "CorrectionProposed"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        chain.Columns[3].Employer.ShouldBe(await EmployerAsync(identity.Database, employee));
        chain.Columns[3].Source.ShouldBe((Guid)first["Id"]!);
        Same(BodyOf(chain.Entries[3]), new JsonObject
        {
            ["correctionId"] = counter.ToString(),
            ["kind"] = "ChangeTime",
            ["targetPunchId"] = punch.ToString(),
            ["proposed"] = new JsonObject { ["punchType"] = null, ["occurredAt"] = "2027-01-15T14:55:00.000Z", ["workdayDate"] = null },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonCommitment"] = Base64Url.EncodeToString(commitment),
            ["origin"] = "Employee",
            ["proposedBy"] = worker.ToString(),
            ["parentCorrectionId"] = correction.ToString(),
            ["contentSha256"] = Base64Url.EncodeToString((byte[])row["ContentSha256"]!),
        });
        Encoding.UTF8.GetString(chain.Entries[3].CanonicalBytes.Span).ShouldNotContain("caseta", Case.Insensitive, "the chain keeps the commitment, never the text");

        // The answer, the new request and the command that opens its step in the inbox of its approver (ADR-020), and the audit log without the comment.
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(CorrectionProposedV1), nameof(OpenApprovalV1)]);
        Read<CorrectionRespondedV1>(published[0]).ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Rejected));
        Read<CorrectionProposedV1>(published[1]).ShouldBe(new CorrectionProposedV1(counter, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.PendingApproval));
        Read<OpenApprovalV1>(published[2]).ShouldBe(new OpenApprovalV1(
            ApprovalSubjectModule.TimeTracking,
            ApprovalSubjectType.PunchCorrection,
            counter,
            EmployeeId.From(employee),
            ApprovalSubjectKind.PunchCorrection,
            UserId.From(worker),
            new LocalDate(2027, 1, 15),
            EffectiveTo: null));
        var entries = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        var rejected = entries.Where(static entry => entry.Action == "CorrectionRejected").ShouldHaveSingleItem();
        (rejected.EntityId, rejected.ActorUserId).ShouldBe((correction.ToString("D"), (Guid?)worker));
        ((string?)JsonNode.Parse(rejected.ScopeJson!)!["counterProposalId"]).ShouldBe(counter.ToString("D"));
        var requested = entries.Where(static entry => entry.Action == "CorrectionRequested").ShouldHaveSingleItem();
        (requested.EntityType, requested.EntityId, requested.ActorUserId).ShouldBe(("PunchCorrection", counter.ToString("D"), (Guid?)worker));
        var requestedScope = JsonNode.Parse(requested.ScopeJson!)!;
        ((string?)requestedScope["parentCorrectionId"], (string?)requestedScope["targetPunchId"], (string?)requestedScope["kind"])
            .ShouldBe((correction.ToString("D"), punch.ToString("D"), "ChangeTime"));
        string.Concat(entries.Select(static entry => entry.ScopeJson + entry.ChangesJson)).ShouldNotContain("caseta");

        // ADR-020: the step opens for its approver as any request of the worker (here the direct manager, RN-200), who approves it as it is.
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, counter);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, counter), "AssigneeKind").ShouldBe(["DirectManager"]);
        clock.Now = Decided;
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = "De acuerdo." }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        clock.Now = Applied;
        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);

        // RN-162: applied as an acceptance, by the approver; the value in force is the time of the worker, and the proposal still waits for HR (RN-164).
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", counter), "Status", "AppliedAtUtc")
            .ShouldBe(["Accepted", Applied.ToDateTimeUtc()]);
        Pick((await ApprovalApplicationTests.StepsAsync(identity.Database, counter))[^1], "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId")
            .ShouldBe(["ApprovedAsIs", "PendingApproval", "Accepted", "Approver", bossUser]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction), "Status").ShouldBe(["Rejected"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "EffectiveOccurredAtUtc", "IsCorrected", "OpenCorrectionId")
            .ShouldBe([new DateTime(2027, 1, 15, 14, 55, 0, DateTimeKind.Utc), true, null]);
        var longer = await LedgerTests.ReadChainAsync(identity.Database, employee);
        longer.Columns[^1].Type.ShouldBe("CorrectionResponded");
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, longer.Entries, longer.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_187_a_counterproposal_that_POST_corrections_would_refuse_is_refused_before_anything_is_written()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        clock.Now = Six;
        var (exited, exit) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockOut", WallClock(Six)));
        exited.ShouldBe(HttpStatusCode.Created, exit.ToJsonString());
        var exitPunch = Guid.Parse((string)exit["punch"]!["punchId"]!);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (invalidation, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "InvalidatePunch",
            ["targetPunchId"] = exitPunch.ToString(),
            ["reasonCode"] = "Other",
            ["reasonText"] = "La salida se marcó por error desde otro teléfono.",
        });
        clock.Now = Answered;
        var path = $"{Corrections}/{correction}/reject";

        // A counterproposal that POST /corrections would refuse for the same punch and workday, with its fields under counterProposal (07 §1.3).
        foreach (var (values, field, message) in new (JsonObject Values, string Field, string? Message)[]
        {
            (new JsonObject { ["occurredAt"] = "2027-01-15T15:00:00.000Z" }, "counterProposal.occurredAt", "Es la hora vigente del marcaje: la corrección no cambiaría nada."),
            (new JsonObject { ["occurredAt"] = "2027-01-15T14:45:00.000Z" }, "counterProposal", "La contrapropuesta es igual a la corrección que te propusieron: acéptala."),
            (new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-15T14:50:00.000Z" }, "counterProposal.punchType", null),
            (new JsonObject(), "counterProposal.occurredAt", null),
            (new JsonObject { ["occurredAt"] = "2027-01-13T15:00:00.000Z" }, "counterProposal.occurredAt", "Cae fuera de la jornada: debe ser de su día, del anterior o del siguiente."),
        })
        {
            var (refused, problem) = await CorrectionAnswerTests.SendAsync(client, path, new JsonObject { ["comment"] = Comment, ["counterProposal"] = values }, Guid.NewGuid());
            refused.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            var errors = problem["errors"]!.AsObject();
            errors.ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
            if (message is not null)
            {
                ((string?)errors[field]![0]).ShouldBe(message);
            }
        }

        // A member the counterproposal does not know is refused as in the body of POST /corrections.
        var unknown = new JsonObject { ["comment"] = Comment, ["counterProposal"] = new JsonObject { ["occurredAt"] = "2027-01-15T14:55:00.000Z", ["targetPunchId"] = exitPunch.ToString() } };
        (await CorrectionAnswerTests.SendAsync(client, path, unknown, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.BadRequest);

        // RN-022: the entry after the exit leaves the workday out of sequence.
        var (late, problemOfLate) = await CorrectionAnswerTests.SendAsync(client, path, Rejection("2027-01-16T00:30:00.000Z"), Guid.NewGuid());
        late.ShouldBe(HttpStatusCode.UnprocessableEntity, problemOfLate.ToJsonString());
        ((string?)problemOfLate["code"]).ShouldBe("CorrectionInvalidSequence");

        // An invalidation has no value to propose instead.
        var (invalid, problemOfInvalid) = await CorrectionAnswerTests.SendAsync(
            client, $"{Corrections}/{invalidation}/reject", Rejection("2027-01-16T00:05:00.000Z"), Guid.NewGuid());
        invalid.ShouldBe(HttpStatusCode.BadRequest, problemOfInvalid.ToJsonString());
        ((string?)problemOfInvalid["errors"]!["counterProposal"]![0]).ShouldBe("Una invalidación no lleva valores: recházala sin contrapropuesta.");

        // Nothing was kept: both proposals still wait, the worker wrote no note, and the chain has the punches and the proposals only.
        foreach (var waiting in new[] { correction, invalidation })
        {
            Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", waiting), "Status").ShouldBe(["PendingEmployee"]);
        }

        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(2);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE EmployeeId = @id AND Kind IN ('CorrectionResponse', 'CorrectionReason');", employee))
            .ShouldBe(2, "the reasons of the two proposals of HR");
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(4);

        // Without a counterproposal (null, as absent) the rejection opens nothing.
        var (alone, answer) = await CorrectionAnswerTests.SendAsync(client, path, new JsonObject { ["comment"] = Comment, ["counterProposal"] = null }, Guid.NewGuid());
        alone.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        answer.ContainsKey("counterProposalId").ShouldBeTrue(answer.ToJsonString());
        answer["counterProposalId"].ShouldBeNull();
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(2);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "OpenCorrectionId").ShouldBe([null]);
    }

    private static JsonObject Rejection(string at) =>
        new() { ["comment"] = Comment, ["counterProposal"] = new JsonObject { ["occurredAt"] = at } };

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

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
