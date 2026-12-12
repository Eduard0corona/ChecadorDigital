using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Domain.Verification;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The warning of RF-ADM-003 CA2 ("Dado un centro sin geocerca y una regla que la exige, entonces se advierte al guardar la regla"; 09 UX-096): the work
/// sites where a rule of verification that asks for the location in the zone is in force without an active geofence. It warns and never refuses: a punch
/// there has no geofence to compare with, so its method gives <c>Indeterminate</c> and the punch goes to review unless another method of its group passes
/// (RN-142, D18).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the work sites a value of <c>Verification.rule_id</c> reaches are those of the workers it applies to (as <c>POST /policies/impact</c>
/// counts them, RN-220), plus the work site itself when the value is of that level, which warns before anyone is assigned there. A value in force today is
/// read today; one that starts later, on its first day. A work site has a geofence when one of its geofences is active: an active geofence always has a
/// version open (10b-1).
/// </remarks>
internal static class RuleGeofenceWarnings
{
    /// <summary>A work site the rule reaches without an active geofence.</summary>
    public const string WorkSiteWithoutGeofence = nameof(WorkSiteWithoutGeofence);

    /// <summary>
    /// Whether <paramref name="rule"/> asks for the geofence in some mode of the day, by default or for some type of punch (<c>Geofence</c> among its
    /// methods, alone or as one way of a group: "QR o geocerca" asks for it too). The free location (<c>FreeLocation</c>) needs no geofence.
    /// </summary>
    public static bool AsksForGeofence(VerificationRuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Enum.GetValues<RuleWorkMode>().Select(rule.For).Any(static mode =>
            mode.Default.Location == LocationRequirement.Geofence
            || mode.ByPunchType.Values.Any(static variant => variant.Location == LocationRequirement.Geofence));
    }

    /// <summary>
    /// The warnings of a value just saved (or repeated) of a key: none unless it is <c>Verification.rule_id</c> and names a rule that asks for the geofence.
    /// </summary>
    public static async Task<IReadOnlyList<RuleWarningView>> ForValueAsync(
        OrganizationDbContext context, PolicyValue value, LocalDate today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(value);
        var key = PolicyCatalog.VerificationRule;
        if (value.Policy != key.Area.ToString() || value.Key != key.Name || RuleOf(value.ValueJson) is not { } ruleId)
        {
            return [];
        }

        var expression = await context.VerificationRules.AsNoTracking().Where(rule => rule.Id == ruleId).Select(static rule => rule.ExpressionJson)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return expression is not null && VerificationRuleJson.Parse(expression).Definition is { } definition && AsksForGeofence(definition)
            ? await ForValuesAsync(context, [value], today, cancellationToken).ConfigureAwait(false)
            : [];
    }

    /// <summary>
    /// The warnings of a rule just saved: the work sites reached by the values of <c>Verification.rule_id</c> that name it, in force today or later. A new
    /// rule has none: nothing names it yet.
    /// </summary>
    public static async Task<IReadOnlyList<RuleWarningView>> ForRuleAsync(
        OrganizationDbContext context, Guid ruleId, VerificationRuleDefinition definition, LocalDate today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(definition);
        if (!AsksForGeofence(definition))
        {
            return [];
        }

        var key = PolicyCatalog.VerificationRule;
        var policy = key.Area.ToString();
        var start = today.ToDateOnly();
        var values = await context.PolicyValues.AsNoTracking()
            .Where(row => row.Policy == policy && row.Key == key.Name && (row.ValidTo == null || row.ValidTo > start))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return await ForValuesAsync(context, [.. values.Where(value => RuleOf(value.ValueJson) == ruleId)], today, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The message of a work site, with its name (configuration, not personal data).</summary>
    public static string Message(string workSite) =>
        $"El centro «{workSite}» no tiene una geocerca activa y esta regla pide la ubicación en la zona: sin otro método que pase, sus marcajes quedarán en revisión.";

    /// <summary>The rule a stored value of <c>Verification.rule_id</c> names, or null for the JSON <c>null</c> (no rule of the tenant).</summary>
    private static Guid? RuleOf(string valueJson)
    {
        var value = PolicyValueRules.Json(valueJson);
        return value.ValueKind == System.Text.Json.JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) ? id : null;
    }

    private static async Task<IReadOnlyList<RuleWarningView>> ForValuesAsync(
        OrganizationDbContext context, IReadOnlyList<PolicyValue> values, LocalDate today, CancellationToken cancellationToken)
    {
        HashSet<Guid> sites = [];
        foreach (var value in values)
        {
            var from = LocalDate.FromDateOnly(value.ValidFrom);
            var day = from > today ? from : today;
            var level = Enum.Parse<PolicyScopeType>(value.ScopeType);
            if (level == PolicyScopeType.WorkSite)
            {
                sites.Add(value.ScopeId!.Value);
            }

            var candidate = new PolicyValueCandidate(value.Id, level, value.ScopeId, PolicyValueRules.NullValue, from, value.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null);
            var candidates = await CandidatesAsync(context, value.Policy, value.Key, day, cancellationToken).ConfigureAwait(false);
            var placements = await PolicyPlacements.LoadAsync(context, PolicyPlacements.Named(context, level, value.ScopeId, day), day, cancellationToken)
                .ConfigureAwait(false);
            foreach (var placement in placements.Where(placement => PolicyResolution.Reaches(candidate, placement)))
            {
                // Only where it wins: a more specific value keeps the worker out of its reach (RN-220).
                if (PolicyResolution.Resolve(candidates, placement, day, EffectivePolicyValue.FromDefault(PolicyValueRules.NullValue)).ValueId == value.Id)
                {
                    sites.Add(placement.WorkSiteId);
                }
            }
        }

        if (sites.Count == 0)
        {
            return [];
        }

        List<Guid> reached = [.. sites];
        var bare = await context.WorkSites.AsNoTracking()
            .Where(site => reached.Contains(site.Id) && site.Status == Active
                && !context.Geofences.Any(geofence => geofence.WorkSiteId == site.Id && geofence.Status == Active))
            .OrderBy(static site => site.Name)
            .ThenBy(static site => site.Id)
            .Select(static site => new { site.Id, site.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. bare.Select(static site => new RuleWarningView(WorkSiteWithoutGeofence, site.Id, site.Name, Message(site.Name)))];
    }

    /// <summary>The values of the key in force on the day at every level, the saved one among them: only where each one is, not what it says.</summary>
    private static async Task<List<PolicyValueCandidate>> CandidatesAsync(
        OrganizationDbContext context, string policy, string key, LocalDate day, CancellationToken cancellationToken)
    {
        var date = day.ToDateOnly();
        var rows = await context.PolicyValues.AsNoTracking()
            .Where(row => row.Policy == policy && row.Key == key && row.ValidFrom <= date && (row.ValidTo == null || date < row.ValidTo))
            .Select(static row => new { row.Id, row.ScopeType, row.ScopeId, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return
        [
            .. rows.Select(static row => new PolicyValueCandidate(
                row.Id,
                Enum.Parse<PolicyScopeType>(row.ScopeType),
                row.ScopeId,
                PolicyValueRules.NullValue,
                LocalDate.FromDateOnly(row.ValidFrom),
                row.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null)),
        ];
    }
}
