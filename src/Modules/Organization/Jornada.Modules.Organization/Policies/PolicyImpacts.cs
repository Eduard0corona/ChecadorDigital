using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>Whom a new value of a key at a level would reach from its first day, counted before it is saved (07 <c>POST /policies/impact</c>).</summary>
/// <param name="Scope">The scope of the caller for <c>Policy.Configure</c>: the target answers as the <c>PUT</c> that would save the value.</param>
/// <param name="Draft">The key, the level, its target and the first day of the change.</param>
internal sealed record GetPolicyImpactQuery(EmployeeScope Scope, PolicyImpactDraft? Draft) : IQuery<PolicyImpactView>;

internal sealed class GetPolicyImpactValidator : IValidator<GetPolicyImpactQuery>
{
    public IReadOnlyList<Error> Validate(GetPolicyImpactQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [PolicyValueRules.Invalid("body", "Falta el cambio: la política, la clave, el nivel, su destino y el primer día.")];
        }

        List<Error> errors = [];
        if (PolicyValueRules.Area(draft.Policy) is null)
        {
            errors.Add(PolicyValueRules.Invalid("policy", $"La política es una de: {string.Join(", ", Enum.GetNames<PolicyArea>())}."));
        }
        else if (draft.Key is null || PolicyCatalog.Find(draft.Policy!, draft.Key) is null)
        {
            errors.Add(PolicyValueRules.Invalid("key", "La clave debe ser una clave de esa política."));
        }

        PolicyValueRules.ScopeErrors(errors, draft.ScopeType, draft.ScopeId, required: true);
        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(PolicyValueRules.Invalid("validFrom", "Falta el primer día del cambio, en formato aaaa-mm-dd."));
        }

        return errors;
    }
}

/// <summary>
/// RF-ADM-012 CA1 ("afecta a 1,240 trabajadores") for a value of a policy: places, on the first day of the change, the workers its level and target name
/// (<see cref="PolicyPlacements"/>), and resolves the key for each of them (<see cref="PolicyResolution"/>, RN-220) with the values of the tenant in force
/// that day plus the new one, which replaces the value of its own level and target. Counts where the new one would win, where a more specific value would
/// keep the key, and where it would win only by the tie-break. A count, never who they are; nothing is saved, audited or published.
/// </summary>
internal sealed class GetPolicyImpactHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<GetPolicyImpactQuery, PolicyImpactView>
{
    /// <summary>The id of the value that would be saved: no value of the tenant has the empty id.</summary>
    private static readonly Guid Proposed = Guid.Empty;

    public async Task<Result<PolicyImpactView>> Handle(GetPolicyImpactQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var draft = query.Draft!;
        var policy = draft.Policy!;
        var key = draft.Key!;
        var scopeType = draft.ScopeType!;
        var level = PolicyValueRules.Level(scopeType)!.Value;
        var scopeId = level == PolicyScopeType.Tenant ? null : draft.ScopeId;
        var day = EmployeeRules.Date(draft.ValidFrom)!.Value;
        if (await PolicyValueRules.TargetErrorAsync(context, scopeFilter, query.Scope, scopeType, scopeId, cancellationToken).ConfigureAwait(false) is { } target)
        {
            return target;
        }

        var proposed = new PolicyValueCandidate(Proposed, level, scopeId, PolicyValueRules.NullValue, day, null);
        var candidates = await CandidatesAsync(policy, key, scopeType, scopeId, day, cancellationToken).ConfigureAwait(false);
        candidates.Add(proposed);
        var placements = await PolicyPlacements.LoadAsync(context, Named(level, scopeId, day), day, cancellationToken).ConfigureAwait(false);
        int employees = 0, overridden = 0, ambiguous = 0;
        foreach (var placement in placements.Where(placement => PolicyResolution.Reaches(proposed, placement)))
        {
            // Who wins does not depend on the values: the default stands for whatever is below the tenant (the platform or the law).
            var effective = PolicyResolution.Resolve(candidates, placement, day, EffectivePolicyValue.FromDefault(PolicyValueRules.NullValue));
            if (effective.ValueId != Proposed)
            {
                overridden++;
                continue;
            }

            employees++;
            if (effective.Ambiguous)
            {
                ambiguous++;
            }
        }

        return new PolicyImpactView(policy, key, scopeType, scopeId, EmployeeRules.Text(day.ToDateOnly()), employees, overridden, ambiguous);
    }

    /// <summary>
    /// The workers the level and target may name on the day, to place: the whole organization, the relations of the employer, the adscriptions to the work
    /// site, the members of the team or of the group, or the worker. The placement and <see cref="PolicyResolution.Reaches"/> settle it.
    /// </summary>
    private IQueryable<Guid> Named(PolicyScopeType level, Guid? scopeId, LocalDate day)
    {
        var today = day.ToDateOnly();
        var id = scopeId.GetValueOrDefault();
        return level switch
        {
            PolicyScopeType.Employer => context.Employments
                .Where(row => row.EmployerId == id && row.HireDate <= today && (row.TerminationDate == null || today <= row.TerminationDate))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.WorkSite => context.EmployeeAssignments
                .Where(row => row.WorkSiteId == id && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.Team => context.TeamMemberships
                .Where(row => row.TeamId == id && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.PolicyGroup => context.PolicyGroupMemberships
                .Where(row => row.PolicyGroupId == id && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.Employee => context.Employees.Where(row => row.Id == id).Select(static row => row.Id),
            _ => context.Employees.Select(static row => row.Id),
        };
    }

    /// <summary>
    /// The values of the key in force on the day at every level, except the one of the level and target of the change: saving it closes that one on the
    /// first day of the new one. Only where each one is, not what it says.
    /// </summary>
    private async Task<List<PolicyValueCandidate>> CandidatesAsync(
        string policy, string key, string scopeType, Guid? scopeId, LocalDate day, CancellationToken cancellationToken)
    {
        var today = day.ToDateOnly();
        var rows = await context.PolicyValues.AsNoTracking()
            .Where(row => row.Policy == policy && row.Key == key && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .Select(static row => new { row.Id, row.ScopeType, row.ScopeId, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return
        [
            .. rows
                .Where(row => row.ScopeType != scopeType || row.ScopeId != scopeId)
                .Select(static row => new PolicyValueCandidate(
                    row.Id,
                    Enum.Parse<PolicyScopeType>(row.ScopeType),
                    row.ScopeId,
                    PolicyValueRules.NullValue,
                    LocalDate.FromDateOnly(row.ValidFrom),
                    row.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null)),
        ];
    }
}
