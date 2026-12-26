using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// What a level of <c>LevelsJson</c> names as its approver (06 ENT-ApprovalRoute <c>assignee</c>): the four kinds of <see cref="ApproverKind"/> and the
/// typed reference to a key of a policy that fixes the approver (<c>PolicyReference</c>, resolution of the owner of 22-dec-2026 on <c>PA-F2-004-43</c>).
/// </summary>
/// <remarks>
/// A separate vocabulary on purpose: <see cref="ApproverKind"/> is the vocabulary of <c>ApprovalStep.AssigneeKind</c>, and a step never waits for a
/// reference; the reference is resolved when the route is frozen (part 4i) with the value of the key, as 19h does (<c>ApprovalRoute.FirstLevel</c>).
/// </remarks>
internal enum LevelAssignee
{
    /// <summary>The direct manager of the worker.</summary>
    DirectManager,

    /// <summary>The manager of the direct manager.</summary>
    ManagerOfManager,

    /// <summary>HR of the scope of the worker.</summary>
    HrOfScope,

    /// <summary>One user of the tenant, with its <c>userId</c>.</summary>
    SpecificUser,

    /// <summary>The key of a policy that fixes the approver, with its <c>policy</c>: only level 1 of <c>PunchCorrection</c> (RN-161).</summary>
    PolicyReference,
}

/// <summary>The kinds of scope of a route (06 ENT-ApprovalRoute <c>ScopeType</c>), from the least to the most specific.</summary>
internal enum RouteScopeType
{
    /// <summary>The whole tenant (<c>ScopeId</c> null): the seeded routes.</summary>
    Tenant,

    /// <summary>One employer (razón social).</summary>
    Employer,

    /// <summary>One group of policies.</summary>
    PolicyGroup,
}

/// <summary>A level of a route as it is configured (06 <c>LevelsJson</c>), before a reference to a policy is resolved.</summary>
internal sealed record ConfiguredLevel
{
    /// <summary>A level.</summary>
    /// <param name="level">Its number, from 1.</param>
    /// <param name="assignee">Who decides it.</param>
    /// <param name="user">The user of a <see cref="LevelAssignee.SpecificUser"/> level, and only of one.</param>
    /// <param name="policy">The key of a <see cref="LevelAssignee.PolicyReference"/> level, and only of one.</param>
    /// <param name="when">Its condition; null for a level that always applies.</param>
    /// <exception cref="ArgumentException">An unknown assignee, a user or a key on a level that does not take it, or one missing where it is required.</exception>
    public ConfiguredLevel(byte level, LevelAssignee assignee, UserId? user = null, string? policy = null, RouteThreshold? when = null)
    {
        if (!Enum.IsDefined(assignee)
            || (assignee == LevelAssignee.SpecificUser) != user.HasValue
            || (assignee == LevelAssignee.PolicyReference) != !string.IsNullOrEmpty(policy))
        {
            throw new ArgumentException("A specific user names its user and a reference its key, and no other level does.", nameof(assignee));
        }

        Level = level;
        Assignee = assignee;
        User = user;
        Policy = policy;
        When = when;
    }

    /// <summary>Its number, from 1.</summary>
    public byte Level { get; }

    /// <summary>Who decides it.</summary>
    public LevelAssignee Assignee { get; }

    /// <summary>The user of a specific user.</summary>
    public UserId? User { get; }

    /// <summary>The key of a reference.</summary>
    public string? Policy { get; }

    /// <summary>Its condition.</summary>
    public RouteThreshold? When { get; }
}

/// <summary>
/// One version of a route as it is kept (06 ENT-ApprovalRoute <c>LevelsJson</c> and <c>EscalationJson</c>, read by <see cref="RouteJson"/>): the kind of
/// subject, its levels and its escalation. Whether it is valid for its kind is <see cref="RouteRules.Validate"/>.
/// </summary>
/// <param name="Kind">The kind of subject.</param>
/// <param name="Levels">The levels, in order.</param>
/// <param name="Escalation">Its escalation or its notice.</param>
internal sealed record RouteConfiguration(RouteSubjectKind Kind, IReadOnlyList<ConfiguredLevel> Levels, EscalationRule Escalation)
{
    /// <summary>
    /// The route the core freezes (<see cref="ApprovalRoutes.Freeze"/>): each level with its approver, the reference to a policy replaced by what the
    /// value of the key says (RN-161: the direct manager or HR of the scope, resolved by the caller with the criterion of 19h).
    /// </summary>
    /// <param name="policyApprover">What the key of a <see cref="LevelAssignee.PolicyReference"/> level says; required when the route has one.</param>
    /// <exception cref="ArgumentException">A reference without <paramref name="policyApprover"/>, or levels the core refuses.</exception>
    public RouteDefinition ToDefinition(ApproverSpec? policyApprover = null)
    {
        List<RouteLevel> levels = [];
        foreach (var level in Levels)
        {
            var approver = level.Assignee switch
            {
                LevelAssignee.PolicyReference => policyApprover
                    ?? throw new ArgumentException("A reference to a policy is resolved with the value of its key.", nameof(policyApprover)),
                LevelAssignee.SpecificUser => new ApproverSpec(ApproverKind.SpecificUser, new Party(level.User, null)),
                _ => new ApproverSpec(Enum.Parse<ApproverKind>(level.Assignee.ToString())),
            };
            levels.Add(new RouteLevel(level.Level, approver, level.When));
        }

        return new RouteDefinition(levels, Escalation);
    }
}
