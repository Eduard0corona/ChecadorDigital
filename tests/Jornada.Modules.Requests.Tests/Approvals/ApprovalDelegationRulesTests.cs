using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>The rules of the API of the delegations (BLK-F2-004 part 4c-1): the body, the overlap, the end and who reaches the delegations of a manager.</summary>
public sealed class ApprovalDelegationRulesTests
{
    // Mariana (M) delegates the permissions to Luis (L) from 10 to 20 May; G is another manager.
    private static readonly LocalDate May9 = new(2027, 5, 9);
    private static readonly LocalDate May10 = new(2027, 5, 10);
    private static readonly LocalDate May20 = new(2027, 5, 20);
    private static readonly LocalDate May21 = new(2027, 5, 21);
    private static readonly HashSet<RouteSubjectKind> Permissions = [RouteSubjectKind.LateArrivalPermission];

    private static HashSet<RouteSubjectKind> Set(params RouteSubjectKind[] kinds) => [.. kinds];

    private static ApprovalDelegation Existing(bool ended = false) => new(Guid.CreateVersion7(), M, L, May10, May20, Permissions, reassignPending: false, ended);

    private static ApprovalDelegationDraft Draft(
        Guid? delegator = null, Guid? @delegate = null, string? start = "2027-05-10", string? end = "2027-05-20", IReadOnlyList<string>? kinds = null) =>
        new(delegator, @delegate ?? L.Value, start, end, kinds ?? ["LateArrivalPermission", "Vacation"], ReassignPending: null);

    private static IReadOnlyList<string> Fields(ApprovalDelegationDraft draft) =>
        [.. new CreateApprovalDelegationValidator().Validate(new CreateApprovalDelegationCommand(User(2), EmployeeScope.TeamOf(M), draft))
            .SelectMany(static error => error.FieldErrors?.Keys ?? [])];

    [Fact]
    public void RN_202_a_delegation_that_shares_a_kind_and_a_day_with_an_active_one_of_the_same_manager_overlaps_and_the_edges_count()
    {
        ApprovalDelegations.Overlaps(Existing(), M, May20, May21, Permissions).ShouldBeTrue("the last day is included");
        ApprovalDelegations.Overlaps(Existing(), M, May9, May10, Permissions).ShouldBeTrue("the first day is included");
        ApprovalDelegations.Overlaps(Existing(), M, May9, May21, Set(RouteSubjectKind.Vacation, RouteSubjectKind.LateArrivalPermission)).ShouldBeTrue("one kind is enough");

        ApprovalDelegations.Overlaps(Existing(), M, May21, May21, Permissions).ShouldBeFalse("the day after the last one");
        ApprovalDelegations.Overlaps(Existing(), M, May9, May9, Permissions).ShouldBeFalse("the day before the first one");
        ApprovalDelegations.Overlaps(Existing(), M, May10, May20, Set(RouteSubjectKind.Vacation)).ShouldBeFalse("another kind, the same days");
        ApprovalDelegations.Overlaps(Existing(ended: true), M, May10, May20, Permissions).ShouldBeFalse("an ended one no longer applies");
        ApprovalDelegations.Overlaps(Existing(), G, May10, May20, Permissions).ShouldBeFalse("another manager");
    }

    [Fact]
    public void A_delegation_is_ended_on_its_last_day_at_the_latest_and_only_once()
    {
        ApprovalDelegations.MayEnd(Existing(), May9).ShouldBeTrue("a scheduled one is cancelled");
        ApprovalDelegations.MayEnd(Existing(), May20).ShouldBeTrue("on its last day");
        ApprovalDelegations.MayEnd(Existing(), May21).ShouldBeFalse("it already ended by itself");
        ApprovalDelegations.MayEnd(Existing(ended: true), May10).ShouldBeFalse("already ended");
    }

    [Fact]
    public void A_row_whose_kinds_are_not_the_canonical_text_counts_as_every_kind_so_the_overlap_fails_closed()
    {
        var row = new ApprovalDelegationRecord
        {
            Id = Guid.CreateVersion7(),
            DelegatorEmployeeId = M,
            DelegateEmployeeId = L,
            StartDate = new DateOnly(2027, 5, 10),
            EndDate = new DateOnly(2027, 5, 20),
            SubjectKindsJson = "[\"Vacation\",\"LateArrivalPermission\"]",
            Status = RequestsVocabulary.DelegationActive,
        };

        var read = ApprovalDelegationRules.Of(row);

        read.SubjectKinds.Count.ShouldBe(Enum.GetValues<RouteSubjectKind>().Length);
        ApprovalDelegations.Overlaps(read, M, May10, May10, Set(RouteSubjectKind.BusinessTrip)).ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => ApprovalDelegationRules.View(row, new Dictionary<EmployeeId, string>()), "a view never shows kinds it cannot read");

        row.SubjectKindsJson = "[\"LateArrivalPermission\",\"Vacation\"]";
        row.Status = RequestsVocabulary.DelegationEnded;
        ApprovalDelegationRules.Of(row).SubjectKinds.ShouldBe([RouteSubjectKind.LateArrivalPermission, RouteSubjectKind.Vacation], ignoreOrder: true);
        ApprovalDelegationRules.Of(row).Ended.ShouldBeTrue();
    }

    [Fact]
    public void The_body_takes_two_people_two_dates_of_07_in_order_and_kinds_by_their_exact_names()
    {
        Fields(Draft()).ShouldBeEmpty();
        Fields(Draft(start: "2027-05-10", end: "2027-05-10")).ShouldBeEmpty("a delegation of one day");
        Fields(Draft(delegator: M.Value)).ShouldBeEmpty("HR names the manager");
        Fields(Draft(kinds: ["Vacation", "Vacation"])).ShouldBeEmpty("a repeated kind is the same kind");

        Fields(Draft() with { DelegateEmployeeId = null }).ShouldBe(["delegateEmployeeId"]);
        Fields(Draft(@delegate: Guid.Empty)).ShouldBe(["delegateEmployeeId"]);
        Fields(Draft(delegator: L.Value)).ShouldBe(["delegateEmployeeId"], "06: the delegate is another person");
        Fields(Draft(delegator: Guid.Empty)).ShouldBe(["delegatorEmployeeId"]);
        Fields(Draft(start: "2027-5-10")).ShouldBe(["startDate"]);
        Fields(Draft(start: "10/05/2027")).ShouldBe(["startDate"]);
        Fields(Draft(end: "2027-02-30")).ShouldBe(["endDate"], "a day that does not exist");
        Fields(Draft(end: "2027-05-10T00:00:00Z")).ShouldBe(["endDate"], "a date, not an instant");
        Fields(Draft(start: null, end: null)).ShouldBe(["startDate", "endDate"], ignoreOrder: true);
        Fields(Draft(start: "2027-05-20", end: "2027-05-10")).ShouldBe(["endDate"], "the last day before the first");
        Fields(Draft(kinds: [])).ShouldBe(["subjectKinds"], "RN-202: at least one kind");
        Fields(Draft() with { SubjectKinds = null }).ShouldBe(["subjectKinds"]);
        Fields(Draft(kinds: ["vacation"])).ShouldBe(["subjectKinds"], "another case");
        Fields(Draft(kinds: ["3"])).ShouldBe(["subjectKinds"], "a number is not a name");
        Fields(Draft(kinds: ["Vacation", null!])).ShouldBe(["subjectKinds"]);
        Fields(Draft(kinds: ["Overtime", "Payroll"])).ShouldBe(["subjectKinds"], "a kind that is not one of 06");
    }

    [Fact]
    public void SEC_028_a_manager_reaches_only_their_own_delegations_and_HR_those_of_the_managers_of_its_units()
    {
        var site = new OrganizationUnit(AssignmentScope.WorkSite, Guid.CreateVersion7());
        var filter = new UnitFilter(site, [G]);

        Reaches(EmployeeScope.TeamOf(M), M, filter).ShouldBeTrue("the manager, their own");
        Reaches(EmployeeScope.TeamOf(M), G, filter).ShouldBeFalse("the manager, those of another manager");
        Reaches(EmployeeScope.TeamOf(M), W, filter).ShouldBeFalse("the manager, those of a worker of the team");
        Reaches(EmployeeScope.OwnRecordsOf(M), M, filter).ShouldBeFalse("the own records are not the permission of a manager");
        Reaches(EmployeeScope.Within(site), G, filter).ShouldBeTrue("HR, a manager of its units");
        Reaches(EmployeeScope.Within(site), M, filter).ShouldBeFalse("HR, a manager outside its units");
        Reaches(EmployeeScope.TeamOf(M).Union(EmployeeScope.Within(site)), G, filter).ShouldBeTrue("a manager who is also HR");
        Reaches(EmployeeScope.WholeTenant, M, filter).ShouldBeTrue("the administrator");
        Reaches(EmployeeScope.Nothing, M, filter).ShouldBeFalse();
    }

    [Fact]
    public void The_lock_is_one_per_manager_of_a_tenant()
    {
        var tenant = TenantId.From(new Guid("0195f3a1-0000-7000-8000-00000000000a"));

        CreateApprovalDelegationHandler.Lock(tenant, M).ShouldBe("req.ApprovalDelegation/0195f3a100007000800000000000000a/00000000000070008000000000000002");
        CreateApprovalDelegationHandler.Lock(tenant, M).ShouldNotBe(CreateApprovalDelegationHandler.Lock(tenant, G));
        CreateApprovalDelegationHandler.Lock(tenant, M).Length.ShouldBeLessThanOrEqualTo(255, "sp_getapplock: a resource of up to 255 characters");
    }

    [Fact]
    public void The_cursor_carries_the_first_day_and_the_id_of_the_last_row()
    {
        var id = Guid.CreateVersion7();
        var cursor = new Jornada.Infrastructure.Http.NameCursor("2027-05-10", id).Encode("approval-delegations");

        ListApprovalDelegationsHandler.After(cursor).ShouldBe((new DateOnly(2027, 5, 10), id));
        ListApprovalDelegationsHandler.After(new Jornada.Infrastructure.Http.NameCursor("2027-05-10", id).Encode("approvals")).ShouldBeNull("of another list");
        ListApprovalDelegationsHandler.After(new Jornada.Infrastructure.Http.NameCursor("mayo", id).Encode("approval-delegations")).ShouldBeNull();
        ListApprovalDelegationsHandler.After(new Jornada.Infrastructure.Http.NameCursor("0000-01-01", id).Encode("approval-delegations")).ShouldBeNull("the year 0 has no DateOnly");
        ListApprovalDelegationsHandler.After("not-a-cursor").ShouldBeNull();
    }

    private static bool Reaches(EmployeeScope scope, EmployeeId delegator, IEmployeeScopeFilter filter) =>
        ApprovalDelegationRules.ReachesAsync(scope, delegator, filter, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult();

    // A tenant with one work site whose workers are the given ones.
    private sealed class UnitFilter(OrganizationUnit unit, IReadOnlyList<EmployeeId> workers) : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => throw new NotSupportedException();

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult(scope.IsWholeTenant || (scope.Units.Contains(unit) && workers.Contains(employee)) || (scope.IncludesOwnRecords && scope.Employee == employee));

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
