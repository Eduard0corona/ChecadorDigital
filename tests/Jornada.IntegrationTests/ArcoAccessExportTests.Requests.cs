using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the requests of a worker (BLK-F1-033 parts 33i-1e-2b and 33i-1e-3; D56; 08 §4.10, "Solicitudes": the access "Procede"): the steps of the
/// approvals of her subjects (<c>req.ApprovalStep</c>), the notes about them (<c>req.RequestNote</c>), the delegations where she delegates or is the
/// delegate (<c>req.ApprovalDelegation</c>) and the escalations of her steps (<c>req.ApprovalEscalation</c>) of <c>Requests</c> in the package
/// <c>jornada-arco-access/v1</c>, with the records of its titular and nothing else: the result and the date of each decision and the comment that answers
/// what she asked for, never who decides or decided, the card or the changes of a step, the text of a note that neither she wrote nor answers her; her role
/// and her counterpart in each delegation, never who created or changed it when it was someone else; when each step escalated, never to whom; nor anything
/// of a colleague or of tenant B; nothing personal in a log. Kinds of a delegation that are not their canonical text fail the access closed. Under a legal
/// hold the access still delivers, and no operation changes a row of <c>req</c>, nor asks a hold.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string RequestsResolution = """{"admissibility":"Admissible","category":"Requests","grounds":[],"measure":"Deliver"}""";

    private const string ApprovalStepInsert = """
        INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
            AssigneeEmployeeId, AssigneeUserId, DelegatedFromEmployeeId, Status, DueAtUtc, EscalationLevel, DecidedByUserId, DecidedAtUtc, DecisionPayloadJson,
            NoteId, SummaryJson, CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
        """;

    private const string RequestNoteInsert = """
        INSERT INTO req.RequestNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc, RetainUntilUtc, SuppressedAtUtc)
        """;

    // The card of the inbox, as TimeTracking gives it for a correction (CorrectionApprovalSubject), and the changes of an approval: values of the
    // correction that time.PunchCorrection delivers with their evidence (part 33i-1b-2), never here.
    private const string StepCard = """{"correctionId":"c","workdayDate":"2027-05-03","kind":"ChangeTime","proposed":{"occurredAt":"2027-05-03T14:07:00Z"},"reasonCode":"ForgotToPunch"}""";

    private const string StepChanges = """{"proposed":{"occurredAt":"2027-05-04T13:58:00.000Z"}}""";

    private const string ApprovalDelegationInsert = """
        INSERT INTO req.ApprovalDelegation (Id, TenantId, DelegatorEmployeeId, DelegateEmployeeId, StartDate, EndDate, SubjectKindsJson, ReassignPending,
            IsDefault, Status, CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
        """;

    private const string ApprovalEscalationInsert = """
        INSERT INTO req.ApprovalEscalation (Id, TenantId, ApprovalStepId, EscalationLevel, EscalatedToEmployeeId, EscalatedToUserId, RecordedAtUtc,
            ActorUserId, ActorKind, OnBehalfOfUserId)
        """;

    private const string StepStore = "Sql:req.ApprovalStep";

    private const string NoteStore = "Sql:req.RequestNote";

    private const string DelegationStore = "Sql:req.ApprovalDelegation";

    private const string EscalationStore = "Sql:req.ApprovalEscalation";

    private static readonly string[] RequestsTables = ["req.ApprovalStep", "req.RequestNote", "req.ApprovalDelegation", "req.ApprovalEscalation"];

    private static readonly string[] StepFields =
    [
        "subjectModule", "subjectType", "subjectId", "requesterUserId", "requesterWithheld", "level", "assigneeKind", "assigneeWithheld", "status", "dueAt",
        "escalationLevel", "decidedAt", "decidedByWithheld", "changesWithheld", "summaryWithheld", "noteId", "createdAt", "updatedAt",
    ];

    private static readonly string[] NoteFields = ["kind", "subjectId", "commitment", "text", "textWithheld", "createdAt", "retainUntil", "suppressedAt"];

    private static readonly string[] DelegationFields =
    [
        "role", "counterpartEmployeeId", "startDate", "endDate", "subjectKinds", "reassignPending", "isDefault", "status", "createdAt", "createdByUserId",
        "createdByWithheld", "updatedAt", "updatedByUserId", "updatedByWithheld",
    ];

    private static readonly string[] EscalationFields = ["approvalStepId", "escalationLevel", "escalatedToWithheld", "recordedAt", "actorKind", "actorWithheld"];

    [Fact]
    public async Task PRV_018_the_access_delivers_the_requests_of_the_worker_with_the_answers_to_her_and_nothing_of_who_decided_another_text_a_colleague_or_tenant_B()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var r = await SeedRequestsAsync(database);
        var (request, sha) = await AnsweredRequestAsync(database, r.Ana, 1, RequestsResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 11), "her request and its resolution, 4 steps and 5 notes");
        var text = Encoding.UTF8.GetString(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"));
        var package = JsonNode.Parse(text)!.AsObject();
        Categories(package).ShouldBe(["Requests"]);
        var requests = Category(package, "Requests")["stores"]!.AsArray();

        // The steps: her four, with their digest; each with its exact fields (the package orders them by name).
        var steps = Store(requests, StepStore);
        ((string?)steps["status"], (int?)steps["items"]).ShouldBe(("Delivered", 4));
        ((string?)steps["itemsSha256"]).ShouldBe(Digest($"{r.Rejected:D}", $"{r.Approved:D}", $"{r.Pending:D}", $"{r.OnBehalf:D}"));
        var rejected = Record(steps, r.Rejected);
        rejected.Select(static field => field.Key).ShouldBe([.. StepFields.Order(StringComparer.Ordinal)]);
        ((string?)rejected["subjectModule"], (string?)rejected["subjectType"], (string?)rejected["subjectId"], (long?)rejected["level"])
            .ShouldBe(("TimeTracking", "PunchCorrection", r.RejectedCorrection.ToString(), 1L));
        ((string?)rejected["requesterUserId"], (bool?)rejected["requesterWithheld"]).ShouldBe((r.AnaUser.ToString(), false), "she asked for it");
        ((string?)rejected["assigneeKind"], (bool?)rejected["assigneeWithheld"]).ShouldBe(("DirectManager", true), "the kind of the route, not her manager");
        ((string?)rejected["status"], (string?)rejected["decidedAt"], (bool?)rejected["decidedByWithheld"]).ShouldBe(("Rejected", "2027-05-04T16:30:00.123Z", true));
        ((bool?)rejected["changesWithheld"], (bool?)rejected["summaryWithheld"], (string?)rejected["noteId"]).ShouldBe((false, true, r.ManagerNote.ToString()));
        ((string?)rejected["dueAt"], (long?)rejected["escalationLevel"], (string?)rejected["createdAt"], (string?)rejected["updatedAt"])
            .ShouldBe(("2027-05-05T15:00:00.000Z", 0L, "2027-05-03T15:00:00.250Z", "2027-05-04T16:30:00.123Z"));
        var approved = Record(steps, r.Approved);
        ((string?)approved["assigneeKind"], (bool?)approved["assigneeWithheld"], (string?)approved["status"], (bool?)approved["changesWithheld"])
            .ShouldBe(("HrOfScope", false, "Approved", true), "approved with changes, which the counterproposal delivers");
        ((bool?)approved["decidedByWithheld"], (long?)approved["escalationLevel"]).ShouldBe((true, 1L));
        var pending = Record(steps, r.Pending);
        ((string?)pending["status"], (string?)pending["decidedAt"], (bool?)pending["decidedByWithheld"], (string?)pending["noteId"], (string?)pending["updatedAt"])
            .ShouldBe(("Pending", null, false, null, null), "nobody decided it yet");
        var onBehalf = Record(steps, r.OnBehalf);
        ((string?)onBehalf["requesterUserId"], (bool?)onBehalf["requesterWithheld"]).ShouldBe((null, true), "HR asked for it");
        ((string?)onBehalf["assigneeKind"], (bool?)onBehalf["assigneeWithheld"]).ShouldBe(("SpecificUser", true));

        // The notes: the answers to what she asked for and her own text, delivered; the comment on what HR asked for, withheld; a suppressed one, empty.
        var notes = Store(requests, NoteStore);
        ((string?)notes["status"], (int?)notes["items"]).ShouldBe(("Delivered", 5));
        ((string?)notes["itemsSha256"]).ShouldBe(Digest($"{r.ManagerNote:D}", $"{r.HrNote:D}", $"{r.OtherNote:D}", $"{r.OwnNote:D}", $"{r.Suppressed:D}"));
        var answer = Record(notes, r.ManagerNote);
        answer.Select(static field => field.Key).ShouldBe([.. NoteFields.Order(StringComparer.Ordinal)]);
        ((string?)answer["kind"], (string?)answer["subjectId"], (string?)answer["text"], (bool?)answer["textWithheld"])
            .ShouldBe(("DecisionComment", r.Rejected.ToString(), "Falta el comprobante de la visita", false), "RN-187: the answer to her request");
        ((string?)answer["commitment"], (string?)answer["createdAt"], (string?)answer["retainUntil"], (string?)answer["suppressedAt"])
            .ShouldBe((Convert.ToHexStringLower(r.Commitment), "2027-05-04T16:30:00.123Z", null, null));
        ((string?)Record(notes, r.HrNote)["text"]).ShouldBe("Ajustado a la hora del torniquete");
        var other = Record(notes, r.OtherNote);
        ((string?)other["text"], (bool?)other["textWithheld"]).ShouldBe((null, true), "the comment on what HR asked for is not addressed to her");
        ((string?)Record(notes, r.OwnNote)["text"], (bool?)Record(notes, r.OwnNote)["textWithheld"]).ShouldBe(("Escribo yo: estaba en la junta", false));
        var suppressed = Record(notes, r.Suppressed);
        ((string?)suppressed["text"], (bool?)suppressed["textWithheld"], (string?)suppressed["suppressedAt"], (string?)suppressed["retainUntil"])
            .ShouldBe((null, false, "2027-06-01T09:00:00.000Z", "2027-06-01T09:00:00.000Z"), "nothing left to withhold");

        // Nothing of who decides or decided, of HR, of Bruno, of Carla or of tenant B; neither the card nor the changes of a step, nor a salt.
        foreach (var absent in new[]
        {
            r.Manager, r.ManagerUser, r.Hr, r.Bruno, r.BrunoUser, r.BrunoStep, r.BrunoNote, r.Carla, r.CarlaStep, r.CarlaNote, r.StepInB, r.NoteInB,
        })
        {
            text.ShouldNotContain(absent.ToString(), Case.Insensitive);
        }

        foreach (var withheld in new[]
        {
            "Revisado con Bruno", "Comentario para Bruno", "Texto para Carla", "Nota en B", "ForgotToPunch", "2027-05-03T14:07", "2027-05-04T13:58",
            Convert.ToHexStringLower(r.Salt),
        })
        {
            text.ShouldNotContain(withheld, Case.Insensitive);
        }

        (await RowsAsync(database, $"SELECT DataCategory, ItemCount FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' ORDER BY DataCategory;"))
            .ShouldBe(["Requests|11"]);

        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { r.Ana.ToString(), r.AnaUser.ToString(), r.Rejected.ToString(), "Falta el comprobante", "torniquete", "Escribo yo" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_user_alone_finds_nothing_in_req_and_a_worker_without_an_account_gets_her_steps_with_every_text_of_someone_else_withheld()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var r = await SeedRequestsAsync(database);

        // The user of Ana alone: a user only asks, decides or writes in req, so nothing is read for it.
        var byUser = PersonalDataSubject.Of(UserId.From(r.AnaUser));
        (await RequestsDeliveredAsync(database, "req.ApprovalStep", byUser)).ShouldBeEmpty();
        (await RequestsDeliveredAsync(database, "req.RequestNote", byUser)).ShouldBeEmpty();

        // Ana: her steps in the order they were opened and her notes in the order they were written.
        var ana = PersonalDataSubject.Of(EmployeeId.From(r.Ana));
        (await RequestsDeliveredAsync(database, "req.ApprovalStep", ana)).ShouldBe([$"{r.Rejected:D}", $"{r.Approved:D}", $"{r.Pending:D}", $"{r.OnBehalf:D}"]);
        (await RequestsDeliveredAsync(database, "req.RequestNote", ana))
            .ShouldBe([$"{r.ManagerNote:D}", $"{r.HrNote:D}", $"{r.OtherNote:D}", $"{r.OwnNote:D}", $"{r.Suppressed:D}"]);

        // Carla never had an account: HR asked for her step, so who asked and the comment of HR on it are withheld.
        var carla = PersonalDataSubject.Of(EmployeeId.From(r.Carla));
        var steps = await RequestsRecordsAsync(database, "req.ApprovalStep", carla);
        steps.Select(static record => record.Id).ShouldBe([$"{r.CarlaStep:D}"]);
        ((string?)steps[0].Fields["requesterUserId"].Written, (bool?)steps[0].Fields["requesterWithheld"].Written).ShouldBe((null, true));
        var notes = await RequestsRecordsAsync(database, "req.RequestNote", carla);
        notes.Select(static record => record.Id).ShouldBe([$"{r.CarlaNote:D}"]);
        ((string?)notes[0].Fields["text"].Written, (bool?)notes[0].Fields["textWithheld"].Written).ShouldBe((null, true));
    }

    [Fact]
    public async Task PRV_018_the_access_delivers_her_delegations_with_her_role_and_counterpart_and_the_escalations_of_her_steps_and_nothing_of_who_created_them_where_they_went_others_or_tenant_B()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var r = await SeedRequestsAsync(database);
        var d = await SeedDelegationsAsync(database, r);
        var (request, sha) = await AnsweredRequestAsync(database, r.Ana, 1, RequestsResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount)
            .ShouldBe((nameof(ExportJobStatus.Completed), null, 16), "her request and its resolution, 4 steps, 5 notes, 2 delegations and 3 escalations");
        var text = Encoding.UTF8.GetString(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"));
        var package = JsonNode.Parse(text)!.AsObject();
        var requests = Category(package, "Requests")["stores"]!.AsArray();
        (Store(requests, StepStore)["items"]!.GetValue<int>(), Store(requests, NoteStore)["items"]!.GetValue<int>()).ShouldBe((4, 5), "part 33i-1e-2b, unchanged");

        // The delegations: the one her manager gave her and the one she gave Bruno, each with her role, her counterpart and its exact fields.
        var delegations = Store(requests, DelegationStore);
        ((string?)delegations["status"], (int?)delegations["items"]).ShouldBe(("Delivered", 2));
        ((string?)delegations["itemsSha256"]).ShouldBe(Digest($"{d.Received:D}", $"{d.Gave:D}"));
        var gave = Record(delegations, d.Gave);
        gave.Select(static field => field.Key).ShouldBe([.. DelegationFields.Order(StringComparer.Ordinal)]);
        ((string?)gave["role"], (string?)gave["counterpartEmployeeId"]).ShouldBe(("Delegator", r.Bruno.ToString()), "she gave her steps to Bruno");
        ((string?)gave["startDate"], (string?)gave["endDate"], (string?)gave["subjectKinds"])
            .ShouldBe(("2027-07-01", "2027-07-15", """["PunchCorrection","Vacation"]"""), "the stored canonical text of its kinds");
        ((bool?)gave["reassignPending"], (bool?)gave["isDefault"], (string?)gave["status"]).ShouldBe((true, false, "Active"));
        ((string?)gave["createdAt"], (string?)gave["createdByUserId"], (bool?)gave["createdByWithheld"])
            .ShouldBe(("2027-06-20T17:05:00.250Z", r.AnaUser.ToString(), false), "she created it, as her own act in the audit log");
        ((string?)gave["updatedAt"], (string?)gave["updatedByUserId"], (bool?)gave["updatedByWithheld"]).ShouldBe((null, null, false), "never changed");
        var received = Record(delegations, d.Received);
        ((string?)received["role"], (string?)received["counterpartEmployeeId"]).ShouldBe(("Delegate", r.Manager.ToString()), "she decided the steps of her manager");
        ((string?)received["startDate"], (string?)received["endDate"], (string?)received["subjectKinds"]).ShouldBe(("2027-06-01", "2027-06-10", """["Vacation"]"""));
        ((bool?)received["reassignPending"], (bool?)received["isDefault"], (string?)received["status"]).ShouldBe((false, true, "Ended"));
        ((string?)received["createdAt"], (string?)received["createdByUserId"], (bool?)received["createdByWithheld"])
            .ShouldBe(("2027-05-25T09:00:00.000Z", null, true), "HR created it for her manager (07: \"o de un jefe, por RH\")");
        ((string?)received["updatedAt"], (string?)received["updatedByUserId"], (bool?)received["updatedByWithheld"])
            .ShouldBe(("2027-06-05T12:00:00.007Z", null, true), "her manager ended it early");

        // The escalations of her steps, in the order they were recorded: by the system, with whether it went to someone and never to whom.
        var escalations = Store(requests, EscalationStore);
        ((string?)escalations["status"], (int?)escalations["items"]).ShouldBe(("Delivered", 3));
        ((string?)escalations["itemsSha256"]).ShouldBe(Digest($"{d.ToHr:D}", $"{d.ToManagerAbove:D}", $"{d.ToUser:D}"));
        var toHr = Record(escalations, d.ToHr);
        toHr.Select(static field => field.Key).ShouldBe([.. EscalationFields.Order(StringComparer.Ordinal)]);
        ((string?)toHr["approvalStepId"], (long?)toHr["escalationLevel"], (bool?)toHr["escalatedToWithheld"])
            .ShouldBe((r.Approved.ToString(), 1L, false), "HR of the scope, a pool: nothing to withhold");
        ((string?)toHr["recordedAt"], (string?)toHr["actorKind"], (bool?)toHr["actorWithheld"]).ShouldBe(("2027-05-05T15:00:00.000Z", "System", false));
        var toManagerAbove = Record(escalations, d.ToManagerAbove);
        ((string?)toManagerAbove["approvalStepId"], (long?)toManagerAbove["escalationLevel"], (bool?)toManagerAbove["escalatedToWithheld"])
            .ShouldBe((r.Pending.ToString(), 1L, true), "the manager above her manager, withheld");
        ((string?)toManagerAbove["recordedAt"], (string?)toManagerAbove["actorKind"]).ShouldBe(("2027-05-08T15:00:00.125Z", "System"));
        var toUser = Record(escalations, d.ToUser);
        ((string?)toUser["approvalStepId"], (long?)toUser["escalationLevel"], (bool?)toUser["escalatedToWithheld"]).ShouldBe((r.Pending.ToString(), 2L, true));

        // Nothing of who created or changed a delegation of hers when it was someone else, of where a step went, of the delegation of Bruno and Carla, of
        // the escalation of Bruno's step, nor of tenant B.
        foreach (var absent in new[]
        {
            r.Hr, r.ManagerUser, d.ManagerAbove, d.ManagerAboveUser, d.Others, r.Carla, r.BrunoUser, d.BrunoEscalation, r.BrunoStep, d.DelegationInB,
            d.EscalationInB, r.StepInB,
        })
        {
            text.ShouldNotContain(absent.ToString(), Case.Insensitive);
        }

        text.ShouldNotContain("2027-08-01", Case.Insensitive, "the dates of the delegation of Bruno and Carla");
        text.ShouldNotContain("2027-09-01", Case.Insensitive, "the dates of the delegation in tenant B");
        (await RowsAsync(database, $"SELECT DataCategory, ItemCount FROM compl.ArcoCommandRun WHERE ArcoRequestId = '{request}' ORDER BY DataCategory;"))
            .ShouldBe(["Requests|16"]);

        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { r.Ana, r.AnaUser, r.Bruno, r.Manager, d.Gave, d.Received, d.ToHr, d.ToManagerAbove, d.ToUser, r.Pending })
        {
            logs.ShouldNotContain(personal.ToString(), Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_user_alone_finds_no_delegation_nor_escalation_each_person_of_a_delegation_finds_hers_and_kinds_not_canonical_fail_the_access_closed()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var r = await SeedRequestsAsync(database);
        var d = await SeedDelegationsAsync(database, r);

        // The user of Ana alone: a user only creates or changes a delegation, so nothing is read for it.
        var byUser = PersonalDataSubject.Of(UserId.From(r.AnaUser));
        (await RequestsDeliveredAsync(database, "req.ApprovalDelegation", byUser)).ShouldBeEmpty();
        (await RequestsDeliveredAsync(database, "req.ApprovalEscalation", byUser)).ShouldBeEmpty();

        // Ana: her delegations in the order they start, the escalations of her steps in the order they were recorded.
        var ana = PersonalDataSubject.Of(EmployeeId.From(r.Ana));
        (await RequestsDeliveredAsync(database, "req.ApprovalDelegation", ana)).ShouldBe([$"{d.Received:D}", $"{d.Gave:D}"]);
        (await RequestsDeliveredAsync(database, "req.ApprovalEscalation", ana)).ShouldBe([$"{d.ToHr:D}", $"{d.ToManagerAbove:D}", $"{d.ToUser:D}"]);

        // Bruno: the delegate of Ana's, which she created, and the delegator of his own to Carla, which he created; the escalation of his step.
        var bruno = await RequestsRecordsAsync(database, "req.ApprovalDelegation", PersonalDataSubject.Of(EmployeeId.From(r.Bruno)));
        bruno.Select(static record => record.Id).ShouldBe([$"{d.Gave:D}", $"{d.Others:D}"]);
        ((string?)bruno[0].Fields["role"].Written, (string?)bruno[0].Fields["counterpartEmployeeId"].Written, (bool?)bruno[0].Fields["createdByWithheld"].Written)
            .ShouldBe(("Delegate", r.Ana.ToString(), true), "Ana created it");
        ((string?)bruno[1].Fields["role"].Written, (string?)bruno[1].Fields["counterpartEmployeeId"].Written, (string?)bruno[1].Fields["createdByUserId"].Written)
            .ShouldBe(("Delegator", r.Carla.ToString(), r.BrunoUser.ToString()));
        (await RequestsDeliveredAsync(database, "req.ApprovalEscalation", PersonalDataSubject.Of(EmployeeId.From(r.Bruno)))).ShouldBe([$"{d.BrunoEscalation:D}"]);

        // Carla never had an account: she is the delegate of Bruno's, and who created it is withheld.
        var carla = await RequestsRecordsAsync(database, "req.ApprovalDelegation", PersonalDataSubject.Of(EmployeeId.From(r.Carla)));
        carla.Select(static record => record.Id).ShouldBe([$"{d.Others:D}"]);
        ((string?)carla[0].Fields["role"].Written, (string?)carla[0].Fields["createdByUserId"].Written, (bool?)carla[0].Fields["createdByWithheld"].Written)
            .ShouldBe(("Delegate", null, true));
        (await RequestsDeliveredAsync(database, "req.ApprovalEscalation", PersonalDataSubject.Of(EmployeeId.From(r.Carla)))).ShouldBeEmpty();

        // A delegation to Ana whose kinds are not their canonical text (out of order), written by hand: the CHECK of the column lets it through. Her
        // access fails closed, never delivering it as something close to it, and the export fails at once with nothing of the row in a log.
        var damaged = Guid.CreateVersion7();
        await ExecuteAsync(database, $"""
            {ApprovalDelegationInsert}
            VALUES ('{damaged}', @tenant, '{r.Carla}', '{r.Ana}', '2027-10-01', '2027-10-02', N'["Vacation","LateArrivalPermission"]', 0, 0, 'Active',
                    '2027-09-20T10:00:00', '{r.Hr}', NULL, NULL);
            """);
        (await Should.ThrowAsync<InvalidOperationException>(() => RequestsDeliveredAsync(database, "req.ApprovalDelegation", ana))).Message
            .ShouldContain("not their canonical text");
        (await RequestsDeliveredAsync(database, "req.ApprovalDelegation", PersonalDataSubject.Of(EmployeeId.From(r.Bruno))))
            .ShouldBe([$"{d.Gave:D}", $"{d.Others:D}"], "the damaged row is not of Bruno");

        var (request, sha) = await AnsweredRequestAsync(database, r.Ana, 1, RequestsResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode).ShouldBe((nameof(ExportJobStatus.Failed), ExportGenerationErrors.GenerationFailed));
        (await FilesAsync(database, job.Id)).ShouldBeEmpty();
        var logs = world.Logs.Text();
        foreach (var personal in new[] { damaged.ToString(), r.Ana.ToString(), r.Carla.ToString(), "LateArrivalPermission" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_of_the_requests_still_delivers_and_no_operation_changes_a_row_of_req_nor_asks_a_hold()
    {
        var world = await WorldAsync(new Accounts(), withIdentity: true);
        await using var database = world.Database;
        var r = await SeedRequestsAsync(database);
        await SeedDelegationsAsync(database, r);

        // Ana and Bruno as workers of the structure, so that the filter places them (a worker it cannot place is held, D28).
        await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, r.Ana, r.Bruno);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{r.Ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "Requests"));
        var before = await RequestsSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of Requests: the suppression of a step, a delegation or an escalation does not apply
        // and that of a note waits for the privileged path, the block of a resolution records only the resolution, the dissociation keeps the step, the
        // delegation and the escalation and waits for the privileged path for the text of a note, the block by term is of BLK-F2-001 and R-LAB never
        // deletes. Nothing is erased, so the filter is never asked, for Ana (held) or Bruno.
        foreach (var store in RequestsTables)
        {
            var note = store == "req.RequestNote";
            foreach (var worker in new[] { r.Ana, r.Bruno })
            {
                var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
                Task<(PersonalDataResult Result, int Asked)> Suppress() =>
                    HandlerAsync(database, store, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token), DataCategory.Requests);
                if (note)
                {
                    (await Should.ThrowAsync<InvalidOperationException>(Suppress)).Message.ShouldContain("part 33g-1, PR #48", Case.Sensitive, store);
                }
                else
                {
                    var notApplicable = await Suppress();
                    (notApplicable.Result.Applies, notApplicable.Result.NotApplicableGround, notApplicable.Asked).ShouldBe((false, PersonalDataGround.LegalObligation, 0));
                }

                var blocked = await HandlerAsync(database, store, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token), DataCategory.Requests);
                (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0), store);
                foreach (var selection in new RetentionSelection[] { new RetentionSelection.OfSubjects(subject), new RetentionSelection.RecordedBefore(Instant.FromUtc(2027, 8, 1, 0, 0)) })
                {
                    Task<(PersonalDataResult Result, int Asked)> Expire(RetentionMeasure measure) =>
                        HandlerAsync(database, store, (handler, holds) => handler.ExpireAsync(Term(measure, selection, holds), Token), DataCategory.Requests);
                    if (note)
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(() => Expire(RetentionMeasure.Dissociate))).Message
                            .ShouldContain("part 33g-1, PR #48", Case.Sensitive, store);
                    }
                    else
                    {
                        var kept = await Expire(RetentionMeasure.Dissociate);
                        (kept.Result.Applies, kept.Result.Outcomes.Count, kept.Asked).ShouldBe((true, 0, 0), store);
                    }

                    foreach (var (measure, pending) in new[] { (RetentionMeasure.Block, "BLK-F2-001"), (RetentionMeasure.Delete, "never deletes") })
                    {
                        (await Should.ThrowAsync<InvalidOperationException>(() => Expire(measure))).Message.ShouldContain(pending, Case.Sensitive, $"{store} {measure}");
                    }
                }
            }
        }

        // The hold is real: the filter of Requests holds Ana and not Bruno.
        (await NoticeHeldAsync(database, r.Ana), await NoticeHeldAsync(database, r.Bruno)).ShouldBe((true, false));

        // The access is no erasure: it delivers what the hold keeps.
        var (request, sha) = await AnsweredRequestAsync(database, r.Ana, 1, RequestsResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 16));

        (await RequestsSnapshotAsync(database)).ShouldBe(before, "nothing of req changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    // The ids of the records the handler of the store delivers for the subject, in the order it writes them.
    private static async Task<List<string>> RequestsDeliveredAsync(TestDatabase database, string store, PersonalDataSubject subject) =>
        [.. (await RequestsRecordsAsync(database, store, subject)).Select(static record => record.Id)];

    // The records the handler of the store delivers for the subject, in the order it writes them, as the package receives them.
    private static async Task<List<PersonalDataRecord>> RequestsRecordsAsync(TestDatabase database, string store, PersonalDataSubject subject)
    {
        var delivery = new AuditDelivery();
        var (result, asked) = await HandlerAsync(
            database, store, (handler, holds) => handler.DeliverAsync(Personal(subject, holds), delivery, Token), DataCategory.Requests);
        (result.Applies, asked).ShouldBe((true, 0), store);
        result.Outcomes.Sum(static outcome => outcome.ItemCount).ShouldBe(delivery.Records.Count, store);
        return delivery.Records;
    }

    // Every row of the four tables in each tenant, under its row-level security, with every column (the version of a step and of a delegation included, which
    // any change moves; an escalation is append-only and has none).
    private static async Task<List<string>> RequestsSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var table in RequestsTables)
            {
                var read = await RowsAsync(database, $"SELECT * FROM {table} ORDER BY Id;", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} {table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    /// <summary>
    /// In tenant A, with the accounts of Ana, Bruno and the manager (Carla has none): four steps of Ana's corrections, one rejected by her manager with his
    /// comment and a note suppressed by the retention, one approved with changes by HR with its comment (escalated once), one pending and one HR asked
    /// for, assigned to the manager by user and rejected with his comment, on which Ana wrote a note too; a step of Bruno rejected with its comment; and a
    /// step HR asked for Carla, rejected with HR's comment. In tenant B, a step of Ana's id asked for by her user, with its comment, which row-level security
    /// keeps out.
    /// </summary>
    private static async Task<RequestsWorld> SeedRequestsAsync(TestDatabase database)
    {
        var r = new RequestsWorld();
        var (salt, commitment) = ($"0x{Convert.ToHexString(r.Salt)}", $"0x{Convert.ToHexString(r.Commitment)}");
        await ExecuteAsync(database, $"""
            {ApprovalStepInsert}
            VALUES ('{r.Rejected}', @tenant, 'TimeTracking', 'PunchCorrection', '{r.RejectedCorrection}', '{r.Ana}', '{r.AnaUser}', 1, 'DirectManager',
                    '{r.Manager}', NULL, NULL, 'Rejected', '2027-05-05T15:00:00', 0, '{r.ManagerUser}', '2027-05-04T16:30:00.123', NULL,
                    '{r.ManagerNote}', N'{StepCard}', '2027-05-03T15:00:00.250', NULL, '2027-05-04T16:30:00.123', '{r.ManagerUser}'),
                   ('{r.Approved}', @tenant, 'TimeTracking', 'PunchCorrection', '{Guid.CreateVersion7()}', '{r.Ana}', '{r.AnaUser}', 1, 'HrOfScope',
                    NULL, NULL, NULL, 'Approved', '2027-05-06T15:00:00', 1, '{r.Hr}', '2027-05-06T10:00:00', N'{StepChanges}',
                    '{r.HrNote}', N'{StepCard}', '2027-05-04T15:00:00', NULL, '2027-05-06T10:00:00', '{r.Hr}'),
                   ('{r.Pending}', @tenant, 'TimeTracking', 'PunchCorrection', '{Guid.CreateVersion7()}', '{r.Ana}', '{r.AnaUser}', 1, 'DirectManager',
                    '{r.Manager}', NULL, NULL, 'Pending', '2027-05-09T15:00:00', 0, NULL, NULL, NULL,
                    NULL, N'{StepCard}', '2027-05-07T15:00:00', NULL, NULL, NULL),
                   ('{r.OnBehalf}', @tenant, 'TimeTracking', 'PunchCorrection', '{Guid.CreateVersion7()}', '{r.Ana}', '{r.Hr}', 1, 'SpecificUser',
                    NULL, '{r.ManagerUser}', NULL, 'Rejected', '2027-05-10T15:00:00', 0, '{r.ManagerUser}', '2027-05-09T12:00:00', NULL,
                    '{r.OtherNote}', N'{StepCard}', '2027-05-08T15:00:00', '{r.Hr}', '2027-05-09T12:00:00', '{r.ManagerUser}'),
                   ('{r.BrunoStep}', @tenant, 'TimeTracking', 'PunchCorrection', '{Guid.CreateVersion7()}', '{r.Bruno}', '{r.BrunoUser}', 1, 'DirectManager',
                    '{r.Manager}', NULL, NULL, 'Rejected', '2027-05-05T15:00:00', 0, '{r.ManagerUser}', '2027-05-04T17:00:00', NULL,
                    '{r.BrunoNote}', N'{StepCard}', '2027-05-03T16:00:00', NULL, '2027-05-04T17:00:00', '{r.ManagerUser}'),
                   ('{r.CarlaStep}', @tenant, 'TimeTracking', 'PunchCorrection', '{Guid.CreateVersion7()}', '{r.Carla}', '{r.Hr}', 1, 'HrOfScope',
                    NULL, NULL, NULL, 'Rejected', '2027-05-05T15:00:00', 0, '{r.Hr}', '2027-05-04T18:00:00', NULL,
                    '{r.CarlaNote}', N'{StepCard}', '2027-05-03T17:00:00', NULL, '2027-05-04T18:00:00', '{r.Hr}');
            {RequestNoteInsert}
            VALUES ('{r.ManagerNote}', @tenant, '{r.Ana}', 'DecisionComment', '{r.Rejected}', N'Falta el comprobante de la visita', {salt}, {commitment},
                    '{r.ManagerUser}', '2027-05-04T16:30:00.123', NULL, NULL),
                   ('{r.HrNote}', @tenant, '{r.Ana}', 'DecisionComment', '{r.Approved}', N'Ajustado a la hora del torniquete', {salt}, {commitment},
                    '{r.Hr}', '2027-05-06T10:00:00', NULL, NULL),
                   ('{r.OtherNote}', @tenant, '{r.Ana}', 'DecisionComment', '{r.OnBehalf}', N'Revisado con Bruno Díaz en su turno', {salt}, {commitment},
                    '{r.ManagerUser}', '2027-05-09T12:00:00', NULL, NULL),
                   ('{r.OwnNote}', @tenant, '{r.Ana}', 'DecisionComment', '{r.OnBehalf}', N'Escribo yo: estaba en la junta', {salt}, {commitment},
                    '{r.AnaUser}', '2027-05-09T13:00:00', NULL, NULL),
                   ('{r.Suppressed}', @tenant, '{r.Ana}', 'DecisionComment', '{r.Rejected}', NULL, NULL, {commitment},
                    '{r.ManagerUser}', '2027-05-10T09:00:00', '2027-06-01T09:00:00', '2027-06-01T09:00:00'),
                   ('{r.BrunoNote}', @tenant, '{r.Bruno}', 'DecisionComment', '{r.BrunoStep}', N'Comentario para Bruno', {salt}, {commitment},
                    '{r.ManagerUser}', '2027-05-04T17:00:00', NULL, NULL),
                   ('{r.CarlaNote}', @tenant, '{r.Carla}', 'DecisionComment', '{r.CarlaStep}', N'Texto para Carla', {salt}, {commitment},
                    '{r.Hr}', '2027-05-04T18:00:00', NULL, NULL);
            """);
        await ExecuteInAsync(database, TestDatabase.TenantB, $"""
            {ApprovalStepInsert}
            VALUES ('{r.StepInB}', @tenant, 'TimeTracking', 'PunchCorrection', '{Guid.CreateVersion7()}', '{r.Ana}', '{r.AnaUser}', 1, 'HrOfScope',
                    NULL, NULL, NULL, 'Rejected', '2027-05-05T15:00:00', 0, '{r.Hr}', '2027-05-04T19:00:00', NULL,
                    '{r.NoteInB}', N'{StepCard}', '2027-05-03T18:00:00', NULL, '2027-05-04T19:00:00', '{r.Hr}');
            {RequestNoteInsert}
            VALUES ('{r.NoteInB}', @tenant, '{r.Ana}', 'DecisionComment', '{r.StepInB}', N'Nota en B', {salt}, {commitment},
                    '{r.Hr}', '2027-05-04T19:00:00', NULL, NULL);
            """);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, r.AnaUser, r.Ana, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, r.BrunoUser, r.Bruno, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, r.ManagerUser, r.Manager, "Active");
        }

        return r;
    }

    /// <summary>
    /// Over <see cref="SeedRequestsAsync"/>, in tenant A: a delegation Ana gave Bruno, created by her; one her manager gave her, created by HR and ended
    /// early by him; and one Bruno gave Carla, created by him. Three escalations of Ana's steps, by the system: of the approved one to HR of the scope (no
    /// id), and of the pending one to the manager above her manager (by his record) and then to a user; and one of Bruno's step. In tenant B, a delegation
    /// of Ana's id created by her user and an escalation of the step of her id there, which row-level security keeps out. Every row written by hand, as the
    /// tests of the schema of BLK-F2-004 part 4b.
    /// </summary>
    private static async Task<DelegationsWorld> SeedDelegationsAsync(TestDatabase database, RequestsWorld r)
    {
        var d = new DelegationsWorld();
        await ExecuteAsync(database, $"""
            {ApprovalDelegationInsert}
            VALUES ('{d.Gave}', @tenant, '{r.Ana}', '{r.Bruno}', '2027-07-01', '2027-07-15', N'["PunchCorrection","Vacation"]', 1, 0, 'Active',
                    '2027-06-20T17:05:00.250', '{r.AnaUser}', NULL, NULL),
                   ('{d.Received}', @tenant, '{r.Manager}', '{r.Ana}', '2027-06-01', '2027-06-10', N'["Vacation"]', 0, 1, 'Ended',
                    '2027-05-25T09:00:00', '{r.Hr}', '2027-06-05T12:00:00.007', '{r.ManagerUser}'),
                   ('{d.Others}', @tenant, '{r.Bruno}', '{r.Carla}', '2027-08-01', '2027-08-05', N'["Overtime"]', 0, 0, 'Active',
                    '2027-07-20T10:00:00', '{r.BrunoUser}', NULL, NULL);
            {ApprovalEscalationInsert}
            VALUES ('{d.ToHr}', @tenant, '{r.Approved}', 1, NULL, NULL, '2027-05-05T15:00:00', NULL, 'System', NULL),
                   ('{d.ToManagerAbove}', @tenant, '{r.Pending}', 1, '{d.ManagerAbove}', NULL, '2027-05-08T15:00:00.125', NULL, 'System', NULL),
                   ('{d.ToUser}', @tenant, '{r.Pending}', 2, NULL, '{d.ManagerAboveUser}', '2027-05-09T15:00:00', NULL, 'System', NULL),
                   ('{d.BrunoEscalation}', @tenant, '{r.BrunoStep}', 1, '{d.ManagerAbove}', NULL, '2027-05-04T15:00:00', NULL, 'System', NULL);
            """);
        await ExecuteInAsync(database, TestDatabase.TenantB, $"""
            {ApprovalDelegationInsert}
            VALUES ('{d.DelegationInB}', @tenant, '{r.Ana}', '{r.Bruno}', '2027-09-01', '2027-09-05', N'["Vacation"]', 0, 0, 'Active',
                    '2027-08-20T10:00:00', '{r.AnaUser}', NULL, NULL);
            {ApprovalEscalationInsert}
            VALUES ('{d.EscalationInB}', @tenant, '{r.StepInB}', 1, NULL, NULL, '2027-05-04T19:30:00', NULL, 'System', NULL);
            """);
        return d;
    }

    /// <summary>The rows of <see cref="SeedDelegationsAsync"/>, and the manager above Ana's manager, who has no other row.</summary>
    private sealed class DelegationsWorld
    {
        public Guid ManagerAbove { get; } = Guid.CreateVersion7();

        public Guid ManagerAboveUser { get; } = Guid.CreateVersion7();

        public Guid Gave { get; } = Guid.CreateVersion7();

        public Guid Received { get; } = Guid.CreateVersion7();

        public Guid Others { get; } = Guid.CreateVersion7();

        public Guid DelegationInB { get; } = Guid.CreateVersion7();

        public Guid ToHr { get; } = Guid.CreateVersion7();

        public Guid ToManagerAbove { get; } = Guid.CreateVersion7();

        public Guid ToUser { get; } = Guid.CreateVersion7();

        public Guid BrunoEscalation { get; } = Guid.CreateVersion7();

        public Guid EscalationInB { get; } = Guid.CreateVersion7();
    }

    /// <summary>The people and the rows of <see cref="SeedRequestsAsync"/>.</summary>
    private sealed class RequestsWorld
    {
        public Guid Ana { get; } = Guid.CreateVersion7();

        public Guid AnaUser { get; } = Guid.CreateVersion7();

        public Guid Bruno { get; } = Guid.CreateVersion7();

        public Guid BrunoUser { get; } = Guid.CreateVersion7();

        public Guid Carla { get; } = Guid.CreateVersion7();

        public Guid Manager { get; } = Guid.CreateVersion7();

        public Guid ManagerUser { get; } = Guid.CreateVersion7();

        public Guid Hr { get; } = Guid.CreateVersion7();

        public Guid Rejected { get; } = Guid.CreateVersion7();

        public Guid RejectedCorrection { get; } = Guid.CreateVersion7();

        public Guid Approved { get; } = Guid.CreateVersion7();

        public Guid Pending { get; } = Guid.CreateVersion7();

        public Guid OnBehalf { get; } = Guid.CreateVersion7();

        public Guid BrunoStep { get; } = Guid.CreateVersion7();

        public Guid CarlaStep { get; } = Guid.CreateVersion7();

        public Guid StepInB { get; } = Guid.CreateVersion7();

        public Guid ManagerNote { get; } = Guid.CreateVersion7();

        public Guid HrNote { get; } = Guid.CreateVersion7();

        public Guid OtherNote { get; } = Guid.CreateVersion7();

        public Guid OwnNote { get; } = Guid.CreateVersion7();

        public Guid Suppressed { get; } = Guid.CreateVersion7();

        public Guid BrunoNote { get; } = Guid.CreateVersion7();

        public Guid CarlaNote { get; } = Guid.CreateVersion7();

        public Guid NoteInB { get; } = Guid.CreateVersion7();

        public byte[] Salt { get; } = [.. Enumerable.Repeat((byte)0x5e, 32)];

        public byte[] Commitment { get; } = [.. Enumerable.Repeat((byte)0x6f, 32)];
    }
}
