using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The values of the policies that the punch path reads (BLK-F1-006; <see cref="PunchPolicies"/>), each one by the hierarchy of RN-220 from the values
/// already read at the levels of the worker, or the default of 03 §12.3. Read with <c>Verification.rule_id</c>, so the context of a punch reads the values
/// once.
/// </summary>
internal static class PunchPolicyValues
{
    private static readonly PolicyDefinition DuplicateWindow = Definition(PolicyArea.Attendance, "duplicate_window_seconds");

    private static readonly PolicyDefinition ClockSkewThreshold = Definition(PolicyArea.Verification, "clock_skew_threshold_seconds");

    private static readonly PolicyDefinition ReviewMinSeverity = Definition(PolicyArea.Verification, "review_min_severity");

    private static readonly PolicyDefinition RiskScoreThreshold = Definition(PolicyArea.Verification, "risk_score_threshold");

    private static readonly PolicyDefinition MissingClockOutGrace = Definition(PolicyArea.Attendance, "missing_clockout_grace_hours");

    private static readonly PolicyDefinition OpenWorkdayMax = Definition(PolicyArea.Attendance, "open_workday_max_hours");

    private static readonly PolicyDefinition OfflineMaxWindow = Definition(PolicyArea.Verification, "offline_max_window_hours");

    private static readonly PolicyDefinition MaxAccuracy = Definition(PolicyArea.Verification, "max_accuracy_m");

    private static readonly PolicyDefinition Margin = Definition(PolicyArea.Verification, "margin_m");

    private static readonly PolicyDefinition ImpossibleTravel = Definition(PolicyArea.Verification, "impossible_travel_kmh");

    /// <summary>The keys the context of a punch reads: these ten and the rule of verification.</summary>
    public static IReadOnlyCollection<PolicyKey> Keys { get; } =
    [
        DuplicateWindow.Key, ClockSkewThreshold.Key, ReviewMinSeverity.Key, RiskScoreThreshold.Key, MissingClockOutGrace.Key, OpenWorkdayMax.Key,
        OfflineMaxWindow.Key, MaxAccuracy.Key, Margin.Key, ImpossibleTravel.Key, PolicyCatalog.VerificationRule,
    ];

    /// <summary>The ten values for the worker of <paramref name="placement"/> on <paramref name="day"/>.</summary>
    /// <param name="candidates">The values of the tenant in force that day at the levels of the worker, by key.</param>
    /// <param name="placement">Where the worker is that day.</param>
    /// <param name="day">The day.</param>
    public static PunchPolicies Resolve(IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates, PolicyPlacement placement, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);
        JsonElement Value(PolicyDefinition definition) => PolicyResolution.Resolve(
                candidates.TryGetValue(definition.Key.ToString(), out var found) ? found : [],
                placement,
                day,
                EffectivePolicyValue.FromDefault(definition.Default!.Value))
            .Value;

        // A value is checked against the kind of its key when it is saved (5d-1): a whole number in its range, or one of the choices.
        return new PunchPolicies(
            Duration.FromSeconds(Value(DuplicateWindow).GetInt64()),
            Duration.FromSeconds(Value(ClockSkewThreshold).GetInt64()),
            Value(ReviewMinSeverity).GetString()!,
            Value(RiskScoreThreshold).GetInt32(),
            Duration.FromHours(Value(MissingClockOutGrace).GetInt64()),
            Duration.FromHours(Value(OpenWorkdayMax).GetInt64()),
            Duration.FromHours(Value(OfflineMaxWindow).GetInt64()),
            Value(MaxAccuracy).GetInt32(),
            Value(Margin).GetInt32(),
            Value(ImpossibleTravel).GetInt32());
    }

    private static PolicyDefinition Definition(PolicyArea area, string name) =>
        PolicyCatalog.Find(area, name) is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException($"The catalogue of 03 §12.3 has no default for {area}.{name}.");
}
