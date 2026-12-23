using Jornada.Application.Authorization;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// Who sees a step of approval (07 API-Approvals): the inbox (<c>GET /approvals/inbox</c>) shows the pending steps this rule gives, and the detail of a
/// step (<c>GET /approvals/{stepId}</c>, BLK-F2-004 part 4f-2) any step it gives, whatever its status, so both read one rule and never drift apart.
/// </summary>
/// <remarks>
/// <para>
/// A step is seen by the manager it is assigned to, when they hold <c>Approval.Decide</c> for their team (T) or for the whole tenant (A); by the user a
/// <c>SpecificUser</c> step names (part 4d-2), whatever their scope; and by HR whose units, or the whole tenant, reach its worker (A-2, A-4). Never by the
/// worker it is about (A-1, RN-201). The manager is the employee record of the person, not the one of the scope: a scope of the whole tenant drops the
/// team when it joins it (an administrator who is also a direct manager), and the step assigned to them still reaches them.
/// </para>
/// <para>
/// The rule reads the row as it is: a step decided, cancelled or superseded keeps the assignee it had while it waited, so the detail shows it to the
/// people who saw it then (<c>SUPUESTO</c> 114 of the note), and HR by the scope it has now.
/// </para>
/// </remarks>
internal sealed class ApprovalVisibility
{
    private readonly UserId person;
    private readonly EmployeeId? self;
    private readonly EmployeeId? manager;
    private readonly bool wholeTenantAsHr;
    private readonly List<EmployeeId> workers;

    private ApprovalVisibility(UserId person, EmployeeId? self, EmployeeId? manager, bool wholeTenantAsHr, List<EmployeeId> workers)
    {
        this.person = person;
        this.self = self;
        this.manager = manager;
        this.wholeTenantAsHr = wholeTenantAsHr;
        this.workers = workers;
    }

    /// <summary>What the person sees with their scope for <c>Approval.Decide</c>: their employee record, their team as a manager and the workers HR reaches.</summary>
    /// <param name="person">The person.</param>
    /// <param name="scope">Their scope for <c>Approval.Decide</c>: their team as a manager (T), their units as HR (O) or the whole tenant (A).</param>
    /// <param name="members">The people of the tenant, for the employee record of the person.</param>
    /// <param name="scopeFilter">The workers a scope reaches.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task<ApprovalVisibility> ResolveAsync(
        UserId person, EmployeeScope scope, ITenantMembers members, IEmployeeScopeFilter scopeFilter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(members);
        var me = await members.GetEmployeeAsync(person, cancellationToken).ConfigureAwait(false);
        var asManager = scope.IncludesTeam || scope.IsWholeTenant ? me : null;
        var hr = ApprovalInboxHandler.HrScope(scope);
        var reached = hr.IsNothing ? [] : await hr.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        return new ApprovalVisibility(person, me, asManager, reached is null, reached?.ToList() ?? []);
    }

    /// <summary>The steps of <paramref name="steps"/> the person sees, in one query of SQL.</summary>
    public IQueryable<ApprovalStep> Apply(IQueryable<ApprovalStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        // Locals, so EF Core sends them as parameters. A step reassigned to one user (part 4d-2) is theirs, whatever their scope: neither a team nor units
        // are needed to see it.
        UserId? user = person;
        var asManager = manager;
        var hrAll = wholeTenantAsHr;
        var reached = workers;
        var managerKinds = new[] { RequestsVocabulary.DirectManager, RequestsVocabulary.ManagerOfManager };
        steps = steps.Where(step =>
            (asManager != null && managerKinds.Contains(step.AssigneeKind) && step.AssigneeEmployeeId == asManager)
            || (step.AssigneeKind == RequestsVocabulary.SpecificUser && step.AssigneeUserId == user)
            || hrAll
            || reached.Contains(step.SubjectEmployeeId));
        if (self is { } me)
        {
            steps = steps.Where(step => step.SubjectEmployeeId != me);
        }

        return steps;
    }
}
