using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>What a level of a route says about its approver (06 ENT-ApprovalRoute <c>LevelsJson</c> <c>assignee</c>).</summary>
internal sealed record ApproverSpec
{
    /// <summary>A level decided by a kind of approver; <paramref name="specificUser"/> only, and always, for <see cref="ApproverKind.SpecificUser"/>.</summary>
    /// <exception cref="ArgumentException">A specific user without its person, or a person for another kind.</exception>
    public ApproverSpec(ApproverKind kind, Party? specificUser = null)
    {
        if (!Enum.IsDefined(kind) || (kind == ApproverKind.SpecificUser) != specificUser.HasValue)
        {
            throw new ArgumentException("A specific user names its person, and no other kind does.", nameof(specificUser));
        }

        Kind = kind;
        SpecificUser = specificUser;
    }

    /// <summary>The kind of approver.</summary>
    public ApproverKind Kind { get; }

    /// <summary>The person of a <see cref="ApproverKind.SpecificUser"/> level; null otherwise.</summary>
    public Party? SpecificUser { get; }
}

/// <summary>
/// The condition of a level (06 <c>"when": {"days": {"gt": 10}}</c>; RN-200 "umbrales"): the level applies when the fact of the subject is greater than the
/// value. The facts are those of the subject when it was created (RN-204).
/// </summary>
/// <param name="Fact">The name of the fact (<c>days</c>).</param>
/// <param name="GreaterThan">The value it must exceed.</param>
internal sealed record RouteThreshold(string Fact, decimal GreaterThan)
{
    /// <summary>Whether the level applies to a subject with <paramref name="facts"/>.</summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> a subject without the fact gets the level: one more approval never decides anything by itself, one less could let a request pass
    /// that the route meant to stop. A route that names a fact its kind never has is refused where it is saved.
    /// </remarks>
    public bool HoldsFor(IReadOnlyDictionary<string, decimal> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return !facts.TryGetValue(Fact, out var value) || value > GreaterThan;
    }
}

/// <summary>A level of a route (06 <c>LevelsJson</c>: <c>{"level": 1, "assignee": "DirectManager"}</c>).</summary>
/// <param name="Level">Its number, from 1.</param>
/// <param name="Approver">Who decides it.</param>
/// <param name="When">The condition that adds it; null for a level that always applies.</param>
internal sealed record RouteLevel(byte Level, ApproverSpec Approver, RouteThreshold? When = null);

/// <summary>A route of approval as the policy defines it (RN-200, RN-203, RN-204; 06 ENT-ApprovalRoute <c>LevelsJson</c> and <c>EscalationJson</c>).</summary>
internal sealed record RouteDefinition
{
    /// <summary>A route with its levels, numbered from 1 in order, and its escalation.</summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> the first level has no condition, so every subject gets at least one approver: a route whose conditions all fail would leave the
    /// subject approved by nobody, which D14 forbids.
    /// </remarks>
    /// <exception cref="ArgumentException">No level, levels out of order, or a condition on the first one.</exception>
    public RouteDefinition(IReadOnlyList<RouteLevel> levels, EscalationRule escalation)
    {
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(escalation);
        if (levels.Count == 0 || levels.Where((level, index) => level is null || level.Level != index + 1).Any() || levels[0].When is not null)
        {
            throw new ArgumentException("A route has levels 1 to n in order, and its first level has no condition.", nameof(levels));
        }

        Levels = levels;
        Escalation = escalation;
    }

    /// <summary>The levels, in order.</summary>
    public IReadOnlyList<RouteLevel> Levels { get; }

    /// <summary>How its steps escalate (RN-203).</summary>
    public EscalationRule Escalation { get; }
}

/// <summary>A level of a frozen route: what the route said and who it resolved to.</summary>
/// <param name="Level">Its number in the frozen route, from 1.</param>
/// <param name="Spec">What the route says about its approver.</param>
/// <param name="Assignment">Who it waits for.</param>
internal sealed record FrozenLevel(byte Level, ApproverSpec Spec, Assignment Assignment);

/// <summary>
/// The route of a subject frozen when it was created (RN-200: "la ruta se congela al crear la solicitud, salvo RN-205"; 06 <c>RouteSnapshotJson</c>): the
/// levels that apply to it, numbered again from 1, each with its approver resolved on that date, and its escalation.
/// </summary>
/// <param name="Levels">The levels, in order.</param>
/// <param name="Escalation">How its steps escalate.</param>
internal sealed record FrozenRoute(IReadOnlyList<FrozenLevel> Levels, EscalationRule Escalation);

/// <summary>
/// Resolves the approvers of a route (RN-200, RN-201, A-1, A-2, RN-205). Pure: Organization gives the chart of managers and the policy its values.
/// </summary>
/// <remarks>
/// A level never stays without an approver: whoever may not decide it (the worker, the requester, or with <c>require_distinct_approvers</c> the approver of
/// an earlier level) passes it to their manager, and so on up the chain (A-1: "sube un nivel"); above the last manager, or in a cycle of the chart, it goes
/// to HR of the scope (A-2), which any HR person of the scope but the ones in conflict decides (A-4).
/// </remarks>
internal static class ApprovalRoutes
{
    /// <summary>
    /// The frozen route of a subject (RN-200, RN-204): the levels whose condition holds for its <paramref name="facts"/>, numbered again from 1, each with
    /// its approver resolved in order, so a level that would repeat the person of an earlier one goes up (RN-201 (3)).
    /// </summary>
    /// <remarks><c>SUPUESTO:</c> the levels that apply are numbered again from 1, so the step of each one has the level the chain counts (RN-204).</remarks>
    /// <param name="route">The route of the kind and scope of the subject.</param>
    /// <param name="facts">The facts of the subject when it was created (<c>days</c>…).</param>
    /// <param name="context">The worker, the requester, the chart and the policy.</param>
    public static FrozenRoute Freeze(RouteDefinition route, IReadOnlyDictionary<string, decimal> facts, RouteContext context)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(context);
        List<FrozenLevel> levels = [];
        foreach (var level in route.Levels.Where(level => level.When is null || level.When.HoldsFor(facts)))
        {
            levels.Add(new FrozenLevel((byte)(levels.Count + 1), level.Approver, Resolve(level.Approver, context, Approvers(levels))));
        }

        return new FrozenRoute(levels, route.Escalation);
    }

    /// <summary>
    /// RN-205: the route after a change of the direct manager of the worker. Every level from <paramref name="currentLevel"/> on is resolved again with
    /// the new chart, in order, as <see cref="Freeze"/> would: the ones whose approver comes from the chain of managers (<c>DirectManager</c> and the
    /// <c>ManagerOfManager</c> derived from it) move with it, and a <c>SpecificUser</c> one is compared again with the approvers before it, so with
    /// <c>require_distinct_approvers</c> a person who now decides an earlier level passes it on (RN-201 (3)) and one who no longer does gets it back. The
    /// levels before it are decided and keep their validity.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> the level is the one of the route: a <c>DirectManager</c> level that went to HR because the worker had no manager (A-2) goes to the
    /// new one. The caller compares the current level before and after: if it changed, its pending step is superseded by one for the new approver, with its
    /// own delegations (RN-202). Whoever decided an earlier level (a delegate, an escalation target or HR) counts for
    /// <c>require_distinct_approvers</c> as well as the approver the route named.
    /// </remarks>
    /// <param name="route">The frozen route.</param>
    /// <param name="currentLevel">The level whose step is pending.</param>
    /// <param name="context">The worker and requester of the subject, with the chart in force from the date of the change.</param>
    /// <param name="deciders">Who decided the levels before <paramref name="currentLevel"/>.</param>
    public static FrozenRoute AfterManagerChange(FrozenRoute route, byte currentLevel, RouteContext context, IEnumerable<Party> deciders)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(deciders);
        List<Party> decided = [.. deciders];
        List<FrozenLevel> levels = [];
        foreach (var level in route.Levels)
        {
            levels.Add(level.Level >= currentLevel ? level with { Assignment = Resolve(level.Spec, context, [.. decided, .. Approvers(levels)]) } : level);
        }

        return route with { Levels = levels };
    }

    /// <summary>The approver of one level (RN-200, RN-201 (1) and (3), A-1, A-2).</summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> a specific user who may not decide passes the level to HR of the scope: a person the route names has no "level above" in the chain
    /// of the worker.
    /// </remarks>
    /// <param name="spec">What the route says.</param>
    /// <param name="context">The worker, the requester, the chart and the policy.</param>
    /// <param name="taken">The approvers of the earlier levels, which <c>require_distinct_approvers</c> keeps from deciding again.</param>
    public static Assignment Resolve(ApproverSpec spec, RouteContext context, IEnumerable<Party> taken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(taken);
        var chart = context.Chart;
        var manager = chart.ManagerOf(context.Conflicts.Subject);
        return spec.Kind switch
        {
            ApproverKind.DirectManager when manager is { } direct => Climb(direct, context, taken),
            ApproverKind.ManagerOfManager when manager is { } direct && chart.ManagerOf(direct) is { } above => Climb(above, context, taken),
            ApproverKind.SpecificUser when spec.SpecificUser is { } user && MayDecide(user, context, taken) => new Assignment(ApproverKind.SpecificUser, user),
            _ => Assignment.Hr,
        };
    }

    /// <summary>
    /// The first person from <paramref name="start"/> up the chain of managers who may decide (A-1, RN-201): the direct manager of the worker is
    /// <c>DirectManager</c>, anyone above is <c>ManagerOfManager</c>; HR of the scope above the last one or in a cycle (A-2).
    /// </summary>
    /// <param name="start">The first one asked.</param>
    /// <param name="context">The worker, the requester, the chart and the policy.</param>
    /// <param name="taken">The approvers of the earlier levels.</param>
    public static Assignment Climb(EmployeeId start, RouteContext context, IEnumerable<Party> taken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(taken);
        var direct = context.Chart.ManagerOf(context.Conflicts.Subject);
        HashSet<EmployeeId> seen = [];
        for (EmployeeId? current = start; current is { } person && seen.Add(person); current = context.Chart.ManagerOf(person))
        {
            var party = Party.OfEmployee(person);
            if (MayDecide(party, context, taken))
            {
                return new Assignment(person == direct ? ApproverKind.DirectManager : ApproverKind.ManagerOfManager, party);
            }
        }

        return Assignment.Hr;
    }

    /// <summary>Whether <paramref name="party"/> may decide a level: not in conflict (RN-201 (1)) and, if the policy says so, not an earlier approver (3).</summary>
    public static bool MayDecide(Party party, RouteContext context, IEnumerable<Party> taken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(taken);
        return !context.Conflicts.Includes(party) && !(context.RequireDistinctApprovers && taken.Any(earlier => earlier.IsSameAs(party)));
    }

    private static List<Party> Approvers(IEnumerable<FrozenLevel> levels) =>
        [.. levels.Where(static level => level.Assignment.Approver.HasValue).Select(static level => level.Assignment.Approver!.Value)];
}
