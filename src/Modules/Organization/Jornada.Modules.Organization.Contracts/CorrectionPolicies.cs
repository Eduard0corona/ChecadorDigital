namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The values of the <c>Correction</c> policies that the corrections of the punches of a worker read (03 §12.3, BLK-F1-019), each one by the hierarchy of
/// RN-220 for the worker on a date, or the default of 03 §12.3 (<see cref="IOrganizationQueries.GetCorrectionPoliciesAsync"/>). Values of the company, never
/// personal data. Not the keys of the weekly summary (RN-169), which <see cref="TimesheetPolicies"/> carries.
/// </summary>
/// <param name="ManagerCanPropose"><c>Correction.manager_can_propose</c> (RN-161; true by default): a manager proposes corrections of their team.</param>
/// <param name="EmployeeResponseDays"><c>Correction.employee_response_days</c> (RN-163; 5 natural days by default, 1 or more).</param>
/// <param name="RemindersDaysBefore"><c>Correction.reminders_days_before</c> (RN-163; 3 and 1 by default): the days before the deadline that remind the worker.</param>
/// <param name="EmployeeRequestWindowDays"><c>Correction.employee_request_window_days</c> (RN-166; 30 by default): how far back a worker requests one.</param>
/// <param name="EmployeeRequestApprover">
/// <c>Correction.employee_request_approver</c> (RN-161): <c>direct_manager</c> (by default) or <c>hr_of_scope</c>, who approves a request of the worker.
/// </param>
/// <param name="ReauthOnAccept"><c>Correction.reauth_on_accept</c> (RN-161; false by default): accepting needs a recent authentication.</param>
/// <param name="EmployeeRequestApproverValueId">
/// The <c>org.PolicyValue</c> that sets <paramref name="EmployeeRequestApprover"/> (06 ENT-PolicyValue), or null when the default of 03 §12.3 applies: the
/// version of the policy the frozen route of a correction keeps (RN-161, RN-200; BLK-F2-004 part 4i-1, resolution of the owner on <c>PA-F2-004-43</c>).
/// </param>
public sealed record CorrectionPolicies(
    bool ManagerCanPropose,
    int EmployeeResponseDays,
    IReadOnlyList<int> RemindersDaysBefore,
    int EmployeeRequestWindowDays,
    string EmployeeRequestApprover,
    bool ReauthOnAccept,
    Guid? EmployeeRequestApproverValueId = null)
{
    /// <summary>
    /// Two values are the same when every key is, the days of the reminders in their order. <see cref="EmployeeRequestApproverValueId"/> says where a value
    /// comes from, not what it is, so it does not count.
    /// </summary>
    public bool Equals(CorrectionPolicies? other) =>
        other is not null
        && ManagerCanPropose == other.ManagerCanPropose
        && EmployeeResponseDays == other.EmployeeResponseDays
        && RemindersDaysBefore.SequenceEqual(other.RemindersDaysBefore)
        && EmployeeRequestWindowDays == other.EmployeeRequestWindowDays
        && string.Equals(EmployeeRequestApprover, other.EmployeeRequestApprover, StringComparison.Ordinal)
        && ReauthOnAccept == other.ReauthOnAccept;

    public override int GetHashCode() =>
        HashCode.Combine(ManagerCanPropose, EmployeeResponseDays, RemindersDaysBefore.Count, EmployeeRequestWindowDays, EmployeeRequestApprover, ReauthOnAccept);
}
