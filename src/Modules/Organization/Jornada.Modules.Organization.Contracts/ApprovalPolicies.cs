namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The values of the <c>Approval</c> policies that the approvals of a worker read (03 §12.3, RN-201; BLK-F2-004 part 4i-2b), each one by the hierarchy of
/// RN-220 for the worker on a date, or the default of 03 §12.3 (<see cref="IOrganizationQueries.GetApprovalPoliciesAsync"/>), as
/// <see cref="CorrectionPolicies"/> does for the corrections. Values of the company, never personal data.
/// </summary>
/// <param name="RequireDistinctApprovers">
/// <c>Approval.require_distinct_approvers</c> (RN-201 (3); true by default): in a route of two or more levels, the same person never decides two of them.
/// </param>
public sealed record ApprovalPolicies(bool RequireDistinctApprovers);
