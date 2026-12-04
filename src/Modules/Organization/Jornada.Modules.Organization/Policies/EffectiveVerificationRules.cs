using System.Text.Json;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The rule of verification of a worker on a day (RF-VER-010, RN-220): <c>Verification.rule_id</c> resolved by the hierarchy like any other key, then the
/// rule it names with its version, or the rule by default of the platform (02 §4.1; PRV-016, PRV-037) when no level of the tenant names one.
/// </summary>
internal static class EffectiveVerificationRules
{
    /// <summary>Resolves the rule of the worker of <paramref name="placement"/> on <paramref name="day"/>.</summary>
    /// <exception cref="InvalidOperationException">
    /// The value names a rule that is not there or whose expression no longer reads. Neither can happen by construction: a value names an existing and
    /// active rule when it is saved (5d-1), a rule is never deleted and its expression is checked when it is saved (5b). Silently taking the default
    /// instead would loosen the verification a tenant configured, so it fails loudly.
    /// </exception>
    public static async Task<EffectiveVerificationRule> ResolveAsync(
        OrganizationDbContext context, PolicyPlacement placement, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(placement);
        var key = PolicyCatalog.VerificationRule;
        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, day, key.Area, key.Name, cancellationToken).ConfigureAwait(false);
        return await ResolveAsync(context, placement, day, candidates, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Resolves the rule from <paramref name="candidates"/>, the values already read at the levels of <paramref name="placement"/> on <paramref name="day"/>.</summary>
    /// <exception cref="InvalidOperationException">As the other overload.</exception>
    public static async Task<EffectiveVerificationRule> ResolveAsync(
        OrganizationDbContext context,
        PolicyPlacement placement,
        LocalDate day,
        IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(candidates);
        var key = PolicyCatalog.VerificationRule;
        var effective = PolicyResolution.Resolve(
            candidates.TryGetValue(key.ToString(), out var found) ? found : [],
            placement,
            day,
            EffectivePolicyValue.FromDefault(PolicyValueRules.NullValue));
        if (effective.Value.ValueKind != JsonValueKind.String)
        {
            // No level names a rule: the default of the platform.
            return new EffectiveVerificationRule(null, null, Level(effective.Origin), effective.ScopeId, effective.Ambiguous, DefaultVerificationRule.Definition);
        }

        var ruleId = Guid.ParseExact(effective.Value.GetString()!, "D");
        var rule = await context.VerificationRules.AsNoTracking()
            .Where(row => row.Id == ruleId)
            .Select(static row => new { row.Version, row.ExpressionJson })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The value {effective.ValueId} of Verification.rule_id names a rule of verification that does not exist.");
        var definition = VerificationRuleJson.Parse(rule.ExpressionJson).Definition
            ?? throw new InvalidOperationException($"The rule of verification {ruleId} no longer reads as a rule.");
        return new EffectiveVerificationRule(ruleId, rule.Version, Level(effective.Origin), effective.ScopeId, effective.Ambiguous, definition);
    }

    /// <summary>The level of the tenant that sets the key, as other modules read it; none for the default of the platform.</summary>
    private static PolicyValueScope? Level(PolicyOrigin origin) => origin switch
    {
        PolicyOrigin.Tenant => PolicyValueScope.Tenant,
        PolicyOrigin.Employer => PolicyValueScope.Employer,
        PolicyOrigin.WorkSite => PolicyValueScope.WorkSite,
        PolicyOrigin.Team => PolicyValueScope.Team,
        PolicyOrigin.PolicyGroup => PolicyValueScope.PolicyGroup,
        PolicyOrigin.Employee => PolicyValueScope.Employee,
        _ => null,
    };
}
