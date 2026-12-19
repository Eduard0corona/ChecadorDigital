using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>
/// Who decides a level of a route (RN-200; 06 ENT-ApprovalStep <c>AssigneeKind</c>). The names are the values of the column
/// (<c>RequestsVocabulary.AssigneeKinds</c>).
/// </summary>
internal enum ApproverKind
{
    /// <summary>The direct manager of the worker in force when the subject was created (D38, RN-200).</summary>
    DirectManager,

    /// <summary>A manager above the direct manager in the chain of managers (A-1: the level above).</summary>
    ManagerOfManager,

    /// <summary>HR of the scope of the worker (A-2, A-4): a pool, never one person.</summary>
    HrOfScope,

    /// <summary>One user the route names.</summary>
    SpecificUser,
}

/// <summary>
/// The kinds of subject a route is for (06 ENT-ApprovalRoute <c>SubjectKind</c>: the types of a request and the subjects of other modules). Wider than the
/// port's <see cref="ApprovalSubjectKind"/>, which only grows when a module asks for a kind (ADR-020).
/// </summary>
internal enum RouteSubjectKind
{
    /// <summary>Permission to arrive late (RN-182).</summary>
    LateArrivalPermission,

    /// <summary>Permission to leave early (RN-183).</summary>
    EarlyDeparture,

    /// <summary>Permission by hours (RN-183).</summary>
    HourlyLeave,

    /// <summary>Vacation (RN-184).</summary>
    Vacation,

    /// <summary>Leave with or without pay, legal licenses and disciplinary suspension (RN-185).</summary>
    Leave,

    /// <summary>A medical leave HR validates (RN-185).</summary>
    MedicalLeave,

    /// <summary>Overtime asked for or assigned before (RN-186).</summary>
    Overtime,

    /// <summary>A correction the worker asked for (RN-161, RN-187).</summary>
    PunchCorrection,

    /// <summary>The ratification of overtime detected (RN-186).</summary>
    OvertimeRatification,

    /// <summary>A justification of lateness or absence (RN-068).</summary>
    Justification,

    /// <summary>An exception of the work mode of a day.</summary>
    WorkModeException,

    /// <summary>A business trip.</summary>
    BusinessTrip,
}

/// <summary>The kinds of the port as kinds of a route.</summary>
internal static class RouteSubjectKinds
{
    /// <summary>The route kind of a kind of the port (ADR-020 <c>subjectKind</c>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">A kind this version does not know.</exception>
    public static RouteSubjectKind From(ApprovalSubjectKind kind) => kind switch
    {
        ApprovalSubjectKind.PunchCorrection => RouteSubjectKind.PunchCorrection,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A kind of the port this version does not know."),
    };
}

/// <summary>
/// A person in an approval: their user, their employee record, or both. A manager comes from the chain of managers by their record, a requester by their
/// user (and their record, when they have one); two parties are the same person when they share either.
/// </summary>
/// <param name="User">Their user, when known.</param>
/// <param name="Employee">Their employee record, when known.</param>
internal readonly record struct Party(UserId? User, EmployeeId? Employee)
{
    /// <summary>A person known by their employee record.</summary>
    public static Party OfEmployee(EmployeeId employee) => new(null, employee);

    /// <summary>Whether both are the same person: the same user or the same employee record.</summary>
    public bool IsSameAs(Party other) => (User is { } user && other.User == user) || (Employee is { } employee && other.Employee == employee);
}

/// <summary>
/// Who a step waits for (06 ENT-ApprovalStep <c>AssigneeKind</c>, <c>AssigneeEmployeeId</c>/<c>AssigneeUserId</c> and <c>DelegatedFromEmployeeId</c>).
/// </summary>
/// <param name="Kind">The kind of approver.</param>
/// <param name="Approver">The person; null for HR of the scope, a pool.</param>
/// <param name="DelegatedFrom">The manager whose delegate is <paramref name="Approver"/> (RN-202), or null.</param>
internal sealed record Assignment(ApproverKind Kind, Party? Approver, EmployeeId? DelegatedFrom = null)
{
    /// <summary>HR of the scope of the worker (A-2): where every level ends that has nobody else who may decide it.</summary>
    public static Assignment Hr { get; } = new(ApproverKind.HrOfScope, Approver: null);

    /// <summary>Whether both wait for the same person, or both for HR of the scope.</summary>
    public bool IsSameAs(Assignment other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Approver is { } approver ? other.Approver is { } theirs && approver.IsSameAs(theirs) : other.Approver is null && Kind == other.Kind;
    }
}

/// <summary>Who may never decide a subject (RN-201 (1), A-1): the worker it is about and whoever asked for it.</summary>
/// <param name="Subject">The worker the subject is about (the beneficiary).</param>
/// <param name="Requester">Who asked for it.</param>
internal sealed record ConflictSet(EmployeeId Subject, Party Requester)
{
    /// <summary>Whether <paramref name="party"/> is the worker or the requester.</summary>
    public bool Includes(Party party) => party.Employee == Subject || party.IsSameAs(Requester);
}

/// <summary>The direct manager of each employee on one date (D38: one in force at a time, <c>ManagerAssignment</c>), as Organization gives it.</summary>
/// <param name="managers">The direct manager of each employee that has one.</param>
internal sealed class OrgChart(IReadOnlyDictionary<EmployeeId, EmployeeId> managers)
{
    /// <summary>The direct manager of <paramref name="employee"/>, or null without one (A-2).</summary>
    public EmployeeId? ManagerOf(EmployeeId employee) => managers.TryGetValue(employee, out var manager) ? manager : null;
}

/// <summary>What resolving an approver needs (RN-200, RN-201).</summary>
/// <param name="Conflicts">Who may never decide the subject.</param>
/// <param name="Chart">The managers on the date the subject was created (RN-200), or on the date of a change of manager (RN-205).</param>
/// <param name="RequireDistinctApprovers"><c>P.Approval.require_distinct_approvers</c> (RN-201 (3)).</param>
internal sealed record RouteContext(ConflictSet Conflicts, OrgChart Chart, bool RequireDistinctApprovers);
