using System.Collections.Frozen;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>Who a level would reach: the kind the resolution gives and the person, or HR of the scope (a pool, no person).</summary>
/// <param name="Kind"><c>DirectManager</c>, <c>ManagerOfManager</c>, <c>HrOfScope</c> or <c>SpecificUser</c>.</param>
/// <param name="EmployeeId">The employee record of the approver, when known; null for HR of the scope.</param>
/// <param name="UserId">The user of a <c>SpecificUser</c>; null for the others.</param>
/// <param name="DisplayName">Their name (UX-094: "cadena resultante con nombres"); null for HR of the scope.</param>
internal sealed record ApprovalPreviewApprover(string Kind, Guid? EmployeeId, Guid? UserId, string? DisplayName);

/// <summary>A level of the route that applies, as it is configured, and who it would reach today.</summary>
/// <param name="Configured">The level as the route says it (06 <c>LevelsJson</c>), with its threshold when it is conditional (<c>when</c>: the fact,
/// <c>days</c> or <c>minutes</c>, the comparator <c>gt</c> and the value).</param>
/// <param name="AssumedToApply">True when the level is conditional and is shown as if its threshold held (resolution of <c>PA-F2-004-56</c>): the facts of a
/// request that does not exist are unknown; false for a level that always applies.</param>
/// <param name="Approver">Who it would reach if a request were created today.</param>
internal sealed record ApprovalPreviewLevel(ApprovalRouteLevel Configured, bool AssumedToApply, ApprovalPreviewApprover Approver);

/// <summary>An assumption that makes the preview a potential view and not a prediction (resolution of <c>PA-F2-004-56</c>).</summary>
/// <param name="Code">One of <see cref="ApprovalPreviewAssumptions"/>: stable, for a client to read.</param>
/// <param name="Text">What it means, in Spanish.</param>
internal sealed record ApprovalPreviewAssumption(string Code, string Text);

/// <summary>The assumptions of a preview (resolution of <c>PA-F2-004-56</c>), each only when it applies to the route that was resolved.</summary>
internal static class ApprovalPreviewAssumptions
{
    /// <summary>A level of the route is conditional and is shown as if its threshold held.</summary>
    public const string ConditionalLevelsAssumedToApply = "ConditionalLevelsAssumedToApply";

    /// <summary>A conditional level comes before another one: if it does not apply, the later one may reach someone else (distinct approvers).</summary>
    public const string ConditionalLevelMayChangeLaterApprover = "ConditionalLevelMayChangeLaterApprover";

    /// <summary>Delegations are not applied (RN-202): the approver shown is the holder.</summary>
    public const string DelegationsNotApplied = "DelegationsNotApplied";

    /// <summary>
    /// <c>RequireDistinctApprovers</c> takes the value of the catalogue because Organization does not place the worker today (part 4i-2b: otherwise it is
    /// the value of the policy of the worker, <c>SUPUESTO</c> 207).
    /// </summary>
    public const string DistinctApproversProvisional = "DistinctApproversProvisional";

    /// <summary><c>appliesAfterCutover</c> does not assert that the optional level is already active.</summary>
    public const string CutoverNotAsserted = "CutoverNotAsserted";

    /// <summary>
    /// The routes of the tenant are not provisioned today (part 4h-2b-3b, <see cref="IApprovalRoutesReadiness"/>): some kind has no route of the scope
    /// <c>Tenant</c> in force, so the view is never presented as the configuration of a tenant that is ready; with or without a route.
    /// </summary>
    public const string RoutesNotProvisioned = "RoutesNotProvisioned";

    /// <summary>The assumption <see cref="RoutesNotProvisioned"/>, first in the list when it applies.</summary>
    public static ApprovalPreviewAssumption NotProvisioned { get; } = new(
        RoutesNotProvisioned,
        "Las rutas de aprobación de la organización todavía no están listas (aprovisionamiento pendiente): a algún tipo de solicitud le falta su ruta " +
        "de la organización, así que esta vista no es la configuración definitiva.");

    /// <summary>The assumptions of a route resolved with <paramref name="levels"/>; none without a route.</summary>
    /// <param name="levels">The levels resolved.</param>
    /// <param name="appliesAfterCutover">Whether an optional level applies only after the cutover.</param>
    /// <param name="distinctProvisional">Whether <c>require_distinct_approvers</c> is the default of the catalogue, not a value of the worker.</param>
    public static IReadOnlyList<ApprovalPreviewAssumption> Of(IReadOnlyList<ApprovalPreviewLevel> levels, bool appliesAfterCutover, bool distinctProvisional)
    {
        ArgumentNullException.ThrowIfNull(levels);
        List<ApprovalPreviewAssumption> assumptions = [];
        if (levels.Any(static level => level.AssumedToApply))
        {
            assumptions.Add(new(
                ConditionalLevelsAssumedToApply,
                "Cada nivel condicional se muestra como si su umbral se cumpliera: sin una solicitud no se conocen sus días ni sus minutos."));
        }

        if (levels.Take(levels.Count - 1).Any(static level => level.AssumedToApply))
        {
            assumptions.Add(new(
                ConditionalLevelMayChangeLaterApprover,
                "Si un nivel condicional no aplica, un nivel posterior puede llegar a otra persona, porque cada nivel lo resuelve alguien distinto."));
        }

        assumptions.Add(new(DelegationsNotApplied, "Las delegaciones no se aplican: se muestra a quien resuelve el nivel, no a quien lo suple."));
        if (distinctProvisional)
        {
            assumptions.Add(new(
                DistinctApproversProvisional,
                "Se supone que cada nivel lo resuelve una persona distinta: hoy no se puede leer la política del trabajador, así que el valor es provisional."));
        }

        if (appliesAfterCutover)
        {
            assumptions.Add(new(
                CutoverNotAsserted,
                "appliesAfterCutover no afirma que el nivel opcional ya esté activo: se aplica solo a los flujos que se abran después del corte."));
        }

        return assumptions;
    }
}

/// <summary>The version of the route that applies (06 ENT-ApprovalRoute), without what only its administrator needs.</summary>
/// <param name="Id">The version.</param>
/// <param name="Version">Its number within its kind and scope.</param>
/// <param name="ScopeType"><c>Tenant</c>, <c>Employer</c> or <c>PolicyGroup</c>: the most specific that reaches the worker.</param>
/// <param name="ScopeId">The employer or the group; null for the tenant.</param>
/// <param name="ValidFrom">Its first day (<c>YYYY-MM-DD</c>).</param>
/// <param name="ValidTo">The first day it no longer applies, or null.</param>
/// <param name="AppliesAfterCutover">Whether it activates an optional level that applies only after the cutover (06, «Configuración antes de la marca»).</param>
/// <param name="Note">The note of <paramref name="AppliesAfterCutover"/>, in Spanish; null when it is false.</param>
internal sealed record ApprovalPreviewRoute(
    Guid Id, int Version, string ScopeType, Guid? ScopeId, string ValidFrom, string? ValidTo, bool AppliesAfterCutover, string? Note);

/// <summary>"¿A quién llegaría?" (07 <c>GET /employees/{employeeId}/approval-preview</c>; RF-ADM-009, UX-094 "Simulador").</summary>
/// <param name="Potential">Always true: a potential view, not an exact prediction of whom a request would reach (resolution of <c>PA-F2-004-56</c>).</param>
/// <param name="Assumptions">What the view assumes (<see cref="ApprovalPreviewAssumptions"/>); without a route, only <c>RoutesNotProvisioned</c> when it applies.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="SubjectKind">The kind of request.</param>
/// <param name="Date">Today in the zone of the tenant (<c>YYYY-MM-DD</c>): the date of creation of a request made now (06: the version in force then).</param>
/// <param name="TimeZone">The zone of the tenant that gives <paramref name="Date"/>.</param>
/// <param name="Route">The version that applies, or null when none does (a flow would not open, part 4i).</param>
/// <param name="Levels">Its levels in order, each with who it would reach; empty without a route.</param>
/// <param name="Escalation">Its escalation or its notice; null without a route.</param>
internal sealed record ApprovalPreviewView(
    bool Potential,
    IReadOnlyList<ApprovalPreviewAssumption> Assumptions,
    Guid EmployeeId,
    string SubjectKind,
    string Date,
    string TimeZone,
    ApprovalPreviewRoute? Route,
    IReadOnlyList<ApprovalPreviewLevel> Levels,
    ApprovalRouteEscalation? Escalation);

/// <summary>Reads whom a request of <paramref name="SubjectKind"/> of a worker would reach today (BLK-F2-004 part 4h-2b-1).</summary>
/// <param name="Scope">The scope of the caller for <c>Approval.Reassign</c>: their units as HR (O) or the tenant as an administrator (A).</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="SubjectKind">The kind of request, by the names of 06.</param>
internal sealed record GetApprovalPreviewQuery(EmployeeScope Scope, Guid EmployeeId, string? SubjectKind) : IQuery<ApprovalPreviewView>;

/// <summary>The kind is mandatory and named exactly; the message never repeats what was sent.</summary>
internal sealed class GetApprovalPreviewValidator : IValidator<GetApprovalPreviewQuery>
{
    public IReadOnlyList<Error> Validate(GetApprovalPreviewQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return ApprovalRouteRules.Kind(instance.SubjectKind) is null
            ? [ApprovalRouteRules.Invalid(ApprovalRouteRules.SubjectKindField, "Indica el tipo de solicitud, por su nombre exacto.")]
            : [];
    }
}

/// <summary>
/// "¿A quién llegaría?" (RF-ADM-009, RN-200, RN-201, A-1, A-2): the version of the route in force today in the zone of the tenant (<see cref="TenantCalendar"/>,
/// <c>PA-F2-004-54</c>) that reaches the worker (<see cref="ApprovalRouteCatalog.FindAsync"/>), with each level resolved as <see cref="ApprovalRoutes.Freeze"/>
/// would resolve it for a request the worker made now. A worker out of the scope of the caller, or not of the tenant, does not exist for them (404, 07
/// §2.3, SEC-003) before anything else is read: also with a zone of the tenant that is not valid. It writes nothing; it logs only the zone that is not
/// valid (<see cref="TenantCalendar"/>). The answer is a potential view, not a prediction (<c>potential</c> and <c>assumptions</c>, <c>PA-F2-004-56</c>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (161 to 163 of the note; resolution of <c>PA-F2-004-56</c>): the requester is the worker; a conditional level is shown with its
/// threshold and resolved as if it applied (<c>assumedToApply</c>; the facts of a request that does not exist are unknown, and
/// <see cref="RouteThreshold.HoldsFor"/> gives the level when the fact is missing, never as a zero); the
/// reference of <c>PunchCorrection</c> reads <c>Correction.employee_request_approver</c> of today, as 19h; <c>require_distinct_approvers</c> is the value of
/// the worker today from <c>Organization.Contracts</c> (part 4i-2b), or <c>true</c>, said as provisional, when the worker is not placed; delegations are not
/// applied (part 4c-2).
/// </remarks>
internal sealed class GetApprovalPreviewHandler(
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    ITenantMembers members,
    ApprovalRouteCatalog catalog,
    IApprovalRoutesReadiness readiness,
    TenantCalendar calendar,
    IClock clock)
    : IQueryHandler<GetApprovalPreviewQuery, ApprovalPreviewView>
{
    // No facts: every conditional level is shown, resolved as if its threshold held (RouteThreshold.HoldsFor).
    private static readonly IReadOnlyDictionary<string, decimal> NoFacts = FrozenDictionary<string, decimal>.Empty;

    public async Task<Result<ApprovalPreviewView>> Handle(GetApprovalPreviewQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.EmployeeId == Guid.Empty)
        {
            return NotFound();
        }

        var worker = EmployeeId.From(query.EmployeeId);
        if (!await query.Scope.IncludesAsync(worker, scopeFilter, cancellationToken).ConfigureAwait(false)
            || await organization.GetEmployeePlacementsAsync(worker, cancellationToken).ConfigureAwait(false) is not { } placements)
        {
            return NotFound();
        }

        var zone = await calendar.ZoneAsync(cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        var today = TenantCalendar.Today(now, zone);
        var kind = ApprovalRouteRules.Kind(query.SubjectKind)!.Value;
        var stored = await catalog.FindAsync(kind, placements, today, cancellationToken).ConfigureAwait(false);
        var date = ApprovalDelegationRules.Text(today);

        // Part 4h-2b-3b: a read never seeds; a tenant whose routes are not provisioned today is said to be so, never shown as configured.
        IReadOnlyList<ApprovalPreviewAssumption> pending = (await readiness.CoverageAsync(today, cancellationToken).ConfigureAwait(false)).Ready
            ? []
            : [ApprovalPreviewAssumptions.NotProvisioned];
        if (stored is null)
        {
            return new ApprovalPreviewView(Potential: true, Assumptions: pending, query.EmployeeId, kind.ToString(), date, zone.Id, Route: null, Levels: [], Escalation: null);
        }

        var route = stored.Route;
        var definition = route.ToDefinition(await PolicyApproverAsync(route, worker, today, cancellationToken).ConfigureAwait(false));

        // A specific user with their employee record, so the worker named as one is in conflict (RN-201 (1)) and a manager named as one counts once.
        List<RouteLevel> levels = [];
        foreach (var level in definition.Levels)
        {
            levels.Add(level.Approver.SpecificUser is { User: { } user }
                ? level with { Approver = new ApproverSpec(ApproverKind.SpecificUser, new Party(user, await members.GetEmployeeAsync(user, cancellationToken).ConfigureAwait(false))) }
                : level);
        }

        var chart = await ChartAsync(worker, now, levels.Count + 2, cancellationToken).ConfigureAwait(false);
        var approval = await organization.GetApprovalPoliciesAsync(worker, today, cancellationToken).ConfigureAwait(false);
        var context = new RouteContext(new ConflictSet(worker, Party.OfEmployee(worker)), chart, ApprovalRoute.RequireDistinctApprovers(approval));
        var frozen = ApprovalRoutes.Freeze(new RouteDefinition(levels, definition.Escalation), NoFacts, context);

        var employees = frozen.Levels
            .Where(static level => level.Assignment.Kind != ApproverKind.SpecificUser && level.Assignment.Approver?.Employee is not null)
            .Select(static level => level.Assignment.Approver!.Value.Employee!.Value)
            .Distinct()
            .ToList();
        var employeeNames = employees.Count == 0
            ? new Dictionary<EmployeeId, string>()
            : await organization.GetEmployeeDisplayNamesAsync(employees, cancellationToken).ConfigureAwait(false);
        var users = frozen.Levels.Select(static level => level.Assignment.Approver?.User).OfType<UserId>().Distinct().ToList();
        var userNames = users.Count == 0 ? new Dictionary<UserId, TenantMember>() : await members.FindManyAsync(users, cancellationToken).ConfigureAwait(false);

        var after = ApprovalRouteRules.ActivatesOptional(route);
        List<ApprovalPreviewLevel> preview =
            [.. route.Levels.Zip(frozen.Levels, (configured, resolved) => new ApprovalPreviewLevel(ApprovalRouteRules.Wire(configured), configured.When is not null, Approver(resolved.Assignment)))];
        return new ApprovalPreviewView(
            Potential: true,
            [.. pending, .. ApprovalPreviewAssumptions.Of(preview, after, distinctProvisional: approval is null)],
            query.EmployeeId,
            kind.ToString(),
            date,
            zone.Id,
            new ApprovalPreviewRoute(
                stored.Id,
                stored.Version,
                stored.Scope.ToString(),
                stored.ScopeId,
                ApprovalDelegationRules.Text(stored.ValidFrom),
                stored.ValidTo is { } end ? ApprovalDelegationRules.Text(end) : null,
                after,
                after ? ApprovalRouteRules.CutoverNote : null),
            preview,
            ApprovalRouteRules.Wire(route.Escalation));

        ApprovalPreviewApprover Approver(Assignment assignment)
        {
            var party = assignment.Approver;
            var name = party switch
            {
                { User: { } user } when userNames.TryGetValue(user, out var member) => member.DisplayName,
                { Employee: { } employee } when employeeNames.TryGetValue(employee, out var display) => display,
                _ => null,
            };
            return new ApprovalPreviewApprover(assignment.Kind.ToString(), party?.Employee?.Value, party?.User?.Value, name);
        }
    }

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id en tu alcance.");

    // RN-161: the reference of PunchCorrection is what Correction.employee_request_approver says today, with the criterion of 19h (ApprovalRoute.FirstLevel):
    // the direct manager when it says direct_manager, HR of the scope otherwise, also when the worker has no policy.
    private async Task<ApproverSpec?> PolicyApproverAsync(RouteConfiguration route, EmployeeId worker, LocalDate today, CancellationToken cancellationToken)
    {
        if (!route.Levels.Any(static level => level.Assignee == LevelAssignee.PolicyReference))
        {
            return null;
        }

        var policies = await organization.GetCorrectionPoliciesAsync(worker, today, cancellationToken).ConfigureAwait(false);
        return new ApproverSpec(
            string.Equals(policies?.EmployeeRequestApprover, ApprovalRoute.DirectManagerPolicy, StringComparison.Ordinal) ? ApproverKind.DirectManager : ApproverKind.HrOfScope);
    }

    // The chain of direct managers in force now, from the worker up: at most hops links, enough for every level to climb past the ones it may not take
    // (the worker in a cycle, and with require_distinct_approvers the approvers of the levels before it); a cycle or the top of the chart ends it (A-2: HR).
    private async Task<OrgChart> ChartAsync(EmployeeId worker, Instant now, int hops, CancellationToken cancellationToken)
    {
        Dictionary<EmployeeId, EmployeeId> managers = [];
        HashSet<EmployeeId> seen = [worker];
        var current = worker;
        for (var hop = 0; hop < hops && await organization.GetDirectManagerAsync(current, now, cancellationToken).ConfigureAwait(false) is { } manager; hop++)
        {
            managers[current] = manager;
            if (!seen.Add(manager))
            {
                break;
            }

            current = manager;
        }

        return new OrgChart(managers);
    }
}
