using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// The advance of an instance of a frozen route to its next level (RN-200, RN-201, RN-204; BLK-F2-004 part 4i-3a, <c>SUPUESTO</c> 210 of the note): how
/// many levels the current revision has, who its next level waits for, and that approver checked again. Pure: the caller gives the canonical text of the
/// current revision (<see cref="FrozenRouteJson"/>), who decided the earlier levels and whether the approver is still a member of the tenant.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 210 (recommendation of the authorized assistant on <c>PA-F2-004-66</c>, comment 8211473331, which stays open for the owner): the next level
/// is never resolved again with the policy of the day nor with the chart of the day. Its approver is the one the frozen route keeps: <c>assignee</c>,
/// <c>employeeId</c> and <c>userId</c>, which <see cref="ApprovalRoutes.Freeze"/> resolved from what the level says (<c>route</c>, its reference and the
/// value and provenance of its policy) with the chart in force on the original date of the subject. It is checked again (RN-201): if it is the worker or the
/// requester, if with <c>require_distinct_approvers</c> of the instance it decided an earlier level, or if a named user is no longer an active member, the
/// level goes to HR of the scope (A-2), never to a manager by itself: an intention <c>HrOfScope</c> or <c>SpecificUser</c> never passes to the boss, and a
/// manager is never climbed with a chart that is not the original one.
/// </remarks>
internal static class FrozenRouteAdvance
{
    private static readonly OrgChart NoChart = new(new Dictionary<EmployeeId, EmployeeId>());

    /// <summary>How many levels the frozen route has; they are numbered 1 to n, in order.</summary>
    /// <exception cref="ArgumentException">A text that is not a frozen route, without levels or with levels out of order (it fails closed).</exception>
    public static int LevelCount(string routeJson) => Levels(routeJson).Count;

    /// <summary>
    /// Who <paramref name="level"/> waits for in the frozen route, as it was resolved on the original date, checked against what the level says: an
    /// intention <c>HrOfScope</c> only waits for HR, a <c>SpecificUser</c> one for that user or HR, and one of a manager for a manager or HR.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A text that is not a frozen route, a level it does not have, an approver without its id, or an approver that does not agree with the intention of its
    /// level (it fails closed: no writer leaves that shape).
    /// </exception>
    public static Assignment FrozenApprover(string routeJson, byte level)
    {
        var levels = Levels(routeJson);
        if (level < 1 || level > levels.Count)
        {
            throw new ArgumentException("The frozen route has the level.", nameof(level));
        }

        var node = levels[level - 1];
        var assignee = Kind(node["assignee"]) ?? throw new ArgumentException("A frozen level names its approver.", nameof(routeJson));
        var employee = IdOf(node["employeeId"]) is { } employeeId ? EmployeeId.From(employeeId) : (EmployeeId?)null;
        var user = IdOf(node["userId"]) is { } userId ? UserId.From(userId) : (UserId?)null;
        if (node.TryGetPropertyValue("route", out var routeNode) && !Agrees(Kind(routeNode), IdOf(node["routeUserId"]), assignee, user))
        {
            throw new ArgumentException("The approver of a frozen level agrees with what the level says.", nameof(routeJson));
        }

        return assignee switch
        {
            ApproverKind.HrOfScope => Assignment.Hr,
            ApproverKind.SpecificUser when user is not null => new Assignment(assignee, new Party(user, employee)),
            ApproverKind.DirectManager or ApproverKind.ManagerOfManager when employee is not null => new Assignment(assignee, new Party(user, employee)),
            _ => throw new ArgumentException("A frozen level names the id of its approver.", nameof(routeJson)),
        };
    }

    /// <summary>
    /// The approver of the next level checked again when it opens (RN-201 (1) and (3), A-2): the frozen one, or HR of the scope when it may not decide or
    /// is not an active member. Never a delegation (part 4c-2 brings them, <c>SUPUESTO</c> 42). With <paramref name="requireDistinctApprovers"/>, an approver
    /// known only by their employee record abstains to HR of the scope when an earlier decider has no record that resolves today: the record of today never
    /// proves that two people are different (<c>SUPUESTO</c> 214, comment 8230320059).
    /// </summary>
    /// <param name="frozen">The approver the frozen route keeps (<see cref="FrozenApprover"/>).</param>
    /// <param name="conflicts">The worker and the requester of the subject.</param>
    /// <param name="deciders">Who decided the earlier levels of the instance, the one just decided included: the user kept with each decision and their record of today, when it resolves.</param>
    /// <param name="requireDistinctApprovers"><c>Approval.require_distinct_approvers</c> of the instance (<see cref="FrozenRouteJson.RequireDistinctApprovers"/>).</param>
    /// <param name="approverActive">Whether the user the approver names is an active member of the tenant; true for an approver without a user.</param>
    public static Assignment Revalidate(Assignment frozen, ConflictSet conflicts, IEnumerable<Party> deciders, bool requireDistinctApprovers, bool approverActive)
    {
        ArgumentNullException.ThrowIfNull(frozen);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(deciders);
        var earlier = deciders.ToList();
        return frozen.Approver is { } person && approverActive
            && ApprovalRoutes.MayDecide(person, new RouteContext(conflicts, NoChart, requireDistinctApprovers), earlier)
            && !(requireDistinctApprovers && Unproven(person, earlier))
                ? frozen with { DelegatedFrom = null }
                : Assignment.Hr;
    }

    /// <summary>
    /// The history of the instance of <paramref name="current"/>, accredited under the lock of its subject before its decision changes anything (RN-200,
    /// RN-204; recommendation of the authorized assistant, comment 8230320059; <c>SUPUESTO</c> 215 of the note): every step of the instance is of the same
    /// subject, worker and requester; each level 1 to L-1 (L the level of <paramref name="current"/>) has exactly one <c>Approved</c> step with who decided
    /// it and when; no step of the instance is <c>Rejected</c> or <c>Cancelled</c>, none of level L or more is <c>Approved</c>, no other one is
    /// <c>Pending</c>, and L is a level of the current revision. A <c>Superseded</c> step (a replacement of RN-205 or A-4) is accepted and never counts as a
    /// decision. An approval is never inferred. Pure.
    /// </summary>
    /// <param name="current">The pending step about to be decided, read under the lock.</param>
    /// <param name="instance">Every step of its instance, read under the lock, <paramref name="current"/> included.</param>
    /// <param name="levelCount">How many levels the current revision has (<see cref="LevelCount"/>).</param>
    /// <returns>Who decided each level 1 to L-1, in order of level (the same user may appear twice when the instance allowed it).</returns>
    /// <exception cref="InvalidOperationException">The history cannot be accredited (it fails closed; the message names no id nor person).</exception>
    public static IReadOnlyList<UserId> AccreditHistory(InstanceStep current, IReadOnlyCollection<InstanceStep> instance, int levelCount)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(instance);
        if (current.Status != InstanceStepStatus.Pending || instance.Count(step => step.Id == current.Id) != 1)
        {
            throw new InvalidOperationException("The step to decide is the pending step of its instance.");
        }

        if (current.Level < 1 || current.Level > levelCount)
        {
            throw new InvalidOperationException("The step to decide is of a level of the current revision of its instance.");
        }

        if (instance.Any(step => !string.Equals(step.SubjectModule, current.SubjectModule, StringComparison.Ordinal)
                || !string.Equals(step.SubjectType, current.SubjectType, StringComparison.Ordinal)
                || step.SubjectId != current.SubjectId || step.SubjectEmployeeId != current.SubjectEmployeeId || step.RequesterUserId != current.RequesterUserId))
        {
            throw new InvalidOperationException("Every step of an instance is of the same subject, worker and requester.");
        }

        if (instance.Any(static step => step.Status is InstanceStepStatus.Rejected or InstanceStepStatus.Cancelled)
            || instance.Any(step => step.Status == InstanceStepStatus.Pending && step.Id != current.Id)
            || instance.Any(step => step.Status == InstanceStepStatus.Approved && step.Level >= current.Level))
        {
            throw new InvalidOperationException("The instance of the step has ended, or has another pending or approved step at its level or above.");
        }

        List<UserId> deciders = [];
        for (var level = 1; level < current.Level; level++)
        {
            var approved = instance.Where(step => step.Status == InstanceStepStatus.Approved && step.Level == level).Take(2).ToList();
            if (approved is not [{ DecidedBy: { } user, DecidedAtUtc: not null }])
            {
                throw new InvalidOperationException("Each earlier level of the instance has exactly one approval with who decided it and when.");
            }

            deciders.Add(user);
        }

        return deciders;
    }

    // SUPUESTO 214 (comment 8230320059): the link that proves who decided an earlier level is the user kept with the decision; the employee record of today
    // only adds a conflict. An approver known only by their record cannot be told apart from an earlier decider whose record does not resolve today, so
    // with require_distinct_approvers the level abstains and goes to HR of the scope.
    private static bool Unproven(Party approver, IEnumerable<Party> deciders) =>
        approver.User is null && deciders.Any(static decider => decider.Employee is null);

    // An intention of HR only gives HR; a named user, that user or HR (A-2 when they could not decide); a manager, a manager up the chain or HR.
    private static bool Agrees(ApproverKind? route, Guid? routeUser, ApproverKind assignee, UserId? user) => route switch
    {
        ApproverKind.HrOfScope => assignee == ApproverKind.HrOfScope,
        ApproverKind.SpecificUser => assignee == ApproverKind.HrOfScope || (assignee == ApproverKind.SpecificUser && routeUser is { } named && user?.Value == named),
        ApproverKind.DirectManager or ApproverKind.ManagerOfManager => assignee is not ApproverKind.SpecificUser,
        _ => false,
    };

    private static List<JsonObject> Levels(string routeJson)
    {
        ArgumentNullException.ThrowIfNull(routeJson);
        var root = JsonNode.Parse(routeJson) as JsonObject ?? throw new ArgumentException("A frozen route is an object.", nameof(routeJson));
        var levels = (root["levels"] as JsonArray)?.Select(static node => node as JsonObject).ToList();
        if (levels is null or [] || levels.Where((node, index) => node?["level"] is not JsonValue value
                || value.GetValueKind() != JsonValueKind.Number || !value.TryGetValue<int>(out var number) || number != index + 1).Any())
        {
            throw new ArgumentException("A frozen route has its levels 1 to n, in order.", nameof(routeJson));
        }

        return [.. levels.Select(static node => node!)];
    }

    private static ApproverKind? Kind(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && Enum.TryParse<ApproverKind>(value.GetValue<string>(), ignoreCase: false, out var kind)
            && Enum.IsDefined(kind) && !int.TryParse(value.GetValue<string>(), out _)
            ? kind
            : null;

    private static Guid? IdOf(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.GetValueKind() == JsonValueKind.String && Guid.TryParseExact(value.GetValue<string>(), "D", out var id) => id,
        _ => throw new ArgumentException("An id of a frozen level is a text or null."),
    };
}

/// <summary>The status of a step of an instance as <see cref="FrozenRouteAdvance.AccreditHistory"/> reads it (06 ENT-ApprovalStep <c>Status</c>).</summary>
internal enum InstanceStepStatus
{
    /// <summary>Waits for a decision.</summary>
    Pending,

    /// <summary>Approved, with who and when.</summary>
    Approved,

    /// <summary>Rejected: the flow ended.</summary>
    Rejected,

    /// <summary>Cancelled with its subject.</summary>
    Cancelled,

    /// <summary>Replaced by another step of its level (RN-205, A-4); never a decision.</summary>
    Superseded,
}

/// <summary>A step of an instance, as its history is accredited (<see cref="FrozenRouteAdvance.AccreditHistory"/>): only what the accreditation compares.</summary>
/// <param name="Id">The step.</param>
/// <param name="SubjectModule">The module of its subject.</param>
/// <param name="SubjectType">The type of its subject.</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="SubjectEmployeeId">The worker it is about.</param>
/// <param name="RequesterUserId">Who asked for it.</param>
/// <param name="Level">Its level.</param>
/// <param name="Status">Its status.</param>
/// <param name="DecidedBy">The user who decided it, kept with the decision.</param>
/// <param name="DecidedAtUtc">When it was decided.</param>
internal sealed record InstanceStep(
    Guid Id,
    string SubjectModule,
    string SubjectType,
    Guid SubjectId,
    EmployeeId SubjectEmployeeId,
    UserId RequesterUserId,
    byte Level,
    InstanceStepStatus Status,
    UserId? DecidedBy,
    DateTime? DecidedAtUtc);
