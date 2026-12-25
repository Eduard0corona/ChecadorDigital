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
/// <param name="Configured">The level as the route says it (06 <c>LevelsJson</c>), with its threshold when it is conditional.</param>
/// <param name="Approver">Who it would reach if a request were created today.</param>
internal sealed record ApprovalPreviewLevel(ApprovalRouteLevel Configured, ApprovalPreviewApprover Approver);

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
/// <param name="EmployeeId">The worker.</param>
/// <param name="SubjectKind">The kind of request.</param>
/// <param name="Date">Today in the zone of the tenant (<c>YYYY-MM-DD</c>): the date of creation of a request made now (06: the version in force then).</param>
/// <param name="TimeZone">The zone of the tenant that gives <paramref name="Date"/>.</param>
/// <param name="Route">The version that applies, or null when none does (a flow would not open, part 4i).</param>
/// <param name="Levels">Its levels in order, each with who it would reach; empty without a route.</param>
/// <param name="Escalation">Its escalation or its notice; null without a route.</param>
internal sealed record ApprovalPreviewView(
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
/// §2.3, SEC-003). It writes nothing and logs nothing.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (161 to 163 of the note): the requester is the worker; a conditional level is shown with its threshold and resolved as if it applied
/// (the facts of a request that does not exist are unknown, and <see cref="RouteThreshold.HoldsFor"/> gives the level when the fact is missing); the
/// reference of <c>PunchCorrection</c> reads <c>Correction.employee_request_approver</c> of today, as 19h; <c>require_distinct_approvers</c> is taken as
/// <c>true</c>, the value of the catalogue, until part 4i reads it from <c>Organization.Contracts</c>; delegations are not applied (part 4c-2).
/// </remarks>
internal sealed class GetApprovalPreviewHandler(
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    ITenantMembers members,
    ApprovalRouteCatalog catalog,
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
        if (stored is null)
        {
            return new ApprovalPreviewView(query.EmployeeId, kind.ToString(), date, zone.Id, Route: null, Levels: [], Escalation: null);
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
        var context = new RouteContext(new ConflictSet(worker, Party.OfEmployee(worker)), chart, RequireDistinctApprovers: true);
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
        return new ApprovalPreviewView(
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
            [.. route.Levels.Zip(frozen.Levels, (configured, resolved) => new ApprovalPreviewLevel(ApprovalRouteRules.Wire(configured), Approver(resolved.Assignment)))],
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
