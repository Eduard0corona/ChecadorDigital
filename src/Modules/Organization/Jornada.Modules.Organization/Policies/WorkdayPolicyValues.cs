using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The values of the <c>Attendance</c> policies that the calculation of a workday reads (BLK-F1-017; <see cref="WorkdayPolicies"/>), each one by the
/// hierarchy of RN-220 from the values already read at the levels of the worker, or the default of 03 §12.3.
/// </summary>
internal static class WorkdayPolicyValues
{
    private static readonly PolicyDefinition AssociationWindow = Definition(PolicyArea.Attendance, "workday_association_window_minutes");

    private static readonly PolicyDefinition MergeGap = Definition(PolicyArea.Attendance, "segment_merge_gap_hours");

    private static readonly PolicyDefinition MissingClockOutGrace = Definition(PolicyArea.Attendance, "missing_clockout_grace_hours");

    private static readonly PolicyDefinition OpenWorkdayMax = Definition(PolicyArea.Attendance, "open_workday_max_hours");

    private static readonly PolicyDefinition DuplicateWindow = Definition(PolicyArea.Attendance, "duplicate_window_seconds");

    private static readonly PolicyDefinition BreakOverrunGrace = Definition(PolicyArea.Attendance, "break_overrun_grace_minutes");

    private static readonly PolicyDefinition EarlyArrivalCounts = Definition(PolicyArea.Attendance, "early_arrival_counts");

    private static readonly PolicyDefinition GraceIn = Definition(PolicyArea.Attendance, "grace_in_minutes");

    private static readonly PolicyDefinition ReminderIn = Definition(PolicyArea.Attendance, "reminder_in_minutes");

    /// <summary>The nine keys the calculation of a workday and the attendance of its date read.</summary>
    public static IReadOnlyCollection<PolicyKey> Keys { get; } =
    [
        AssociationWindow.Key, MergeGap.Key, MissingClockOutGrace.Key, OpenWorkdayMax.Key, DuplicateWindow.Key, BreakOverrunGrace.Key, EarlyArrivalCounts.Key,
        GraceIn.Key, ReminderIn.Key,
    ];

    /// <summary>The nine values for the worker of <paramref name="placement"/> on <paramref name="day"/>.</summary>
    /// <param name="candidates">The values of the tenant in force that day at the levels of the worker, by key.</param>
    /// <param name="placement">Where the worker is that day.</param>
    /// <param name="day">The day.</param>
    public static WorkdayPolicies Resolve(IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates, PolicyPlacement placement, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);
        JsonElement Value(PolicyDefinition definition) => PolicyResolution.Resolve(
                candidates.TryGetValue(definition.Key.ToString(), out var found) ? found : [],
                placement,
                day,
                EffectivePolicyValue.FromDefault(definition.Default!.Value))
            .Value;

        // A value is checked against the kind of its key when it is saved (5d-1): a whole number in its range, or a flag; grace_in_minutes may be null
        // (its default: no tolerance defined, NRM-047).
        var graceIn = Value(GraceIn);
        return new WorkdayPolicies(
            Duration.FromMinutes(Value(AssociationWindow).GetInt64()),
            Duration.FromHours(Value(MergeGap).GetInt64()),
            Duration.FromHours(Value(MissingClockOutGrace).GetInt64()),
            Duration.FromHours(Value(OpenWorkdayMax).GetInt64()),
            Duration.FromSeconds(Value(DuplicateWindow).GetInt64()),
            Duration.FromMinutes(Value(BreakOverrunGrace).GetInt64()),
            Value(EarlyArrivalCounts).GetBoolean(),
            graceIn.ValueKind == JsonValueKind.Null ? null : Duration.FromMinutes(graceIn.GetInt64()),
            Duration.FromMinutes(Value(ReminderIn).GetInt64()));
    }

    private static PolicyDefinition Definition(PolicyArea area, string name) =>
        PolicyCatalog.Find(area, name) is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException($"The catalogue of 03 §12.3 has no default for {area}.{name}.");
}
