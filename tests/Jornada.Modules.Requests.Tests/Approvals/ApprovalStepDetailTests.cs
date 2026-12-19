using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The detail of a step of approval (07 API-Approvals <c>GET /approvals/{stepId}</c>, UX-052; BLK-F2-004 part 4f-2): the item of the inbox for the step,
/// with its status, when it opened and how it stopped waiting (who and when, never the comment), and its <c>ETag</c> under <c>If-None-Match</c>.
/// </summary>
public sealed class ApprovalStepDetailTests
{
    private const string Card = """{"correctionId":"0198c0de-0000-7000-8000-000000000001","workdayDate":"2027-01-15","kind":"ChangeTime","proposed":{"punchType":null,"occurredAt":"2027-01-15T14:45:00.000Z","workdayDate":null},"proposedLocal":{"referenceTime":"2027-01-15T08:45:00.000-06:00","referenceTimeZone":"America/Mexico_City"},"reasonCode":"ForgotToPunch","isExtemporaneous":false}""";

    private static readonly string[] Actions = ["Approve", "ApproveWithChanges", "Reject"];
    private static readonly UserId Boss = User(2);
    private static readonly UserId Hr = User(9);
    private static readonly DateTime Opened = new(2027, 1, 16, 2, 0, 0, 12, DateTimeKind.Utc);
    private static readonly DateTime Due = new(2027, 1, 18, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Decided = new(2027, 1, 16, 16, 12, 0, 340, DateTimeKind.Utc);
    private static readonly DateTime Updated = new(2027, 1, 16, 18, 0, 0, 5, DateTimeKind.Utc);

    [Fact]
    public void RN_200_a_pending_step_reads_as_its_item_of_the_inbox_with_its_status_its_actions_and_no_resolution()
    {
        var step = Step();
        var item = ApprovalInboxHandler.Item(step, "Lupita García");

        var detail = GetApprovalStepHandler.Detail(step, "Lupita García", resolverName: null, Boss);

        Json(detail).ShouldBe(Json(new
        {
            stepId = step.Id,
            subjectType = "PunchCorrection",
            subjectId = step.SubjectId,
            level = 1,
            status = "Pending",
            employee = new { id = W.Value, displayName = "Lupita García", initials = "LG" },
            summary = JsonNode.Parse(Card),
            context = Array.Empty<object>(),
            openedAt = "2027-01-16T02:00:00.012Z",
            dueAt = "2027-01-18T02:00:00.000Z",
            escalated = false,
            delegatedFrom = (Guid?)null,
            allowedActions = Actions,
            batchApprovable = false,
            resolution = (object?)null,
            etag = "\"AAAAAAAAB9E\"",
        }));

        // Exactly the fields of the inbox for the same step: the card and the context are never read again nor rewritten (no free text, D50 as the card says).
        Json(detail.Summary).ShouldBe(Card);
        (detail.StepId, detail.SubjectType, detail.SubjectId, detail.Level, detail.Employee, detail.DueAt, detail.Escalated, detail.DelegatedFrom, detail.ETag)
            .ShouldBe((item.StepId, item.SubjectType, item.SubjectId, item.Level, item.Employee, item.DueAt, item.Escalated, item.DelegatedFrom, item.ETag));
        detail.AllowedActions.ShouldBe(item.AllowedActions);
        detail.Context.ShouldBe(item.Context);
        GetApprovalStepHandler.ResolvedBy(step).ShouldBeNull();
    }

    [Fact]
    public void RN_203_a_decided_step_says_who_decided_it_and_when_and_offers_nothing_more()
    {
        var approved = Step(RequestsVocabulary.Approved, decidedBy: Boss, payload: """{"proposed":{"occurredAt":"2027-01-15T14:50:00.000Z"}}""");
        GetApprovalStepHandler.ResolvedBy(approved).ShouldBe(Boss);
        var detail = GetApprovalStepHandler.Detail(approved, "Lupita García", "Roberto Ruiz", Hr);
        detail.Status.ShouldBe("Approved");
        detail.AllowedActions.ShouldBeEmpty();
        detail.BatchApprovable.ShouldBeFalse();
        detail.Resolution.ShouldBe(new ApprovalResolution("2027-01-16T16:12:00.340Z", "Roberto Ruiz", ByYou: false, WithChanges: true));
        GetApprovalStepHandler.Detail(approved, "Lupita García", "Roberto Ruiz", Boss).Resolution!.ByYou.ShouldBeTrue("the one who decided it reads it");

        // A rejection, or a step whose decider is no longer in the tenant: who is unknown, never someone else.
        var rejected = Step(RequestsVocabulary.Rejected, decidedBy: Hr, updatedBy: Boss);
        GetApprovalStepHandler.ResolvedBy(rejected).ShouldBe(Hr, "who decided it, not who touched the row last");
        GetApprovalStepHandler.Resolution(rejected, resolverName: null, Boss)
            .ShouldBe(new ApprovalResolution("2027-01-16T16:12:00.340Z", By: null, ByYou: false, WithChanges: false));
    }

    [Fact]
    public void D14_a_cancelled_or_superseded_step_was_decided_by_nobody_and_says_when_it_stopped_waiting_and_who_reassigned_it()
    {
        // The subject no longer waits (CancelApprovalV1): the system, at the change of the row.
        var cancelled = Step(RequestsVocabulary.Cancelled);
        GetApprovalStepHandler.ResolvedBy(cancelled).ShouldBeNull();
        GetApprovalStepHandler.Resolution(cancelled, resolverName: null, Hr)
            .ShouldBe(new ApprovalResolution("2027-01-16T18:00:00.005Z", By: null, ByYou: false, WithChanges: false));

        // Reassigned by HR (part 4d-2) or by a change of manager (part 4d-1, the system): who asked for it, never a decision.
        var reassigned = Step(RequestsVocabulary.Superseded, updatedBy: Hr);
        GetApprovalStepHandler.ResolvedBy(reassigned).ShouldBe(Hr);
        var detail = GetApprovalStepHandler.Detail(reassigned, "Lupita García", "Ana Torres", Hr);
        (detail.Status, detail.AllowedActions.Count, detail.BatchApprovable).ShouldBe(("Superseded", 0, false));
        detail.Resolution.ShouldBe(new ApprovalResolution("2027-01-16T18:00:00.005Z", "Ana Torres", ByYou: true, WithChanges: false));
        GetApprovalStepHandler.ResolvedBy(Step(RequestsVocabulary.Superseded)).ShouldBeNull("a change of manager names nobody");

        // A row that does not keep when it changed says so instead of another instant.
        var old = Step(RequestsVocabulary.Cancelled);
        old.UpdatedAtUtc = null;
        GetApprovalStepHandler.Resolution(old, resolverName: null, Hr)!.At.ShouldBeNull();
    }

    [Fact]
    public void The_etag_of_a_step_or_a_page_answers_If_None_Match_with_the_weak_comparison()
    {
        const string Strong = "\"AAAAAAAAB9E\"";
        ApprovalEndpoints.Matches(Strong, Strong).ShouldBeTrue();
        ApprovalEndpoints.Matches("W/" + Strong, Strong).ShouldBeTrue("If-None-Match compares weakly (RFC 9110 §13.1.2)");
        ApprovalEndpoints.Matches("\"otra\", " + Strong, Strong).ShouldBeTrue("a list");
        ApprovalEndpoints.Matches("*", Strong).ShouldBeTrue();
        ApprovalEndpoints.Matches("\"AAAAAAAAB9F\"", Strong).ShouldBeFalse();
        ApprovalEndpoints.Matches(" ", Strong).ShouldBeFalse();
        ApprovalEndpoints.Matches(null, Strong).ShouldBeFalse();

        // The weak tag of a page of the inbox, as before.
        ApprovalEndpoints.Matches("\"pagina\"", "W/\"pagina\"").ShouldBeTrue();
        ApprovalEndpoints.Matches("W/\"pagina\"", "W/\"pagina\"").ShouldBeTrue();
        ApprovalEndpoints.Matches("W/\"otra\"", "W/\"pagina\"").ShouldBeFalse();
    }

    private static ApprovalStep Step(string status = RequestsVocabulary.Pending, UserId? decidedBy = null, UserId? updatedBy = null, string? payload = null)
    {
        var decided = status is RequestsVocabulary.Approved or RequestsVocabulary.Rejected;
        return new ApprovalStep
        {
            Id = new Guid("0198c0de-0000-7000-8000-0000000000aa"),
            SubjectModule = "TimeTracking",
            SubjectType = "PunchCorrection",
            SubjectId = new Guid("0198c0de-0000-7000-8000-000000000001"),
            SubjectEmployeeId = W,
            RequesterUserId = User(1),
            Level = 1,
            AssigneeKind = RequestsVocabulary.DirectManager,
            AssigneeEmployeeId = M,
            Status = status,
            DueAtUtc = Due,
            DecidedByUserId = decided ? decidedBy : null,
            DecidedAtUtc = decided ? Decided : null,
            DecisionPayloadJson = payload,
            SummaryJson = Card,
            CreatedAtUtc = Opened,
            UpdatedAtUtc = status == RequestsVocabulary.Pending ? null : Updated,
            UpdatedByUserId = updatedBy,
            RowVersion = [0, 0, 0, 0, 0, 0, 7, 209],
        };
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
}
