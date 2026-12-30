using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// The values of the <c>Correction</c> policies that the corrections read (BLK-F1-019; <see cref="CorrectionPolicies"/>), each one by the hierarchy of
/// RN-220 from the values already read at the levels of the worker, or the default of 03 §12.3.
/// </summary>
internal static class CorrectionPolicyValues
{
    private static readonly PolicyDefinition ManagerCanPropose = Definition("manager_can_propose");

    private static readonly PolicyDefinition EmployeeResponseDays = Definition("employee_response_days");

    private static readonly PolicyDefinition RemindersDaysBefore = Definition("reminders_days_before");

    private static readonly PolicyDefinition EmployeeRequestWindowDays = Definition("employee_request_window_days");

    private static readonly PolicyDefinition EmployeeRequestApprover = Definition("employee_request_approver");

    private static readonly PolicyDefinition ReauthOnAccept = Definition("reauth_on_accept");

    /// <summary>The six keys the corrections read.</summary>
    public static IReadOnlyCollection<PolicyKey> Keys { get; } =
    [
        ManagerCanPropose.Key, EmployeeResponseDays.Key, RemindersDaysBefore.Key, EmployeeRequestWindowDays.Key, EmployeeRequestApprover.Key, ReauthOnAccept.Key,
    ];

    /// <summary>The six values for the worker of <paramref name="placement"/> on <paramref name="day"/>.</summary>
    /// <param name="candidates">The values of the tenant in force that day at the levels of the worker, by key.</param>
    /// <param name="placement">Where the worker is that day.</param>
    /// <param name="day">The day.</param>
    public static CorrectionPolicies Resolve(IReadOnlyDictionary<string, List<PolicyValueCandidate>> candidates, PolicyPlacement placement, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(placement);
        EffectivePolicyValue Effective(PolicyDefinition definition) => PolicyResolution.Resolve(
            candidates.TryGetValue(definition.Key.ToString(), out var found) ? found : [],
            placement,
            day,
            EffectivePolicyValue.FromDefault(definition.Default!.Value));
        JsonElement Value(PolicyDefinition definition) => Effective(definition).Value;
        var approver = Effective(EmployeeRequestApprover);

        // A value is checked against the kind of its key when it is saved (5d-1): a flag, a whole number in its range, a list of distinct days or a choice.
        return new CorrectionPolicies(
            Value(ManagerCanPropose).GetBoolean(),
            Value(EmployeeResponseDays).GetInt32(),
            [.. Value(RemindersDaysBefore).EnumerateArray().Select(static day => day.GetInt32())],
            Value(EmployeeRequestWindowDays).GetInt32(),
            approver.Value.GetString()!,
            Value(ReauthOnAccept).GetBoolean(),
            approver.ValueId);
    }

    private static PolicyDefinition Definition(string name) =>
        PolicyCatalog.Find(PolicyArea.Correction, name) is { Default: not null } definition
            ? definition
            : throw new InvalidOperationException($"The catalogue of 03 §12.3 has no default for Correction.{name}.");
}
