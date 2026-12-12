using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Organization.Domain.Policies;

/// <summary>A value of one key at one level, with its period (06 ENT-PolicyValue), as the resolution reads it.</summary>
/// <param name="Id">The value.</param>
/// <param name="ScopeType">The level.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; null for the whole organization.</param>
/// <param name="Value">The value.</param>
/// <param name="ValidFrom">The first day it applies.</param>
/// <param name="ValidTo">The first day it no longer applies; null while it has no end.</param>
internal sealed record PolicyValueCandidate(Guid Id, PolicyScopeType ScopeType, Guid? ScopeId, JsonElement Value, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether it applies on <paramref name="date"/> (half-open period, RN-222).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>A policy group a worker is a member of on a date, with its priority (06 ENT-PolicyGroup).</summary>
/// <param name="GroupId">The group.</param>
/// <param name="Priority">Its priority: the higher one wins (RN-220).</param>
internal sealed record PolicyGroupRank(Guid GroupId, int Priority);

/// <summary>Where a worker is on a date, as far as RN-220 needs it: each level a value can name.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="EmployerId">The employer of their labour relation that day.</param>
/// <param name="WorkSiteId">The work site of their adscription that day.</param>
/// <param name="TeamIds">The teams they are a member of that day (D38: several at once).</param>
/// <param name="Groups">The policy groups they are a member of that day, with their priority.</param>
internal sealed record PolicyPlacement(
    Guid EmployeeId,
    Guid EmployerId,
    Guid WorkSiteId,
    IReadOnlyCollection<Guid> TeamIds,
    IReadOnlyCollection<PolicyGroupRank> Groups)
{
    /// <summary>
    /// Nobody in particular: no worker, employer, work site, team nor group, so only the values of the tenant reach it (the level of the tenant of RN-220,
    /// for a person without a labour relation in force). <see cref="Guid.Empty"/> is the id of no row.
    /// </summary>
    public static PolicyPlacement Nobody { get; } = new(Guid.Empty, Guid.Empty, Guid.Empty, [], []);
}

/// <summary>The value of a key for a worker on a date, and where it comes from (RN-220).</summary>
/// <param name="Value">The value.</param>
/// <param name="Origin">The level that sets it, the default of the platform or the law.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker that sets it; null for the organization, the default and the law.</param>
/// <param name="ValueId">The value of the tenant that applies (06 ENT-PolicyValue, for reproducibility, RN-222); null for the default and the law.</param>
/// <param name="Ambiguous">
/// Whether it won among several teams, or several groups with the same priority, by the tie-break and not by a level or a priority: "alerta de
/// configuración ambigua" (RN-220).
/// </param>
internal sealed record EffectivePolicyValue(JsonElement Value, PolicyOrigin Origin, Guid? ScopeId, Guid? ValueId, bool Ambiguous)
{
    /// <summary>The first level of a key without a legal parameter: the default of the platform (03 §12.3).</summary>
    public static EffectivePolicyValue FromDefault(JsonElement value) => new(value, PolicyOrigin.Default, null, null, false);

    /// <summary>The first level of an improvement of a legal parameter: the legal value in force (RN-220, <c>Plataforma/Ley (L.*)</c>).</summary>
    public static EffectivePolicyValue FromLaw(JsonElement value) => new(value, PolicyOrigin.Law, null, null, false);
}

/// <summary>RN-220: the value of one key for a worker on a date, from the values of the tenant at each level.</summary>
internal static class PolicyResolution
{
    /// <summary>
    /// The value of the most specific level that sets the key for the worker on <paramref name="date"/>:
    /// <c>Plataforma/Ley → Tenant → Employer → WorkSite → Team → PolicyGroup → Employee</c>, key by key and never a whole policy at once (RN-220).
    /// <list type="bullet">
    /// <item>Among the values of several policy groups of the worker, the group with the highest priority wins; on the same priority, the group with the
    /// lowest id (in its text order), flagged as ambiguous (RN-220).</item>
    /// <item><c>SUPUESTO:</c> among the values of several teams of the worker (D38), which RN-220 does not order, the team with the lowest id wins, flagged
    /// as ambiguous like two groups with the same priority.</item>
    /// <item>A level and a target have one value in force on a day (the saving closes the previous one); if two were, the one that started last wins.</item>
    /// </list>
    /// </summary>
    /// <param name="candidates">The values of the key; those of other levels, of other targets or not in force on the date are ignored.</param>
    /// <param name="placement">Where the worker is on the date.</param>
    /// <param name="date">The day.</param>
    /// <param name="baseline">The value without any level of the tenant: the default of the platform, or the law for an improvement of a legal parameter.</param>
    public static EffectivePolicyValue Resolve(
        IEnumerable<PolicyValueCandidate> candidates,
        PolicyPlacement placement,
        LocalDate date,
        EffectivePolicyValue baseline)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(baseline);
        var applicable = candidates.Where(candidate => candidate.Covers(date) && Reaches(candidate, placement)).ToList();
        if (applicable.Count == 0)
        {
            return baseline;
        }

        var level = applicable.Max(static candidate => candidate.ScopeType);
        var priorities = placement.Groups
            .GroupBy(static group => group.GroupId)
            .ToDictionary(static group => group.Key, static group => group.Max(static rank => rank.Priority));
        var ranked = applicable.Where(candidate => candidate.ScopeType == level)
            .OrderByDescending(candidate => level == PolicyScopeType.PolicyGroup ? priorities[candidate.ScopeId!.Value] : 0)
            .ThenBy(static candidate => candidate.ScopeId)
            .ThenByDescending(static candidate => candidate.ValidFrom)
            .ToList();
        var winner = ranked[0];
        var ambiguous = ranked.Skip(1).Any(other => other.ScopeId != winner.ScopeId
            && (level != PolicyScopeType.PolicyGroup || priorities[other.ScopeId!.Value] == priorities[winner.ScopeId!.Value]));
        return new EffectivePolicyValue(winner.Value, Origin(level), winner.ScopeId, winner.Id, ambiguous);
    }

    private static PolicyOrigin Origin(PolicyScopeType level) => level switch
    {
        PolicyScopeType.Tenant => PolicyOrigin.Tenant,
        PolicyScopeType.Employer => PolicyOrigin.Employer,
        PolicyScopeType.WorkSite => PolicyOrigin.WorkSite,
        PolicyScopeType.Team => PolicyOrigin.Team,
        PolicyScopeType.PolicyGroup => PolicyOrigin.PolicyGroup,
        PolicyScopeType.Employee => PolicyOrigin.Employee,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown level."),
    };

    /// <summary>
    /// Whether the level and the target of <paramref name="candidate"/> name the worker of <paramref name="placement"/>: the whole organization, their
    /// employer, their work site, one of their teams, one of their groups or themselves. Its period is not looked at.
    /// </summary>
    public static bool Reaches(PolicyValueCandidate candidate, PolicyPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(placement);
        return candidate.ScopeType switch
        {
            PolicyScopeType.Tenant => candidate.ScopeId is null,
            PolicyScopeType.Employer => candidate.ScopeId == placement.EmployerId,
            PolicyScopeType.WorkSite => candidate.ScopeId == placement.WorkSiteId,
            PolicyScopeType.Team => candidate.ScopeId is { } team && placement.TeamIds.Contains(team),
            PolicyScopeType.PolicyGroup => candidate.ScopeId is { } group && placement.Groups.Any(rank => rank.GroupId == group),
            PolicyScopeType.Employee => candidate.ScopeId == placement.EmployeeId,
            _ => false,
        };
    }
}
