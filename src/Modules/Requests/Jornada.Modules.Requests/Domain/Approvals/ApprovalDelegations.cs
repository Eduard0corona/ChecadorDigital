using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>A delegation of approvals (RN-202, A-3, RF-ADM-010; 06 ENT-ApprovalDelegation).</summary>
internal sealed record ApprovalDelegation
{
    /// <summary>A delegation from <paramref name="delegator"/> to <paramref name="delegate"/> for some kinds, between two dates, both included.</summary>
    /// <exception cref="ArgumentException">The same person on both sides (06: <c>CK</c> distinto), dates out of order or no kind.</exception>
    public ApprovalDelegation(
        Guid id,
        EmployeeId delegator,
        EmployeeId @delegate,
        LocalDate startDate,
        LocalDate endDate,
        IReadOnlySet<RouteSubjectKind> subjectKinds,
        bool reassignPending,
        bool ended = false)
    {
        ArgumentNullException.ThrowIfNull(subjectKinds);
        if (delegator == @delegate || endDate < startDate || subjectKinds.Count == 0)
        {
            throw new ArgumentException("A delegation goes to another person, from a date to a later or equal one, for at least one kind.", nameof(subjectKinds));
        }

        Id = id;
        Delegator = delegator;
        Delegate = @delegate;
        StartDate = startDate;
        EndDate = endDate;
        SubjectKinds = subjectKinds;
        ReassignPending = reassignPending;
        Ended = ended;
    }

    /// <summary>The delegation.</summary>
    public Guid Id { get; }

    /// <summary>Who delegates (06 <c>DelegatorEmployeeId</c>).</summary>
    public EmployeeId Delegator { get; }

    /// <summary>Who decides in their place (06 <c>DelegateEmployeeId</c>).</summary>
    public EmployeeId Delegate { get; }

    /// <summary>The first day, in the zone of the delegator.</summary>
    public LocalDate StartDate { get; }

    /// <summary>The last day, included.</summary>
    public LocalDate EndDate { get; }

    /// <summary>The kinds it covers (06 <c>SubjectKindsJson</c>).</summary>
    public IReadOnlySet<RouteSubjectKind> SubjectKinds { get; }

    /// <summary>Whether the steps already pending go to the delegate as well (06 <c>ReassignPending</c>, RN-202 "reasignar_pendientes").</summary>
    public bool ReassignPending { get; }

    /// <summary>Whether it was ended before its last day (07 <c>POST /approval-delegations/{id}/end</c>).</summary>
    public bool Ended { get; }

    /// <summary>Whether it gives the steps of <paramref name="kind"/> of <paramref name="delegator"/> to the delegate on <paramref name="on"/>.</summary>
    public bool Covers(EmployeeId delegator, RouteSubjectKind kind, LocalDate on) =>
        !Ended && Delegator == delegator && SubjectKinds.Contains(kind) && StartDate <= on && on <= EndDate;
}

/// <summary>
/// Applies the delegations to a step (RN-202, RN-201 (2), A-3). Pure: the caller gives the delegations of the tenant and the date in the zone of the
/// delegator.
/// </summary>
/// <remarks>
/// <para>
/// One hop: a step already delegated, and the approver it falls to when the delegate may not decide it, are not delegated again ("una delegación no se
/// encadena"). A delegation never skips a conflict: a delegate who is the worker, the requester or (with <c>require_distinct_approvers</c>) an approver
/// of an earlier level passes the step to the manager of the delegator, up the chain as any level (RN-201 (2), RF-ADM-010 CA2).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a delegation applies when each step opens (the first level when the subject is created, the next one when the previous is approved),
/// because it says who acts during an absence, not who the approver is; the frozen route keeps the approver (RN-200). The steps already open move only
/// with <c>ReassignPending</c> (<see cref="Reassign"/>). Two delegations of one person that cover the same kind and day are refused where they are saved;
/// here the earliest one wins.
/// </para>
/// </remarks>
internal static class ApprovalDelegations
{
    /// <summary>Who an opening step waits for once the delegations of its approver apply.</summary>
    /// <param name="assignment">The approver of the level in the frozen route.</param>
    /// <param name="kind">The kind of the subject.</param>
    /// <param name="on">The date the step opens, in the zone of the approver.</param>
    /// <param name="delegations">The delegations of the tenant.</param>
    /// <param name="context">The worker, the requester, the chart and the policy.</param>
    /// <param name="taken">Who decided the earlier levels.</param>
    public static Assignment Apply(
        Assignment assignment, RouteSubjectKind kind, LocalDate on, IEnumerable<ApprovalDelegation> delegations, RouteContext context, IEnumerable<Party> taken)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(delegations);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(taken);
        if (assignment.DelegatedFrom is not null || assignment.Approver?.Employee is not { } delegator)
        {
            return assignment;
        }

        var delegation = delegations
            .Where(candidate => candidate.Covers(delegator, kind, on))
            .OrderBy(static candidate => candidate.StartDate)
            .ThenBy(static candidate => candidate.Id)
            .FirstOrDefault();
        if (delegation is null)
        {
            return assignment;
        }

        var @delegate = Party.OfEmployee(delegation.Delegate);
        if (ApprovalRoutes.MayDecide(@delegate, context, taken))
        {
            return assignment with { Approver = @delegate, DelegatedFrom = delegator };
        }

        return context.Chart.ManagerOf(delegator) is { } above ? ApprovalRoutes.Climb(above, context, taken) : Assignment.Hr;
    }

    /// <summary>
    /// The pending step that goes to the delegate when <paramref name="delegation"/> starts (RN-202: "las pendientes solo si <c>reasignar_pendientes</c>"):
    /// its new assignment, or null when it stays where it is.
    /// </summary>
    /// <param name="delegation">The delegation that starts.</param>
    /// <param name="assignment">Who the pending step waits for.</param>
    /// <param name="kind">The kind of its subject.</param>
    /// <param name="on">The date, in the zone of the delegator.</param>
    /// <param name="context">The worker, the requester, the chart and the policy of its subject.</param>
    /// <param name="taken">Who decided its earlier levels.</param>
    public static Assignment? Reassign(
        ApprovalDelegation delegation, Assignment assignment, RouteSubjectKind kind, LocalDate on, RouteContext context, IEnumerable<Party> taken)
    {
        ArgumentNullException.ThrowIfNull(delegation);
        if (!delegation.ReassignPending)
        {
            return null;
        }

        var moved = Apply(assignment, kind, on, [delegation], context, taken);
        return moved.IsSameAs(assignment) && moved.DelegatedFrom == assignment.DelegatedFrom ? null : moved;
    }

    /// <summary>
    /// Whether a new delegation of <paramref name="delegator"/> for <paramref name="kinds"/> from <paramref name="startDate"/> to <paramref name="endDate"/>
    /// (both included) shares a kind and a day with <paramref name="existing"/>: two of them would give the same step two delegates, so the second one is
    /// refused where it is saved (BLK-F2-004 part 4c-1). One that was ended no longer applies, and another delegator never collides.
    /// </summary>
    public static bool Overlaps(ApprovalDelegation existing, EmployeeId delegator, LocalDate startDate, LocalDate endDate, IReadOnlySet<RouteSubjectKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(kinds);
        return !existing.Ended
            && existing.Delegator == delegator
            && existing.StartDate <= endDate
            && startDate <= existing.EndDate
            && existing.SubjectKinds.Overlaps(kinds);
    }

    /// <summary>
    /// Whether a delegation may still be ended on <paramref name="today"/>, the date in the zone of its delegator (07 <c>POST /approval-delegations/{id}/end</c>):
    /// not one already ended, nor one whose last day already went by (it ended by itself).
    /// </summary>
    public static bool MayEnd(ApprovalDelegation delegation, LocalDate today)
    {
        ArgumentNullException.ThrowIfNull(delegation);
        return !delegation.Ended && today <= delegation.EndDate;
    }
}
