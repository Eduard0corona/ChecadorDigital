using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>The effective policy of a worker on a day, key by key with its origin (07 <c>GET /employees/{employeeId}/effective-policy</c>, RN-220).</summary>
/// <param name="Scope">The scope of the caller for <c>Organization.Manage</c>: a worker out of it is 404, as one that does not exist (07 §1.3).</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Date">The day, ISO; today in the zone of reference when absent.</param>
/// <param name="Policy">Only the keys of this policy (<c>Attendance</c>…).</param>
internal sealed record GetEffectivePolicyQuery(EmployeeScope Scope, Guid EmployeeId, string? Date, string? Policy) : IQuery<EffectivePolicyView>;

/// <summary>The effective policy of a worker on a day (RF-ADM-012 CA2: "aplica la del grupo de mayor prioridad y la vista lo explica").</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Date">The day.</param>
/// <param name="Items">Every key of the catalogue (or of the asked policy), in the order of the catalogue.</param>
internal sealed record EffectivePolicyView(Guid EmployeeId, string Date, IReadOnlyList<EffectivePolicyItem> Items);

/// <summary>The value of one key for the worker on the day and where it comes from.</summary>
/// <param name="Policy">The policy of the key.</param>
/// <param name="Key">The key inside its policy.</param>
/// <param name="Value">The value; <c>null</c> where the key takes it (no rule of verification of the tenant: the default rule of the platform).</param>
/// <param name="Origin">
/// <c>Default</c> (the platform, 03 §12.3), <c>Law</c> (the legal parameter in force), or the level of the tenant that sets it: <c>Tenant</c>,
/// <c>Employer</c>, <c>WorkSite</c>, <c>Team</c>, <c>PolicyGroup</c> or <c>Employee</c>.
/// </param>
/// <param name="ScopeId">The employer, work site, team, group or worker that sets it; null for the other origins.</param>
/// <param name="PolicyValueId">The value of the tenant that applies (06 ENT-PolicyValue); null for the default and the law.</param>
/// <param name="LegalParameterId">The version of the legal parameter that applies (01 §5, RN-222); null for the other origins.</param>
/// <param name="Ambiguous">
/// Whether it won among several teams, or among several groups of the same priority, by the lowest id and not by a level or a priority: the "alerta de
/// configuración ambigua" of RN-220.
/// </param>
/// <param name="SupersededPolicyValueId">
/// The value of the tenant that would apply but is below the law in force on the day (a later reform, RN-221): the law applies instead, and this says
/// which value it replaces. Null when the law does not replace a value.
/// </param>
internal sealed record EffectivePolicyItem(
    string Policy,
    string Key,
    JsonElement Value,
    string Origin,
    Guid? ScopeId,
    Guid? PolicyValueId,
    Guid? LegalParameterId,
    bool Ambiguous,
    Guid? SupersededPolicyValueId);

internal sealed class GetEffectivePolicyValidator : IValidator<GetEffectivePolicyQuery>
{
    public IReadOnlyList<Error> Validate(GetEffectivePolicyQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Date is not null && EmployeeRules.Date(instance.Date) is null)
        {
            errors.Add(PolicyValueRules.Invalid("date", "La fecha va en formato aaaa-mm-dd."));
        }

        if (instance.Policy is not null && PolicyValueRules.Area(instance.Policy) is null)
        {
            errors.Add(PolicyValueRules.Invalid("policy", $"La política es una de: {string.Join(", ", Enum.GetNames<PolicyArea>())}."));
        }

        return errors;
    }
}

/// <summary>
/// RN-220 for one worker on one day: where they are (the employer of their labour relation, the work site of their adscription, their teams and their
/// groups with their priorities), the values of the tenant in force that day at those levels, and, key by key, the most specific one over the default of
/// the platform or the law (<see cref="PolicyResolution"/>). An improvement of a legal parameter never gives less than the law of the day: a value that
/// was an improvement on its first day and is below a later reform (44 hours in 2026, 40 hours from 2030) gives the law (RN-221).
/// </summary>
internal sealed class GetEffectivePolicyHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    ILegalParameters legalParameters,
    ILegalImprovements legalImprovements,
    IClock clock) : IQueryHandler<GetEffectivePolicyQuery, EffectivePolicyView>
{
    public async Task<Result<EffectivePolicyView>> Handle(GetEffectivePolicyQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var day = query.Date is null ? clock.GetCurrentInstant().InZone(AssignedRolesReader.ValidityZone).Date : EmployeeRules.Date(query.Date)!.Value;
        var area = PolicyValueRules.Area(query.Policy);
        if (!await context.Employees.AsNoTracking().AnyAsync(row => row.Id == query.EmployeeId, cancellationToken).ConfigureAwait(false)
            || !await query.Scope.IncludesAsync(EmployeeId.From(query.EmployeeId), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        var placement = await PlacementAsync(query.EmployeeId, day, cancellationToken).ConfigureAwait(false);
        if (placement is null)
        {
            return PolicyValueRules.Invalid("date", "El trabajador no tiene relación laboral y adscripción vigentes ese día.");
        }

        var definitions = PolicyCatalog.All.Where(definition => area is null || definition.Key.Area == area).ToList();
        var candidates = await CandidatesAsync(placement, day, area, cancellationToken).ConfigureAwait(false);
        List<EffectivePolicyItem> items = [];
        foreach (var definition in definitions)
        {
            var mine = candidates.TryGetValue(definition.Key.ToString(), out var found) ? found : [];
            items.Add(await ItemAsync(definition, mine, placement, day, cancellationToken).ConfigureAwait(false));
        }

        return new EffectivePolicyView(query.EmployeeId, EmployeeRules.Text(day.ToDateOnly()), items);
    }

    /// <summary>The value of one key: the most specific level over the default or the law, and never below the law of the day.</summary>
    private async Task<EffectivePolicyItem> ItemAsync(
        PolicyDefinition definition, IReadOnlyList<PolicyValueCandidate> candidates, PolicyPlacement placement, LocalDate day, CancellationToken cancellationToken)
    {
        if (definition.Kind is not LegalImprovementKind improvement)
        {
            var resolved = PolicyResolution.Resolve(candidates, placement, day, EffectivePolicyValue.FromDefault(definition.Default ?? Null));
            return Item(definition, resolved, legalParameterId: null, superseded: null);
        }

        var legal = await legalParameters.GetAsync(improvement.LegalKey, day, cancellationToken).ConfigureAwait(false);
        var law = EffectivePolicyValue.FromLaw(legal is null ? Null : legal.Value);
        var effective = PolicyResolution.Resolve(candidates, placement, day, law);
        if (effective.Origin == PolicyOrigin.Law)
        {
            return Item(definition, effective, legal?.ParameterId, superseded: null);
        }

        // A value saved as an improvement of the law of its first day is checked again against the law of this day: a later reform may have passed it.
        var check = await legalImprovements.CheckAsync(improvement.LegalKey, effective.Value, day, cancellationToken).ConfigureAwait(false);
        return check is { Outcome: LegalImprovementOutcome.Accepted, Legal: not null }
            ? Item(definition, effective, legalParameterId: null, superseded: null)
            : Item(definition, law, legal?.ParameterId, superseded: effective.ValueId);
    }

    private static EffectivePolicyItem Item(PolicyDefinition definition, EffectivePolicyValue value, Guid? legalParameterId, Guid? superseded) => new(
        definition.Key.Area.ToString(),
        definition.Key.Name,
        value.Value,
        value.Origin.ToString(),
        value.ScopeId,
        value.ValueId,
        legalParameterId,
        value.Ambiguous,
        superseded);

    /// <summary>
    /// Where the worker is on the day: the employer of the labour relation in force (from its hire date to its termination date, both included), the work
    /// site of the adscription in force, the teams and the groups of policies they are a member of. Null when they have no relation or no adscription
    /// that day (not yet hired, or after their termination).
    /// </summary>
    private async Task<PolicyPlacement?> PlacementAsync(Guid employee, LocalDate day, CancellationToken cancellationToken)
    {
        var today = day.ToDateOnly();
        var employer = await context.Employments.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.HireDate <= today && (row.TerminationDate == null || today <= row.TerminationDate))
            .OrderByDescending(static row => row.HireDate)
            .Select(static row => (Guid?)row.EmployerId)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var site = await context.EmployeeAssignments.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .OrderByDescending(static row => row.ValidFrom)
            .Select(static row => (Guid?)row.WorkSiteId)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (employer is null || site is null)
        {
            return null;
        }

        var teams = await context.TeamMemberships.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .Select(static row => row.TeamId)
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var groups = await (
                from membership in context.PolicyGroupMemberships.AsNoTracking()
                join policyGroup in context.PolicyGroups.AsNoTracking() on membership.PolicyGroupId equals policyGroup.Id
                where membership.EmployeeId == employee && membership.ValidFrom <= today && (membership.ValidTo == null || today < membership.ValidTo)
                select new { policyGroup.Id, policyGroup.Priority })
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PolicyPlacement(employee, employer.Value, site.Value, teams, [.. groups.Select(static group => new PolicyGroupRank(group.Id, group.Priority))]);
    }

    /// <summary>The values of the tenant in force on the day at the levels of the worker, by key (<c>Attendance.grace_in_minutes</c>).</summary>
    private async Task<Dictionary<string, List<PolicyValueCandidate>>> CandidatesAsync(
        PolicyPlacement placement, LocalDate day, PolicyArea? area, CancellationToken cancellationToken)
    {
        var today = day.ToDateOnly();
        var tenant = nameof(PolicyScopeType.Tenant);
        var employer = nameof(PolicyScopeType.Employer);
        var workSite = nameof(PolicyScopeType.WorkSite);
        var team = nameof(PolicyScopeType.Team);
        var policyGroup = nameof(PolicyScopeType.PolicyGroup);
        var worker = nameof(PolicyScopeType.Employee);
        var policy = area?.ToString();
        var teams = placement.TeamIds.ToList();
        var groups = placement.Groups.Select(static group => group.GroupId).ToList();
        var rows = await context.PolicyValues.AsNoTracking()
            .Where(row => row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .Where(row => policy == null || row.Policy == policy)
            .Where(row => row.ScopeType == tenant
                || (row.ScopeType == employer && row.ScopeId == placement.EmployerId)
                || (row.ScopeType == workSite && row.ScopeId == placement.WorkSiteId)
                || (row.ScopeType == team && teams.Contains(row.ScopeId!.Value))
                || (row.ScopeType == policyGroup && groups.Contains(row.ScopeId!.Value))
                || (row.ScopeType == worker && row.ScopeId == placement.EmployeeId))
            .Select(static row => new { row.Id, row.Policy, row.Key, row.ScopeType, row.ScopeId, row.ValueJson, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows
            .GroupBy(static row => $"{row.Policy}.{row.Key}", StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => group.Select(static row => new PolicyValueCandidate(
                        row.Id,
                        Enum.Parse<PolicyScopeType>(row.ScopeType),
                        row.ScopeId,
                        Parse(row.ValueJson),
                        LocalDate.FromDateOnly(row.ValidFrom),
                        row.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null))
                    .ToList(),
                StringComparer.Ordinal);
    }

    private static readonly JsonElement Null = Parse("null");

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
