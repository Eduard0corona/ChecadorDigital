using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The values of the <c>Approval</c> policies that the approvals read (BLK-F2-004 part 4i-2b; <see cref="ApprovalPolicies"/>), each one by the hierarchy of
/// RN-220 from the values already read at the levels of the worker, or the default of 03 §12.3, as <see cref="CorrectionPolicyValues"/> does.
/// </summary>
internal static class ApprovalPolicyValues
{
    private static readonly PolicyDefinition RequireDistinctApprovers =
        PolicyCatalog.Find(PolicyArea.Approval, "require_distinct_approvers") is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException("The catalogue of 03 §12.3 has no default for Approval.require_distinct_approvers.");

    private static readonly PolicyDefinition FallbackBusinessHours =
        PolicyCatalog.Find(PolicyArea.Approval, "fallback_business_hours") is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException("The catalogue of 03 §12.3 has no default for Approval.fallback_business_hours.");

    /// <summary>The keys the approvals read.</summary>
    public static IReadOnlyCollection<PolicyKey> Keys { get; } = [RequireDistinctApprovers.Key];

    /// <summary>The key of the fallback of RN-203 (part 4j-2), read on its own: only the calendar of whoever a step waits for reads it.</summary>
    public static IReadOnlyCollection<PolicyKey> FallbackKeys { get; } = [FallbackBusinessHours.Key];

    /// <summary>The values for the worker of <paramref name="placement"/> on <paramref name="day"/>.</summary>
    /// <param name="candidates">The values of the tenant in force that day at the levels of the worker, by key.</param>
    /// <param name="placement">Where the worker is that day.</param>
    /// <param name="day">The day.</param>
    public static ApprovalPolicies Resolve(IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates, PolicyPlacement placement, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);

        // A value is checked against the kind of its key when it is saved (5d-1): a flag. Its org.PolicyValue goes with it (part 4i-3a).
        var effective = PolicyResolution.Resolve(
            candidates.TryGetValue(RequireDistinctApprovers.Key.ToString(), out var found) ? found : [],
            placement,
            day,
            EffectivePolicyValue.FromDefault(RequireDistinctApprovers.Default!.Value));
        return new ApprovalPolicies(effective.Value.GetBoolean(), effective.ValueId);
    }

    /// <summary>
    /// <c>Approval.fallback_business_hours</c> for <paramref name="placement"/> on <paramref name="day"/> (RN-220), or the default of 03 §12.3; with
    /// <see cref="PolicyPlacement.Nobody"/>, only the value of the level <c>Tenant</c>.
    /// </summary>
    /// <param name="candidates">The values of the tenant in force that day at the levels of <paramref name="placement"/>, by key.</param>
    /// <param name="placement">Where the approver is that day, or nobody in particular.</param>
    /// <param name="day">The day.</param>
    /// <exception cref="InvalidOperationException">A value kept that is not of the kind of the key: it fails closed, never a guessed calendar.</exception>
    public static FallbackBusinessHours ResolveFallback(IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates, PolicyPlacement placement, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);

        // A value is checked against the kind of its key when it is saved (5d-1); one that does not read now was damaged after, and is not guessed.
        var effective = PolicyResolution.Resolve(
            candidates.TryGetValue(FallbackBusinessHours.Key.ToString(), out var found) ? found : [],
            placement,
            day,
            EffectivePolicyValue.FromDefault(FallbackBusinessHours.Default!.Value));
        var shape = BusinessHoursKind.Read(effective.Value)
            ?? throw new InvalidOperationException("The value of Approval.fallback_business_hours in force is not of the kind of its key.");
        return new FallbackBusinessHours(
            shape.Days,
            shape.Hours.Start,
            shape.Hours.End,
            [.. shape.Breaks.Select(static pause => new FallbackBreak(pause.Start, pause.End))],
            effective.ValueId);
    }
}
