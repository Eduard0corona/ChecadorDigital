using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The values of the three keys of the weekly summary (BLK-F1-028 part 28d-1; <see cref="TimesheetPolicies"/>), each one by the hierarchy of RN-220 from the
/// values already read at the levels of the worker, or the default of 03 §12.3, as <see cref="CorrectionPolicyValues"/> does for the corrections.
/// </summary>
internal static class TimesheetPolicyValues
{
    private static readonly PolicyDefinition Enabled = Definition("weekly_summary_enabled");

    private static readonly PolicyDefinition DelayHours = Definition("summary_delay_hours");

    private static readonly PolicyDefinition ResponseDays = Definition("summary_response_days");

    /// <summary>The three keys the issuing reads.</summary>
    public static IReadOnlyCollection<PolicyKey> Keys { get; } = [Enabled.Key, DelayHours.Key, ResponseDays.Key];

    /// <summary>The three values for the worker of <paramref name="placement"/> on <paramref name="day"/>, with the bound of D37 of the catalogue.</summary>
    /// <param name="candidates">The values of the tenant in force that day at the levels of the worker, by key.</param>
    /// <param name="placement">Where the worker is that day.</param>
    /// <param name="day">The day.</param>
    public static TimesheetPolicies Resolve(IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates, PolicyPlacement placement, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);
        JsonElement Value(PolicyDefinition definition) => PolicyResolution.Resolve(
                candidates.TryGetValue(definition.Key.ToString(), out var found) ? found : [],
                placement,
                day,
                EffectivePolicyValue.FromDefault(definition.Default!.Value))
            .Value;

        // A value is checked against the kind of its key when it is saved (5d-1). The window is the upper bound of summary_delay_hours (D37).
        return new TimesheetPolicies(
            Value(Enabled).GetBoolean(),
            Value(DelayHours).GetInt32(),
            Value(ResponseDays).GetInt32(),
            DelayHours.Kind is WholeNumberKind kind ? kind.Max : throw new InvalidOperationException("Correction.summary_delay_hours is a whole number of hours."));
    }

    private static PolicyDefinition Definition(string name) =>
        PolicyCatalog.Find(PolicyArea.Correction, name) is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException($"The catalogue of 03 §12.3 has no default for Correction.{name}.");
}
