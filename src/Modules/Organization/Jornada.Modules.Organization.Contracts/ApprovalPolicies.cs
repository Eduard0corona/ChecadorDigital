namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The values of the <c>Approval</c> policies that the approvals of a worker read (03 §12.3, RN-201; BLK-F2-004 part 4i-2b), each one by the hierarchy of
/// RN-220 for the worker on a date, or the default of 03 §12.3 (<see cref="IOrganizationQueries.GetApprovalPoliciesAsync"/>), as
/// <see cref="CorrectionPolicies"/> does for the corrections. Values of the company, never personal data.
/// </summary>
/// <param name="RequireDistinctApprovers">
/// <c>Approval.require_distinct_approvers</c> (RN-201 (3); true by default): in a route of two or more levels, the same person never decides two of them.
/// </param>
/// <param name="RequireDistinctApproversValueId">
/// The <c>org.PolicyValue</c> that sets <paramref name="RequireDistinctApprovers"/> (06 ENT-PolicyValue), or null when the default of 03 §12.3 applies: the
/// provenance the frozen route of an instance keeps with the value (BLK-F2-004 part 4i-3a, recommendation of the authorized assistant, comment 8218383289).
/// </param>
public sealed record ApprovalPolicies(bool RequireDistinctApprovers, Guid? RequireDistinctApproversValueId = null)
{
    /// <summary>Two values are the same when the value is: <see cref="RequireDistinctApproversValueId"/> says where it comes from, not what it is.</summary>
    public bool Equals(ApprovalPolicies? other) => other is not null && RequireDistinctApprovers == other.RequireDistinctApprovers;

    public override int GetHashCode() => RequireDistinctApprovers.GetHashCode();
}
