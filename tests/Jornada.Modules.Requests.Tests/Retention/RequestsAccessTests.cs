using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.Requests.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>req</c> (BLK-F1-033 part 33i-1e-2b; 08 §4.10, "Solicitudes"): the exact fields of a step and of
/// a note, in order, which are every column of the row but the excluded ones plus their marks (the reflection of the entity says so), with what is someone
/// else's withheld and said: who asked when it was not the titular, who decides and who decided a step, its card and its changes, the text of a note that
/// neither the titular wrote nor answers their request, and never the tenant, the worker, a salt or who wrote, created or changed a row.
/// </summary>
public sealed class RequestsAccessTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000a033"));

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));

    private static readonly UserId AnaUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a2"));

    private static readonly EmployeeId Manager = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000b1"));

    private static readonly UserId ManagerUser = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000b2"));

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));

    private static readonly EmployeeId Delegator = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000d1"));

    private static readonly byte[] Salt = [.. Enumerable.Repeat((byte)0x5e, 32)];

    private static readonly byte[] Commitment = [.. Enumerable.Repeat((byte)0x6f, 32)];

    // Of a step: its id (the id of the record), the tenant, the worker (the package names them), who decides, who decided, the card and the changes (each
    // said by its mark), who created and changed it, and its version.
    private static readonly string[] StepExcluded =
    [
        nameof(ApprovalStep.Id), nameof(ApprovalStep.TenantId), nameof(ApprovalStep.SubjectEmployeeId), nameof(ApprovalStep.AssigneeEmployeeId),
        nameof(ApprovalStep.AssigneeUserId), nameof(ApprovalStep.DelegatedFromEmployeeId), nameof(ApprovalStep.DecidedByUserId),
        nameof(ApprovalStep.DecisionPayloadJson), nameof(ApprovalStep.SummaryJson), nameof(ApprovalStep.CreatedByUserId), nameof(ApprovalStep.UpdatedByUserId),
        nameof(ApprovalStep.RowVersion),
    ];

    private static readonly string[] StepMarks = ["requesterWithheld", "assigneeWithheld", "decidedByWithheld", "changesWithheld", "summaryWithheld"];

    // Of a note: its id, the tenant, the worker, its salt and who wrote it.
    private static readonly string[] NoteExcluded =
    [
        nameof(RequestNote.Id), nameof(RequestNote.TenantId), nameof(RequestNote.EmployeeId), nameof(RequestNote.Salt), nameof(RequestNote.AuthorUserId),
    ];

    [Fact]
    public void PRV_018_a_step_the_titular_asked_for_delivers_its_columns_with_the_requester_and_withholds_who_decides_and_decided_its_card_and_its_changes()
    {
        var step = Rejected();

        var record = RequestsAccess.Record(step, requestedByTitular: true);

        record.Id.ShouldBe(step.Id.ToString("D"));
        Names(record).ShouldBe(
        [
            "subjectModule", "subjectType", "subjectId", "requesterUserId", "requesterWithheld", "level", "assigneeKind", "assigneeWithheld", "status", "dueAt",
            "escalationLevel", "decidedAt", "decidedByWithheld", "changesWithheld", "summaryWithheld", "noteId", "flowInstanceId", "routeRevision", "createdAt",
            "updatedAt",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(ApprovalStep).GetProperties().Length - StepExcluded.Length + StepMarks.Length,
            "every column of the step but the excluded ones, plus the marks of what is withheld");
        foreach (var excluded in StepExcluded)
        {
            typeof(ApprovalStep).GetProperty(excluded).ShouldNotBeNull(excluded);
        }

        (Text(record, "subjectModule"), Text(record, "subjectType"), Text(record, "subjectId")).ShouldBe(("TimeTracking", "PunchCorrection", step.SubjectId.ToString("D")));
        (Text(record, "requesterUserId"), Flag(record, "requesterWithheld")).ShouldBe((AnaUser.Value.ToString("D"), false), "she asked for it");
        (Number(record, "level"), Text(record, "assigneeKind"), Flag(record, "assigneeWithheld")).ShouldBe((1L, "DirectManager", true), "her manager, by his record");
        (Text(record, "status"), Text(record, "dueAt"), Number(record, "escalationLevel")).ShouldBe(("Rejected", "2027-05-05T15:00:00.000Z", 0L));
        (Text(record, "decidedAt"), Flag(record, "decidedByWithheld")).ShouldBe(("2027-05-04T16:30:00.123Z", true), "the result and its date, never who decided");
        (Flag(record, "changesWithheld"), Flag(record, "summaryWithheld")).ShouldBe((false, true), "a rejection has no changes; the card is in the subject");
        (Text(record, "noteId"), Text(record, "createdAt"), Text(record, "updatedAt")).ShouldBe(
            (step.NoteId!.Value.ToString("D"), "2027-05-03T15:00:00.250Z", "2027-05-04T16:30:00.123Z"));
        Never(record, Tenant.Value, Ana.Value, Manager.Value, ManagerUser.Value, Hr.Value, Delegator.Value);
        Values(record).ShouldNotContain(value => value.Contains("ForgotToPunch", StringComparison.Ordinal) || value.Contains("workdayDate", StringComparison.Ordinal));
    }

    [Fact]
    public void PRV_018_a_step_someone_else_asked_for_withholds_the_requester_and_each_mark_is_true_only_when_there_was_something_to_withhold()
    {
        // Asked for by HR, assigned to a delegate of a manager by user, approved with changes.
        var delegated = Rejected();
        delegated.RequesterUserId = Hr;
        delegated.AssigneeKind = RequestsVocabulary.SpecificUser;
        delegated.AssigneeEmployeeId = null;
        delegated.AssigneeUserId = ManagerUser;
        delegated.DelegatedFromEmployeeId = Delegator;
        delegated.Status = RequestsVocabulary.Approved;
        delegated.DecisionPayloadJson = """{"proposed":{"occurredAt":"2027-05-04T13:58:00.000Z"}}""";
        var record = RequestsAccess.Record(delegated, requestedByTitular: false);
        (Text(record, "requesterUserId"), Flag(record, "requesterWithheld")).ShouldBe((null, true));
        (Text(record, "assigneeKind"), Flag(record, "assigneeWithheld"), Flag(record, "changesWithheld")).ShouldBe(("SpecificUser", true, true));
        Never(record, Hr.Value, ManagerUser.Value, Delegator.Value);

        // Pending, of HR of the scope, with no card yet: nothing to withhold but the requester it never was.
        var pending = Rejected();
        pending.AssigneeKind = RequestsVocabulary.HrOfScope;
        pending.AssigneeEmployeeId = null;
        pending.Status = RequestsVocabulary.Pending;
        pending.DecidedByUserId = null;
        pending.DecidedAtUtc = null;
        pending.NoteId = null;
        pending.SummaryJson = string.Empty;
        pending.UpdatedAtUtc = null;
        pending.UpdatedByUserId = null;
        var open = RequestsAccess.Record(pending, requestedByTitular: true);
        (Flag(open, "assigneeWithheld"), Flag(open, "decidedByWithheld"), Flag(open, "changesWithheld"), Flag(open, "summaryWithheld"))
            .ShouldBe((false, false, false, false));
        (Text(open, "decidedAt"), Text(open, "noteId"), Text(open, "updatedAt")).ShouldBe((null, null, null));

        // A notice without escalation (NoticeOnly) is never due: its dueAt is null, never a date that was made up (BLK-F2-004 part 4h-2b-2).
        pending.DueAtUtc = null;
        Text(RequestsAccess.Record(pending, requestedByTitular: true), "dueAt").ShouldBeNull();
    }

    [Theory]
    [InlineData(true, false, RequestsVocabulary.DecisionComment, true)]
    [InlineData(false, true, RequestsVocabulary.DecisionComment, true)]
    [InlineData(true, true, RequestsVocabulary.DecisionComment, true)]
    [InlineData(false, false, RequestsVocabulary.DecisionComment, false)]
    [InlineData(true, false, "FutureKind", true)]
    [InlineData(false, true, "FutureKind", false)]
    public void PRV_018_the_text_of_a_note_is_delivered_when_the_titular_wrote_it_or_it_answers_their_request_and_withheld_otherwise(
        bool writtenByTitular, bool answersTitular, string kind, bool delivered)
    {
        // RN-187, RF-INC-006 and 09 F-11: the comment of the decision answers who asked; any other kind of someone else is withheld until it is decided.
        var note = Comment();
        note.Kind = kind;

        var record = RequestsAccess.Record(note, writtenByTitular, answersTitular);

        record.Id.ShouldBe(note.Id.ToString("D"));
        Names(record).ShouldBe(["kind", "subjectId", "commitment", "text", "textWithheld", "createdAt", "retainUntil", "suppressedAt"]);
        record.Fields.Count.ShouldBe(typeof(RequestNote).GetProperties().Length - NoteExcluded.Length + 1, "every column but the excluded ones, plus textWithheld");
        foreach (var excluded in NoteExcluded)
        {
            typeof(RequestNote).GetProperty(excluded).ShouldNotBeNull(excluded);
        }

        Text(record, "text").ShouldBe(delivered ? "Falta el comprobante de la visita" : null);
        Flag(record, "textWithheld").ShouldBe(!delivered);
        (Text(record, "kind"), Text(record, "subjectId"), Text(record, "commitment")).ShouldBe((kind, note.SubjectId.ToString("D"), Convert.ToHexStringLower(Commitment)));
        (Text(record, "createdAt"), Text(record, "retainUntil"), Text(record, "suppressedAt")).ShouldBe(("2027-05-04T16:30:00.123Z", null, null));
        Never(record, Tenant.Value, Ana.Value, ManagerUser.Value);
        Values(record).ShouldNotContain(Convert.ToHexStringLower(Salt), "the salt is the secret of the commitment");
    }

    [Fact]
    public void PRV_018_a_suppressed_note_has_no_text_to_deliver_nor_to_withhold_and_keeps_its_commitment()
    {
        var note = Comment();
        (note.Text, note.Salt, note.RetainUntilUtc, note.SuppressedAtUtc) = (null, null, new DateTime(2027, 6, 1, 9, 0, 0, DateTimeKind.Utc), new DateTime(2027, 6, 1, 9, 0, 0, DateTimeKind.Utc));

        foreach (var (written, answers) in new[] { (true, true), (false, false) })
        {
            var record = RequestsAccess.Record(note, written, answers);
            (Text(record, "text"), Flag(record, "textWithheld"), Text(record, "commitment")).ShouldBe((null, false, Convert.ToHexStringLower(Commitment)));
            (Text(record, "retainUntil"), Text(record, "suppressedAt")).ShouldBe(("2027-06-01T09:00:00.000Z", "2027-06-01T09:00:00.000Z"));
        }
    }

    // A step of Ana's correction, asked for by her, rejected by her manager with his comment.
    private static ApprovalStep Rejected() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-000000000e01"),
        TenantId = Tenant,
        SubjectModule = "TimeTracking",
        SubjectType = "PunchCorrection",
        SubjectId = Guid.Parse("0199c000-0000-7000-8000-000000000e02"),
        SubjectEmployeeId = Ana,
        RequesterUserId = AnaUser,
        Level = 1,
        AssigneeKind = RequestsVocabulary.DirectManager,
        AssigneeEmployeeId = Manager,
        Status = RequestsVocabulary.Rejected,
        DueAtUtc = new DateTime(2027, 5, 5, 15, 0, 0, DateTimeKind.Utc),
        EscalationLevel = 0,
        DecidedByUserId = ManagerUser,
        DecidedAtUtc = new DateTime(2027, 5, 4, 16, 30, 0, 123, DateTimeKind.Utc),
        NoteId = Guid.Parse("0199c000-0000-7000-8000-000000000e03"),
        SummaryJson = """{"workdayDate":"2027-05-03","proposed":{"occurredAt":"2027-05-03T14:07:00Z"},"reasonCode":"ForgotToPunch"}""",
        CreatedAtUtc = new DateTime(2027, 5, 3, 15, 0, 0, 250, DateTimeKind.Utc),
        CreatedByUserId = Hr,
        UpdatedAtUtc = new DateTime(2027, 5, 4, 16, 30, 0, 123, DateTimeKind.Utc),
        UpdatedByUserId = ManagerUser,
        RowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xd1],
    };

    // The comment of the manager on that step.
    private static RequestNote Comment() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-000000000e03"),
        TenantId = Tenant,
        EmployeeId = Ana,
        Kind = RequestsVocabulary.DecisionComment,
        SubjectId = Guid.Parse("0199c000-0000-7000-8000-000000000e01"),
        Text = "Falta el comprobante de la visita",
        Salt = Salt,
        Commitment = Commitment,
        AuthorUserId = ManagerUser,
        CreatedAtUtc = new DateTime(2027, 5, 4, 16, 30, 0, 123, DateTimeKind.Utc),
    };

    // None of the ids appears in any value of the record.
    private static void Never(PersonalDataRecord record, params Guid[] ids)
    {
        foreach (var id in ids)
        {
            Values(record).ShouldNotContain(id.ToString("D"));
        }
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static long? Number(PersonalDataRecord record, string field) => (long?)record.Fields[field].Written;

    private static bool? Flag(PersonalDataRecord record, string field) => (bool?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, CultureInfo.InvariantCulture) ?? string.Empty)];
}
