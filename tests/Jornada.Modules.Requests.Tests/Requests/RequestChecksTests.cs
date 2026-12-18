using Jornada.Modules.Requests.Domain.Requests;
using Jornada.Modules.Requests.Persistence;

namespace Jornada.Modules.Requests.Tests.Requests;

/// <summary>
/// The vocabularies and the rows the check constraints of <c>req.Request</c> and <c>req.RequestEvent</c> are written from (BLK-F2-004 part 4e-1); the
/// integration tests try them against SQL Server.
/// </summary>
public sealed class RequestChecksTests
{
    [Fact]
    public void Every_value_fits_its_column_and_the_origin_needs_more_than_the_16_characters_of_06()
    {
        RequestsVocabulary.RequestTypes.ShouldAllBe(static value => value.Length <= 32, "RequestType vc(32)");
        RequestsVocabulary.RequestStatuses.ShouldAllBe(static value => value.Length <= 24, "Status, FromStatus and ToStatus vc(24)");
        RequestsVocabulary.RequestEventTypes.ShouldAllBe(static value => value.Length <= 32, "EventType vc(32)");
        RequestsVocabulary.RequestActorKinds.ShouldAllBe(static value => value.Length <= 16, "ActorKind vc(16) of the block [E]");
        RequestsVocabulary.RequestOrigins.ShouldAllBe(static value => value.Length <= RequestsVocabulary.RequestOriginLength);
        RequestsVocabulary.RequestOrigins.Max(static value => value.Length)
            .ShouldBeGreaterThan(16, "SUPUESTO 57: NoticeClassification does not fit the vc(16) of 06");
        RequestsVocabulary.RequestActorKinds.ShouldBe([RequestsVocabulary.UserActor, RequestsVocabulary.SystemActor], "never a kiosk nor support (SUPUESTO 69)");
    }

    [Fact]
    public void The_events_are_the_submission_into_each_status_a_request_is_born_in_and_each_row_of_the_machine()
    {
        RequestChecks.EventRows.Where(static row => row.From is null).ShouldBe(
            [
                (RequestEventType.Submitted, null, RequestStatus.Pending),
                (RequestEventType.Submitted, null, RequestStatus.Approved),
                (RequestEventType.Submitted, null, RequestStatus.PendingValidation),
                (RequestEventType.Submitted, null, RequestStatus.Validated),
            ],
            ignoreOrder: true);
        RequestChecks.EventRows.Where(static row => row.From is not null)
            .ShouldBe(RequestMachine.Transitions.Select(static row => (row.Event, (RequestStatus?)row.From, row.To)).Distinct(), ignoreOrder: true);
        RequestChecks.EventRows.Select(static row => row.Event).Distinct().ShouldBe(Enum.GetValues<RequestEventType>(), ignoreOrder: true, "every event is written");
    }

    [Fact]
    public void D14_the_system_records_only_the_expiry_and_only_an_approver_decides_a_level_or_acts_by_delegation()
    {
        RequestChecks.SystemEvents.ShouldBe([RequestEventType.Expired]);
        RequestChecks.ApproverRows.ShouldBe(
            [
                (RequestEventType.LevelApproved, RequestStatus.Pending), (RequestEventType.Approved, RequestStatus.Pending),
                (RequestEventType.Rejected, RequestStatus.Pending), (RequestEventType.CounterProposed, RequestStatus.Pending),
                (RequestEventType.CancellationApproved, RequestStatus.CancellationRequested),
                (RequestEventType.CancellationRejected, RequestStatus.CancellationRequested),
            ],
            ignoreOrder: true);
        RequestChecks.ActorCheck.ShouldContain("[ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL AND [EventType] IN ('Expired')");
        RequestChecks.ActorCheck.ShouldContain("[ActorKind] = 'User' AND [ActorUserId] IS NOT NULL AND [EventType] NOT IN ('Expired')");
    }

    [Fact]
    public void RN_185_HR_rejects_a_medical_leave_with_the_event_of_an_approver_but_without_a_level_nor_a_delegation()
    {
        // The same event is an approver's from Pending and HR's from PendingValidation (MINOR of the review of #477): the checks go by the pair.
        RequestMachine.Transitions.Where(static row => row.Event == RequestEventType.Rejected).Select(static row => (row.From, row.Role))
            .ShouldBe([(RequestStatus.Pending, RequestRole.Approver), (RequestStatus.PendingValidation, RequestRole.Hr)], ignoreOrder: true);
        RequestChecks.EventRows.ShouldContain((RequestEventType.Rejected, RequestStatus.PendingValidation, RequestStatus.Rejected));
        RequestChecks.ApproverRows.ShouldNotContain((RequestEventType.Rejected, RequestStatus.PendingValidation));
        foreach (var check in new[] { RequestChecks.LevelCheck, RequestChecks.DelegatedFromCheck })
        {
            check.ShouldContain("([EventType] = 'Rejected' AND [FromStatus] IN ('Pending'))");
            check.ShouldContain("([EventType] = 'CancellationApproved' AND [FromStatus] IN ('CancellationRequested'))");
            check.ShouldNotContain("'PendingValidation')");
        }
    }
}
