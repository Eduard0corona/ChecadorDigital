namespace Jornada.Modules.Requests.Domain.Requests;

/// <summary>The type of a request (06 ENT-Request <c>RequestType</c>): one per subtype of the base, which BLK-F2-005 and the next blocks add.</summary>
internal enum RequestType
{
    /// <summary>Permission to arrive late (RN-182).</summary>
    LateArrivalPermission,

    /// <summary>Permission to leave early (RN-183).</summary>
    EarlyDeparture,

    /// <summary>Permission by hours (RN-183).</summary>
    HourlyLeave,

    /// <summary>Vacation (RN-184).</summary>
    Vacation,

    /// <summary>Leave with or without pay, legal licenses and disciplinary suspension (RN-185: the cycle of RN-184 without a counter-proposal).</summary>
    Leave,

    /// <summary>A medical leave HR validates (RN-122, RN-185).</summary>
    MedicalLeave,

    /// <summary>Overtime asked for or assigned before (RN-186).</summary>
    Overtime,
}

/// <summary>
/// The status of a request (06 ENT-Request <c>Status</c>, glossary <c>RequestStatus</c>): the five of 03 §10 and the ones its machines add
/// (<i>nuevo</i>). The names are the values of the column.
/// </summary>
internal enum RequestStatus
{
    /// <summary>Waiting for the decision of the level of its route that is open.</summary>
    Pending,

    /// <summary>Approved by the last level, or born approved (RN-111, RN-186).</summary>
    Approved,

    /// <summary>Rejected by an approver, by the worker after a counter-proposal or by HR in the validation of a medical leave.</summary>
    Rejected,

    /// <summary>Cancelled by the worker or by HR, or revoked by HR (RN-182).</summary>
    Cancelled,

    /// <summary>Its time came and nobody decided it (RN-182..186): nobody approved it, and it is not a rejection either (D14).</summary>
    Expired,

    /// <summary>The approver proposed other dates for a vacation; the worker accepts or rejects them (RN-184).</summary>
    CounterProposed,

    /// <summary>The worker asked to cancel an approved vacation or leave too close to its start (RN-108); the approver decides it.</summary>
    CancellationRequested,

    /// <summary>A medical leave the worker sent with the photo of the certificate, until HR validates it (RN-122).</summary>
    PendingValidation,

    /// <summary>A medical leave HR captured or validated (RN-122).</summary>
    Validated,

    /// <summary>A validated medical leave replaced by a corrected certificate, with its history (RN-185).</summary>
    Superseded,
}

/// <summary>Where a request came from (06 ENT-Request <c>Origin</c>). Which origins each type admits is for its subtype (BLK-F2-005 and next).</summary>
internal enum RequestOrigin
{
    /// <summary>The worker asked for it.</summary>
    Employee,

    /// <summary>A manager asked for it or assigned it (RN-186).</summary>
    Manager,

    /// <summary>HR filed it on behalf of the worker (07: "o RH en su nombre").</summary>
    Hr,

    /// <summary>A collective vacation of HR (RN-111).</summary>
    Collective,

    /// <summary>The classification of a notice of absence (RN-125).</summary>
    NoticeClassification,
}

/// <summary>What is done to a request (the events of 03 §10 after its submission).</summary>
internal enum RequestAct
{
    /// <summary>An approver approves the level that is open: the next level opens, or the last one approves the request (RN-204).</summary>
    Approve,

    /// <summary>An approver rejects it (with a mandatory comment), or HR rejects a medical leave in its validation.</summary>
    Reject,

    /// <summary>The worker or HR cancels it while pending; the worker cancels an approved one before it starts (RN-182, RN-108).</summary>
    Cancel,

    /// <summary>Its time comes without a decision: only the system does it, and it never approves nor rejects (D14).</summary>
    Expire,

    /// <summary>The approver proposes other dates for a vacation (RN-184).</summary>
    CounterPropose,

    /// <summary>The worker accepts the dates of the counter-proposal (RN-184).</summary>
    AcceptCounterProposal,

    /// <summary>The worker rejects them (RN-184).</summary>
    RejectCounterProposal,

    /// <summary>The approver approves the cancellation the worker asked for (RN-108).</summary>
    ApproveCancellation,

    /// <summary>The approver rejects it, so the request stays approved (RN-108).</summary>
    RejectCancellation,

    /// <summary>HR revokes an approved permission with a reason (RN-182, 07 <c>/revoke</c>).</summary>
    Revoke,

    /// <summary>HR validates a medical leave (RN-122, RN-185).</summary>
    Validate,

    /// <summary>HR replaces a validated medical leave with a corrected certificate (RN-185).</summary>
    Supersede,
}

/// <summary>
/// The type of an event of <c>req.RequestEvent</c> (06 ENT-RequestEvent <c>EventType</c>): its submission and one per row of <see cref="RequestMachine"/>.
/// The names are the values of the column.
/// </summary>
internal enum RequestEventType
{
    /// <summary>The request was born, in the status its type and origin give it.</summary>
    Submitted,

    /// <summary>A level that is not the last one was approved: the request stays pending at the next level.</summary>
    LevelApproved,

    /// <summary>The last level approved it.</summary>
    Approved,

    /// <summary>An approver or HR rejected it.</summary>
    Rejected,

    /// <summary>The worker or HR cancelled it.</summary>
    Cancelled,

    /// <summary>It expired without a decision.</summary>
    Expired,

    /// <summary>The approver proposed other dates.</summary>
    CounterProposed,

    /// <summary>The worker accepted the counter-proposal.</summary>
    CounterProposalAccepted,

    /// <summary>The worker rejected the counter-proposal.</summary>
    CounterProposalRejected,

    /// <summary>The worker asked to cancel it once approved.</summary>
    CancellationRequested,

    /// <summary>The approver approved the cancellation.</summary>
    CancellationApproved,

    /// <summary>The approver rejected the cancellation.</summary>
    CancellationRejected,

    /// <summary>HR revoked the approved permission.</summary>
    Revoked,

    /// <summary>HR validated the medical leave.</summary>
    Validated,

    /// <summary>HR replaced the medical leave.</summary>
    Superseded,
}

/// <summary>The part a row of the machine asks for, relative to the request.</summary>
internal enum RequestRole
{
    /// <summary>The worker the request is for (06 <c>EmployeeId</c>, the beneficiary).</summary>
    Worker,

    /// <summary>
    /// Whoever may decide the open step of its route: its assignee, a delegate in force, the destination of an escalation or HR of the scope (A-4), as
    /// <c>Domain.Approvals.ApprovalAuthority</c> says.
    /// </summary>
    Approver,

    /// <summary>HR whose scope reaches the worker (or the administrator of the tenant).</summary>
    Hr,

    /// <summary>The system, when a time runs out.</summary>
    System,
}

/// <summary>Every part someone plays towards one request (a person may be HR and the worker at once).</summary>
[Flags]
internal enum RequestParts
{
    /// <summary>No part: nothing of the machine is theirs.</summary>
    None = 0,

    /// <summary>They are the worker the request is for.</summary>
    Worker = 1,

    /// <summary>They filed it (06 <c>RequesterUserId</c>), which matters when it is not the worker (RN-201: the approver is not the requester).</summary>
    Requester = 2,

    /// <summary>They may decide its open step (<see cref="RequestRole.Approver"/>).</summary>
    Approver = 4,

    /// <summary>HR of its scope.</summary>
    Hr = 8,

    /// <summary>The system.</summary>
    System = 16,
}

/// <summary>The condition a row needs besides its status, act and part, from <see cref="RequestFacts"/>.</summary>
internal enum RequestGuard
{
    /// <summary>No condition.</summary>
    None,

    /// <summary>The level that is open is not the last one of the route.</summary>
    NotLastLevel,

    /// <summary>The level that is open is the last one.</summary>
    LastLevel,

    /// <summary>What it asks for has not started (the authorized time of a permission, RN-182).</summary>
    NotStarted,

    /// <summary>It has not started and it is far enough from its start to cancel without approval (RN-108).</summary>
    NotStartedWithoutApproval,

    /// <summary>It has not started but it is too close to its start: the cancellation needs approval (RN-108).</summary>
    NotStartedWithApproval,
}

/// <summary>
/// What the caller knows of the request when something is done to it, which the machine needs and never computes: the route, the data of the subtype and
/// the parameters of the policy come from outside.
/// </summary>
/// <param name="IsLastLevel">The level that is open is the last one of its frozen route (RN-204).</param>
/// <param name="HasStarted">What it asks for already started: the authorized time of a permission or the first day of an absence (RN-182, RN-108).</param>
/// <param name="CancelsWithoutApproval">
/// The worker cancels it without approval (RN-108: <c>inicio − ahora ≥ P.Vacation.auto_cancel_min_days_before</c>, read by the subtype from its policy).
/// </param>
internal readonly record struct RequestFacts(bool IsLastLevel = false, bool HasStarted = false, bool CancelsWithoutApproval = false);

/// <summary>One row of the machine: from a status, an act of a part, under a guard, records an event and leaves another status, for some types.</summary>
/// <param name="From">The status in force.</param>
/// <param name="Act">What is done.</param>
/// <param name="Role">The part that may do it.</param>
/// <param name="Guard">What else it needs.</param>
/// <param name="Event">The event it records in <c>req.RequestEvent</c>.</param>
/// <param name="To">The status it leaves.</param>
/// <param name="Types">The types of request it is for.</param>
internal sealed record RequestTransition(
    RequestStatus From, RequestAct Act, RequestRole Role, RequestGuard Guard, RequestEventType Event, RequestStatus To, IReadOnlySet<RequestType> Types);

/// <summary>Why the machine refuses an act, or <see cref="None"/>.</summary>
internal enum RequestRefusal
{
    /// <summary>It is admitted.</summary>
    None,

    /// <summary>07 §1.3 409 <c>InvalidStateTransition</c>: the type never admits the act, or the status or the facts do not.</summary>
    InvalidStateTransition,

    /// <summary>07 §1.3 409 <c>RequestAlreadyResolved</c>: the request was already resolved (the first resolution wins).</summary>
    RequestAlreadyResolved,

    /// <summary>07 §1.3 403 <c>Forbidden</c>: the act exists, but not for any part the person plays.</summary>
    Forbidden,

    /// <summary>07 §1.3 403 <c>ConflictOfInterest</c>: a decision about one's own request, or an approval of what one filed (RN-201).</summary>
    ConflictOfInterest,
}

/// <summary>
/// The common machine of the requests over the statuses of 06 ENT-Request (03 §10: RN-182 to RN-186 and RN-108; RF-INC-012), pure: the type, the status,
/// what is done, the parts of whoever does it and the facts come from the caller, and nothing is read or written. Each act is an append-only
/// <c>req.RequestEvent</c>; the request keeps only its projection (BLK-F2-004 part 4e-1).
/// </summary>
/// <remarks>
/// <para>
/// No acceptance by silence (D14): the system has one row, the expiry of a pending request (and of a counter-proposal, <c>SUPUESTO</c> 59), and it never
/// approves, rejects, validates nor resolves a cancellation. Every approval is an act of an approver, or of the worker who accepts a counter-proposal.
/// </para>
/// <para>
/// Who: an approver decides the open level, a counter-proposal and a cancellation asked for (RN-184, RN-108); the worker cancels and answers a
/// counter-proposal; HR cancels a pending request (07 <c>/cancel</c>: "EMP, HR"), revokes an approved permission and validates, rejects or replaces a
/// medical leave. Nobody decides their own request, and an approver never approves what they filed (RN-201): <see cref="RequestRefusal.ConflictOfInterest"/>.
/// </para>
/// </remarks>
internal static class RequestMachine
{
    private static readonly IReadOnlySet<RequestType> Permissions =
        new HashSet<RequestType> { RequestType.LateArrivalPermission, RequestType.EarlyDeparture, RequestType.HourlyLeave };

    private static readonly IReadOnlySet<RequestType> Absences = new HashSet<RequestType> { RequestType.Vacation, RequestType.Leave };

    private static readonly IReadOnlySet<RequestType> VacationOnly = new HashSet<RequestType> { RequestType.Vacation };

    private static readonly IReadOnlySet<RequestType> MedicalOnly = new HashSet<RequestType> { RequestType.MedicalLeave };

    // Every type with a route of approval: all but the medical leave, which HR validates (RN-185).
    private static readonly IReadOnlySet<RequestType> Routed = Enum.GetValues<RequestType>().Where(static type => type != RequestType.MedicalLeave).ToHashSet();

    /// <summary>The rows, in the order of 03 §10.</summary>
    public static IReadOnlyList<RequestTransition> Transitions { get; } =
    [
        // The cycle of every routed request (RN-182, RN-184, RN-186): a level, the last one, a rejection, a cancellation and the expiry.
        new(RequestStatus.Pending, RequestAct.Approve, RequestRole.Approver, RequestGuard.NotLastLevel, RequestEventType.LevelApproved, RequestStatus.Pending, Routed),
        new(RequestStatus.Pending, RequestAct.Approve, RequestRole.Approver, RequestGuard.LastLevel, RequestEventType.Approved, RequestStatus.Approved, Routed),
        new(RequestStatus.Pending, RequestAct.Reject, RequestRole.Approver, RequestGuard.None, RequestEventType.Rejected, RequestStatus.Rejected, Routed),
        new(RequestStatus.Pending, RequestAct.Cancel, RequestRole.Worker, RequestGuard.None, RequestEventType.Cancelled, RequestStatus.Cancelled, Routed),
        new(RequestStatus.Pending, RequestAct.Cancel, RequestRole.Hr, RequestGuard.None, RequestEventType.Cancelled, RequestStatus.Cancelled, Routed),
        new(RequestStatus.Pending, RequestAct.Expire, RequestRole.System, RequestGuard.None, RequestEventType.Expired, RequestStatus.Expired, Routed),

        // The counter-proposal of a vacation (RN-184).
        new(RequestStatus.Pending, RequestAct.CounterPropose, RequestRole.Approver, RequestGuard.None, RequestEventType.CounterProposed, RequestStatus.CounterProposed, VacationOnly),
        new(RequestStatus.CounterProposed, RequestAct.AcceptCounterProposal, RequestRole.Worker, RequestGuard.None, RequestEventType.CounterProposalAccepted, RequestStatus.Approved, VacationOnly),
        new(RequestStatus.CounterProposed, RequestAct.RejectCounterProposal, RequestRole.Worker, RequestGuard.None, RequestEventType.CounterProposalRejected, RequestStatus.Rejected, VacationOnly),
        new(RequestStatus.CounterProposed, RequestAct.Expire, RequestRole.System, RequestGuard.None, RequestEventType.Expired, RequestStatus.Expired, VacationOnly),

        // An approved permission: the worker cancels it before its time, and HR revokes it before its date (RN-182, RN-183: "antes de la fecha o con
        // recálculo"; the recalculation comes with BLK-F2-005, so until then a started permission is not revoked).
        new(RequestStatus.Approved, RequestAct.Cancel, RequestRole.Worker, RequestGuard.NotStarted, RequestEventType.Cancelled, RequestStatus.Cancelled, Permissions),
        new(RequestStatus.Approved, RequestAct.Revoke, RequestRole.Hr, RequestGuard.NotStarted, RequestEventType.Revoked, RequestStatus.Cancelled, Permissions),

        // An approved vacation or leave: the worker cancels it before its start, without approval or with it (RN-108, RN-184, RN-185).
        new(RequestStatus.Approved, RequestAct.Cancel, RequestRole.Worker, RequestGuard.NotStartedWithoutApproval, RequestEventType.Cancelled, RequestStatus.Cancelled, Absences),
        new(RequestStatus.Approved, RequestAct.Cancel, RequestRole.Worker, RequestGuard.NotStartedWithApproval, RequestEventType.CancellationRequested, RequestStatus.CancellationRequested, Absences),
        new(RequestStatus.CancellationRequested, RequestAct.ApproveCancellation, RequestRole.Approver, RequestGuard.None, RequestEventType.CancellationApproved, RequestStatus.Cancelled, Absences),
        new(RequestStatus.CancellationRequested, RequestAct.RejectCancellation, RequestRole.Approver, RequestGuard.None, RequestEventType.CancellationRejected, RequestStatus.Approved, Absences),

        // The validation of a medical leave by HR (RN-122, RN-185).
        new(RequestStatus.PendingValidation, RequestAct.Validate, RequestRole.Hr, RequestGuard.None, RequestEventType.Validated, RequestStatus.Validated, MedicalOnly),
        new(RequestStatus.PendingValidation, RequestAct.Reject, RequestRole.Hr, RequestGuard.None, RequestEventType.Rejected, RequestStatus.Rejected, MedicalOnly),
        new(RequestStatus.Validated, RequestAct.Supersede, RequestRole.Hr, RequestGuard.None, RequestEventType.Superseded, RequestStatus.Superseded, MedicalOnly),
    ];

    /// <summary>
    /// The statuses a request of each type may be born in (its <see cref="RequestEventType.Submitted"/>): pending for every routed type; approved for a
    /// collective vacation (RN-111) and for overtime a manager assigns (RN-186); pending validation when the worker sends a medical leave and validated
    /// when HR captures it (RN-122). Which origin opens which status is for the subtype.
    /// </summary>
    public static IReadOnlyList<(RequestType Type, RequestStatus Status)> Openings { get; } =
    [
        .. Routed.Order().Select(static type => (type, RequestStatus.Pending)),
        (RequestType.Vacation, RequestStatus.Approved),
        (RequestType.Overtime, RequestStatus.Approved),
        (RequestType.MedicalLeave, RequestStatus.PendingValidation),
        (RequestType.MedicalLeave, RequestStatus.Validated),
    ];

    /// <summary>Whether no act moves a request in <paramref name="status"/> any more: rejected, cancelled, expired or superseded.</summary>
    /// <param name="status">The status.</param>
    public static bool IsTerminal(RequestStatus status) =>
        status is RequestStatus.Rejected or RequestStatus.Cancelled or RequestStatus.Expired or RequestStatus.Superseded;

    /// <summary>
    /// Whether the request already had its resolution (06 <c>ResolvedAtUtc</c>): approved, validated, or terminal. An approved request whose cancellation
    /// is asked for keeps it; a pending one, one in a counter-proposal and one pending validation have none yet.
    /// </summary>
    /// <param name="status">The status.</param>
    public static bool IsResolved(RequestStatus status) =>
        IsTerminal(status) || status is RequestStatus.Approved or RequestStatus.Validated or RequestStatus.CancellationRequested;

    /// <summary>The statuses a request of <paramref name="type"/> may ever have: those it is born in and those its rows reach from them.</summary>
    /// <param name="type">The type.</param>
    public static IReadOnlySet<RequestStatus> StatusesOf(RequestType type)
    {
        var reached = Openings.Where(opening => opening.Type == type).Select(static opening => opening.Status).ToHashSet();
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var row in Transitions.Where(row => row.Types.Contains(type) && reached.Contains(row.From)))
            {
                grew |= reached.Add(row.To);
            }
        }

        return reached;
    }

    /// <summary>
    /// Whether someone who plays <paramref name="parts"/> may do <paramref name="act"/> to a request of <paramref name="type"/> in <paramref name="from"/>,
    /// with <paramref name="facts"/>, and with which row.
    /// </summary>
    /// <param name="type">The type of the request.</param>
    /// <param name="from">Its status.</param>
    /// <param name="act">What is done.</param>
    /// <param name="parts">Every part the one who acts plays towards the request.</param>
    /// <param name="facts">What the caller knows of it.</param>
    public static (RequestRefusal Refusal, RequestTransition? Transition) Decide(
        RequestType type, RequestStatus from, RequestAct act, RequestParts parts, RequestFacts facts)
    {
        var rows = Transitions.Where(row => row.Types.Contains(type) && row.From == from && row.Act == act).ToList();
        if (rows.Count == 0)
        {
            var typeAdmitsIt = Transitions.Any(row => row.Types.Contains(type) && row.Act == act);
            return (typeAdmitsIt && IsResolved(from) ? RequestRefusal.RequestAlreadyResolved : RequestRefusal.InvalidStateTransition, null);
        }

        var played = rows.Where(row => (parts & PartOf(row.Role)) != RequestParts.None).ToList();
        if (played.Count == 0)
        {
            return (RequestRefusal.Forbidden, null);
        }

        var free = played.Where(row => !Conflicts(row, parts)).ToList();
        if (free.Count == 0)
        {
            return (RequestRefusal.ConflictOfInterest, null);
        }

        var allowed = free.FirstOrDefault(row => Holds(row.Guard, facts));
        return allowed is null ? (RequestRefusal.InvalidStateTransition, null) : (RequestRefusal.None, allowed);
    }

    /// <summary>The part a role asks for.</summary>
    /// <param name="role">The role of a row.</param>
    public static RequestParts PartOf(RequestRole role) => role switch
    {
        RequestRole.Worker => RequestParts.Worker,
        RequestRole.Approver => RequestParts.Approver,
        RequestRole.Hr => RequestParts.Hr,
        RequestRole.System => RequestParts.System,
        _ => RequestParts.None,
    };

    // RN-201: nobody decides about their own request (an approver, or HR when it does more than cancel), and an approver never approves what they filed.
    private static bool Conflicts(RequestTransition row, RequestParts parts) =>
        (row.Role is RequestRole.Approver or RequestRole.Hr && row.Act != RequestAct.Cancel && parts.HasFlag(RequestParts.Worker))
        || (row.Role == RequestRole.Approver && parts.HasFlag(RequestParts.Requester));

    private static bool Holds(RequestGuard guard, RequestFacts facts) => guard switch
    {
        RequestGuard.None => true,
        RequestGuard.NotLastLevel => !facts.IsLastLevel,
        RequestGuard.LastLevel => facts.IsLastLevel,
        RequestGuard.NotStarted => !facts.HasStarted,
        RequestGuard.NotStartedWithoutApproval => !facts.HasStarted && facts.CancelsWithoutApproval,
        RequestGuard.NotStartedWithApproval => !facts.HasStarted && !facts.CancelsWithoutApproval,
        _ => false,
    };
}
