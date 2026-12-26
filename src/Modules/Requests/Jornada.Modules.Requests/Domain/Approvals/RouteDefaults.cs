using NodaTime;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// The routes seeded at the scope <c>Tenant</c>, one per kind of subject (06 ENT-ApprovalRoute, «Rutas iniciales»; 06 §9.3; resolution of the owner of
/// 19-dec-2026 on <c>PA-F2-004-1</c>): the mandatory levels of 02 §5.3 only (<c>PA-F2-004-44</c>, also boss and HR in <c>Leave</c>, without a condition),
/// and the windows, clocks, destinations and leads of RN-203 (03 prevails over 02); <c>MedicalLeave</c> with HR of the scope and the notice without
/// escalation (<c>PA-F2-004-50</c>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 4h-1): these are the initial data of the rows, written once by the seed and never read again to decide anything: a step escalates
/// with the <c>EscalationJson</c> of its route (06: "Los números de RN-203 viven solo en <c>EscalationJson</c> de las rutas"), as the 48 h of 19h
/// (<c>ApprovalRoute.DecisionWindow</c>) do until part 4j replaces them.
/// </remarks>
internal static class RouteDefaults
{
    /// <summary>The twelve seeded routes, in the order of <see cref="RouteSubjectKind"/>; each passes <see cref="RouteRules.Validate"/>.</summary>
    public static IReadOnlyList<RouteConfiguration> All { get; } = [.. Enum.GetValues<RouteSubjectKind>().Select(Of)];

    private static RouteConfiguration Of(RouteSubjectKind kind) => new(kind, RouteRules.MandatoryLevels(kind), EscalationOf(kind));

    // RN-203, row by row.
    private static EscalationRule EscalationOf(RouteSubjectKind kind) => kind switch
    {
        RouteSubjectKind.LateArrivalPermission or RouteSubjectKind.EarlyDeparture or RouteSubjectKind.HourlyLeave =>
            new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [To(ApproverKind.ManagerOfManager), To(ApproverKind.HrOfScope)], Duration.FromMinutes(60)),
        RouteSubjectKind.Justification or RouteSubjectKind.PunchCorrection => Business(48, ApproverKind.HrOfScope),
        RouteSubjectKind.Vacation => Business(48, ApproverKind.ManagerOfManager, ApproverKind.HrOfScope),
        RouteSubjectKind.Leave => Business(24, ApproverKind.HrOfScope),
        RouteSubjectKind.Overtime or RouteSubjectKind.OvertimeRatification => Business(4, ApproverKind.ManagerOfManager),
        RouteSubjectKind.WorkModeException or RouteSubjectKind.BusinessTrip => Business(24, ApproverKind.ManagerOfManager),
        RouteSubjectKind.MedicalLeave => EscalationRule.NoticeOnly(To(ApproverKind.HrOfScope)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A kind of route without a seeded route."),
    };

    private static EscalationRule Business(int hours, params ApproverKind[] destinations) =>
        new(Duration.FromHours(hours), EscalationClock.Business, [.. destinations.Select(To)]);

    private static ApproverSpec To(ApproverKind kind) => new(kind);
}

/// <summary>A version of a route in force on a date, with its scope, as the resolution of the most specific one needs it.</summary>
/// <param name="Id">The row.</param>
/// <param name="Version">Its version.</param>
/// <param name="Scope">Its kind of scope.</param>
/// <param name="ScopeId">The employer or the group; null for the tenant.</param>
internal sealed record RouteCandidate(Guid Id, int Version, RouteScopeType Scope, Guid? ScopeId);

/// <summary>The groups of policies of a worker on a date, with their priority (RN-220).</summary>
/// <param name="GroupId">The group.</param>
/// <param name="Priority">Its priority: the higher one wins.</param>
internal sealed record RouteGroupRank(Guid GroupId, int Priority);

/// <summary>The route that applies to a worker (06 ENT-ApprovalRoute <c>ScopeType</c>; RN-200: "por tipo de solicitud y alcance").</summary>
internal static class RouteScopes
{
    /// <summary>
    /// The most specific of the versions in force of one kind that reach the worker: one of a group of policies of theirs, else one of their employer, else
    /// the one of the tenant (<c>PolicyGroup</c> &gt; <c>Employer</c> &gt; <c>Tenant</c>); null when none does.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 4h-1), as RN-220 resolves a key of a policy (<c>PolicyResolution</c> of Organization): among the routes of several groups of
    /// the worker, the group with the highest priority wins, and on the same priority the one with the lowest id. A route of a group or an employer the
    /// worker does not belong to on the date never applies.
    /// </remarks>
    /// <param name="inForce">The versions of the kind in force on the date (one per scope: their validities do not overlap).</param>
    /// <param name="employer">The employer of the labour relation of the worker on the date, or null.</param>
    /// <param name="groups">The groups of policies of the worker on the date.</param>
    public static RouteCandidate? MostSpecific(IEnumerable<RouteCandidate> inForce, Guid? employer, IReadOnlyCollection<RouteGroupRank> groups)
    {
        ArgumentNullException.ThrowIfNull(inForce);
        ArgumentNullException.ThrowIfNull(groups);
        var priorities = groups.GroupBy(static group => group.GroupId).ToDictionary(static group => group.Key, static group => group.Max(static rank => rank.Priority));
        var reaching = inForce.Where(candidate => candidate.Scope switch
        {
            RouteScopeType.Tenant => candidate.ScopeId is null,
            RouteScopeType.Employer => candidate.ScopeId is { } id && id == employer,
            RouteScopeType.PolicyGroup => candidate.ScopeId is { } id && priorities.ContainsKey(id),
            _ => false,
        });
        return reaching
            .OrderByDescending(static candidate => candidate.Scope)
            .ThenByDescending(candidate => candidate.Scope == RouteScopeType.PolicyGroup ? priorities[candidate.ScopeId!.Value] : 0)
            .ThenBy(static candidate => candidate.ScopeId)
            .FirstOrDefault();
    }
}
