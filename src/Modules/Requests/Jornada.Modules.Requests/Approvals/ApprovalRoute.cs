using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>Who decides the first level of a subject: the kind of approver and, for a manager, their employee record.</summary>
/// <param name="AssigneeKind">One of <see cref="RequestsVocabulary.AssigneeKinds"/>.</param>
/// <param name="AssigneeEmployeeId">The manager who decides it, or null for HR of the scope.</param>
internal sealed record ApprovalAssignee(string AssigneeKind, EmployeeId? AssigneeEmployeeId);

/// <summary>
/// The route of one level of BLK-F1-019 (02 §5.3: "Corrección solicitada por el trabajador | Jefe directo o RH (configurable) | 1 nivel | Escala a RH";
/// RN-161, RN-200, A-1, A-2). Multilevel routes, delegations and escalation arrive with BLK-F2-004.
/// </summary>
internal static class ApprovalRoute
{
    /// <summary>
    /// When the first level escalates (RN-203: 48 hours). <c>SUPUESTO:</c> 48 calendar hours from the request; RN-203 counts business hours with the
    /// calendar of the worker, which the escalation of BLK-F2-004 brings. Nothing escalates before then: the date only orders the inbox.
    /// </summary>
    public static Duration DecisionWindow { get; } = Duration.FromHours(48);

    /// <summary>The value of <c>Correction.employee_request_approver</c> that sends the request to the direct manager (RN-161).</summary>
    public const string DirectManagerPolicy = "direct_manager";

    /// <summary>
    /// <c>Approval.require_distinct_approvers</c> of the worker (RN-201 (3); BLK-F2-004 part 4i-2b): the value Organization resolves by RN-220, or, for a
    /// worker it does not place on the date (<paramref name="policies"/> null), true, the strictest reading and the default of the catalogue (<c>SUPUESTO</c>
    /// 207 of the note: never a second approval by the same person for want of a placement).
    /// </summary>
    public static bool RequireDistinctApprovers(ApprovalPolicies? policies) => policies?.RequireDistinctApprovers ?? true;

    /// <summary>
    /// <c>Approval.require_distinct_approvers</c> of the worker with its provenance, as the frozen route of an instance keeps it (part 4i-3a, <c>SUPUESTO</c>
    /// 209 of the note; recommendation of the authorized assistant, comment 8218383289): the value and its <c>org.PolicyValue</c>, or, without a placement,
    /// true marked provisional (the same reading as <see cref="RequireDistinctApprovers"/>, never an authorization).
    /// </summary>
    public static DistinctApproversValue DistinctApprovers(ApprovalPolicies? policies) =>
        policies is null ? new DistinctApproversValue(null, true, Provisional: true)
            : new DistinctApproversValue(policies.RequireDistinctApproversValueId, policies.RequireDistinctApprovers, Provisional: false);

    /// <summary>
    /// The subject types the port admits and the module and kind each comes with (ADR-020): a message whose fields do not agree is of a sender this
    /// version does not know.
    /// </summary>
    public static bool Agrees(OpenApprovalV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.SubjectType switch
        {
            ApprovalSubjectType.PunchCorrection => request.SubjectModule == ApprovalSubjectModule.TimeTracking && request.SubjectKind == ApprovalSubjectKind.PunchCorrection,
            _ => false,
        };
    }

    /// <summary>
    /// The approver of the first level. The direct manager in force when the request was made, frozen with the route (RN-200), when the policy of the
    /// worker on the date of the subject says so; HR of the scope when it says <c>hr_of_scope</c>, when the worker has no direct manager (A-2), when the
    /// manager would be the worker themselves (A-1: it goes up, and above a manager without one is HR) and when the worker has no policy on that date.
    /// </summary>
    /// <param name="approverPolicy">The value of <c>Correction.employee_request_approver</c> on the date of the subject, or null when the worker has none.</param>
    /// <param name="subject">The worker the subject is about.</param>
    /// <param name="directManager">Their direct manager when the request was made, or null.</param>
    public static ApprovalAssignee FirstLevel(string? approverPolicy, EmployeeId subject, EmployeeId? directManager) =>
        string.Equals(approverPolicy, DirectManagerPolicy, StringComparison.Ordinal) && directManager is { } manager && manager != subject
            ? new ApprovalAssignee(RequestsVocabulary.DirectManager, manager)
            : new ApprovalAssignee(RequestsVocabulary.HrOfScope, AssigneeEmployeeId: null);
}
