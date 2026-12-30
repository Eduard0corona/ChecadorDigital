using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Domain.Requests;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// The values the columns of text of <c>req</c> admit (06 §3.8), from the enumerations of the port where there is one, so the checks of the table and the
/// code never drift apart.
/// </summary>
internal static class RequestsVocabulary
{
    /// <summary><c>SubjectModule</c> vc(16): the modules that ask for approvals (<see cref="ApprovalSubjectModule"/>).</summary>
    public static IReadOnlyList<string> SubjectModules { get; } = Enum.GetNames<ApprovalSubjectModule>();

    /// <summary><c>SubjectType</c> vc(32): the types of subject (<see cref="ApprovalSubjectType"/>).</summary>
    public static IReadOnlyList<string> SubjectTypes { get; } = Enum.GetNames<ApprovalSubjectType>();

    /// <summary>The current direct manager of the worker decides (RN-200).</summary>
    public const string DirectManager = "DirectManager";

    /// <summary>The manager of the direct manager decides (A-1: the level above; BLK-F2-004).</summary>
    public const string ManagerOfManager = "ManagerOfManager";

    /// <summary>HR of the scope of the worker decides (A-2, A-4).</summary>
    public const string HrOfScope = "HrOfScope";

    /// <summary>One user decides (a route that names them, BLK-F2-004).</summary>
    public const string SpecificUser = "SpecificUser";

    /// <summary><c>AssigneeKind</c> vc(24).</summary>
    public static IReadOnlyList<string> AssigneeKinds { get; } = [DirectManager, ManagerOfManager, HrOfScope, SpecificUser];

    /// <summary>A step waiting for its decision.</summary>
    public const string Pending = "Pending";

    /// <summary>A step approved, with or without changes.</summary>
    public const string Approved = "Approved";

    /// <summary>A step rejected.</summary>
    public const string Rejected = "Rejected";

    /// <summary>A step whose subject no longer waits for it (<c>CancelApprovalV1</c>; BLK-F1-019 part 19h-2): nobody decided it.</summary>
    public const string Cancelled = "Cancelled";

    /// <summary>
    /// A step replaced by another one of the same level for another approver (RN-205: a change of manager; BLK-F2-004 part 4d): nobody decided it, and
    /// the new step keeps its date of escalation and its level of escalation.
    /// </summary>
    public const string Superseded = "Superseded";

    /// <summary><c>Status</c> vc(16): also <c>Skipped</c> (BLK-F2-004).</summary>
    public static IReadOnlyList<string> StepStatuses { get; } = [Pending, Approved, Rejected, "Skipped", Cancelled, Superseded];

    /// <summary>The comment of a decision about a step (07 API-Approvals: <c>comment</c> of <c>approve</c>, mandatory in <c>reject</c>), through <c>ApprovalStep.NoteId</c>.</summary>
    public const string DecisionComment = "DecisionComment";

    /// <summary>The kinds of <c>req.RequestNote</c> (06 ENT-RequestNote, "como <c>time.PunchNote</c>"): today the comment of a decision (BLK-F1-019 part 19h-3).</summary>
    public static IReadOnlyList<string> NoteKinds { get; } = [DecisionComment];

    /// <summary>The longest text a note keeps (06: nvc(1000), as <c>time.PunchNote</c>).</summary>
    public const int NoteMaxLength = 1000;

    /// <summary>
    /// A delegation that covers the days between its dates (RN-202): in force, or scheduled when its first day has not come (UX-094, "activas y
    /// programadas"), which the dates say, not the status (BLK-F2-004 part 4b).
    /// </summary>
    public const string DelegationActive = "Active";

    /// <summary>A delegation ended before its last day (07 <c>POST /approval-delegations/{id}/end</c>, part 4c): it covers no day any more.</summary>
    public const string DelegationEnded = "Ended";

    /// <summary>
    /// <c>Status</c> of <c>req.ApprovalDelegation</c> vc(16). SUPUESTO (part 4b): 06 names the column without its values; these two are the ones the
    /// core of part 4a reads (<c>ApprovalDelegation.Ended</c>).
    /// </summary>
    public static IReadOnlyList<string> DelegationStatuses { get; } = [DelegationActive, DelegationEnded];

    /// <summary>
    /// The actor of an escalation (block <c>[E]</c> of 06 §1.4, <c>ActorKind</c> vc(16)): always the system, when the time to decide ran out (RN-203).
    /// A person never escalates a step; HR reassigns it (A-4, RN-205), which is another act.
    /// </summary>
    public const string SystemActor = "System";

    /// <summary>A person who acts with their user (block <c>[E]</c> of 06 §1.4).</summary>
    public const string UserActor = "User";

    /// <summary>06 ENT-Request <c>RequestType</c> vc(32) (<see cref="RequestType"/>).</summary>
    public static IReadOnlyList<string> RequestTypes { get; } = Enum.GetNames<RequestType>();

    /// <summary>
    /// 06 ENT-Request <c>Origin</c> (<see cref="RequestOrigin"/>). SUPUESTO 57 of the note: vc(24), not the vc(16) of 06, which does not hold
    /// <c>NoticeClassification</c> (20 characters).
    /// </summary>
    public static IReadOnlyList<string> RequestOrigins { get; } = Enum.GetNames<RequestOrigin>();

    /// <summary>06 ENT-Request <c>Status</c> vc(24) (<see cref="RequestStatus"/>), also the <c>FromStatus</c> and <c>ToStatus</c> of its events.</summary>
    public static IReadOnlyList<string> RequestStatuses { get; } = Enum.GetNames<RequestStatus>();

    /// <summary>06 ENT-RequestEvent <c>EventType</c> vc(32) (<see cref="RequestEventType"/>).</summary>
    public static IReadOnlyList<string> RequestEventTypes { get; } = Enum.GetNames<RequestEventType>();

    /// <summary>
    /// The kinds of actor of a request event (block <c>[E]</c>): a person or the system. Never a kiosk, and never support, whose access to API-Requests
    /// is read only (07 §2.3, SUP R).
    /// </summary>
    public static IReadOnlyList<string> RequestActorKinds { get; } = [UserActor, SystemActor];

    /// <summary>06 ENT-Request <c>Origin</c>: 24, the length SUPUESTO 57 gives it.</summary>
    public const int RequestOriginLength = 24;

    /// <summary>06 ENT-Request <c>ReasonCode</c> vc(48).</summary>
    public const int ReasonCodeLength = 48;

    /// <summary>06 ENT-ApprovalRoute <c>SubjectKind</c> vc(32) (<see cref="RouteSubjectKind"/>; BLK-F2-004 part 4h-1).</summary>
    public static IReadOnlyList<string> RouteSubjectKinds { get; } = Enum.GetNames<RouteSubjectKind>();

    /// <summary>06 ENT-ApprovalRoute <c>ScopeType</c> vc(16) (<see cref="RouteScopeType"/>).</summary>
    public static IReadOnlyList<string> RouteScopeTypes { get; } = Enum.GetNames<RouteScopeType>();

    /// <summary>The revision 0 of an instance opened with a route (06 ENT-ApprovalRouteSnapshot <c>Cause</c>; BLK-F2-004 part 4i-1).</summary>
    public const string SnapshotOpened = "Opened";

    /// <summary>The revision 0 of a flow of 19h in course when 4i is deployed, without a route.</summary>
    public const string SnapshotBackfilled = "Backfilled";

    /// <summary>A resolution again of RN-205, with its message and its effective date.</summary>
    public const string SnapshotManagerChanged = "ManagerChanged";

    /// <summary>A revision the backfill of 4i rebuilds for a reassignment made by an instance of 19h.</summary>
    public const string SnapshotBackfilledReassignment = "BackfilledReassignment";

    /// <summary>06 ENT-ApprovalRouteSnapshot <c>Cause</c> vc(24): the four values of 06, although part 4i-1 writes only <see cref="SnapshotOpened"/>.</summary>
    public static IReadOnlyList<string> SnapshotCauses { get; } = [SnapshotOpened, SnapshotBackfilled, SnapshotManagerChanged, SnapshotBackfilledReassignment];
}
