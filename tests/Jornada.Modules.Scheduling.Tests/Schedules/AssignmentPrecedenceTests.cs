using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>Step 2 of RN-040: the most specific assignment in force on the day among those that name the worker.</summary>
public sealed class AssignmentPrecedenceTests
{
    private static readonly Guid Ana = Guid.Parse("10000000-0000-7000-8000-000000000001");
    private static readonly Guid Bruno = Guid.Parse("10000000-0000-7000-8000-000000000002");
    private static readonly Guid Picking = Guid.Parse("20000000-0000-7000-8000-000000000001");
    private static readonly Guid Packing = Guid.Parse("20000000-0000-7000-8000-000000000002");
    private static readonly Guid Merida = Guid.Parse("30000000-0000-7000-8000-000000000001");
    private static readonly Guid Monterrey = Guid.Parse("30000000-0000-7000-8000-000000000002");
    private static readonly Guid Alfa = Guid.Parse("40000000-0000-7000-8000-000000000001");
    private static readonly Guid Beta = Guid.Parse("40000000-0000-7000-8000-000000000002");
    private static readonly Guid Stores = Guid.Parse("70000000-0000-7000-8000-000000000001");
    private static readonly Guid Sellers = Guid.Parse("70000000-0000-7000-8000-000000000002");
    private static readonly Guid Managers = Guid.Parse("70000000-0000-7000-8000-000000000003");
    private static readonly LocalDate Day = new(2027, 1, 4);
    private static readonly WorkerOnDate AnaInPicking = new(Ana, [Picking], Merida, Alfa, [new PolicyGroupOnDate(Stores, 10)]);

    [Fact]
    public void RN_040_the_worker_wins_over_the_group_the_group_over_the_team_the_team_over_the_work_site_the_work_site_over_the_employer_and_the_employer_over_the_tenant()
    {
        List<AssignmentCandidate> candidates =
        [
            Candidate(1, ScheduleAssignmentTarget.Tenant, null),
            Candidate(2, ScheduleAssignmentTarget.Employer, Alfa),
            Candidate(3, ScheduleAssignmentTarget.WorkSite, Merida),
            Candidate(4, ScheduleAssignmentTarget.Team, Picking),
            Candidate(5, ScheduleAssignmentTarget.PolicyGroup, Stores),
            Candidate(6, ScheduleAssignmentTarget.Employee, Ana),
        ];

        // Taking the most specific one away each time leaves the next level.
        for (var expected = 6; expected >= 1; expected--)
        {
            var chosen = AssignmentPrecedence.Choose(candidates, AnaInPicking, Day).ShouldNotBeNull();
            chosen.Assignment.ShouldBe(candidates[^1], $"level {candidates[^1].Level}");
            chosen.Assignment.Id.ShouldBe(Id(expected));
            chosen.Ambiguous.ShouldBeFalse();
            candidates.RemoveAt(candidates.Count - 1);
        }

        AssignmentPrecedence.Choose(candidates, AnaInPicking, Day).ShouldBeNull("RN-040 step 3: no assignment, no schedule (RN-044)");
    }

    [Fact]
    public void Only_the_assignments_of_the_worker_their_groups_teams_work_site_and_employer_of_that_day_apply()
    {
        AssignmentCandidate[] others =
        [
            Candidate(1, ScheduleAssignmentTarget.Employee, Bruno),
            Candidate(2, ScheduleAssignmentTarget.Team, Packing),
            Candidate(3, ScheduleAssignmentTarget.WorkSite, Monterrey),
            Candidate(4, ScheduleAssignmentTarget.Employer, Beta),
            Candidate(5, ScheduleAssignmentTarget.PolicyGroup, Picking),
            Candidate(6, ScheduleAssignmentTarget.PolicyGroup, Sellers),
        ];
        AssignmentPrecedence.Choose(others, AnaInPicking, Day).ShouldBeNull("a group she is not in, or a group with the id of her team");

        // The same worker after a transfer to Monterrey under Beta, out of every team and group: the assignments of her new place apply, and only those.
        var moved = new WorkerOnDate(Ana, [], Monterrey, Beta, []);
        AssignmentPrecedence.Choose(others, moved, Day).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(3));
        AssignmentPrecedence.Choose(others[3..], moved, Day).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(4));
    }

    [Fact]
    public void An_assignment_applies_from_its_first_day_to_the_day_before_its_end()
    {
        AssignmentCandidate[] candidates =
        [
            Candidate(1, ScheduleAssignmentTarget.Tenant, null),
            Candidate(2, ScheduleAssignmentTarget.Employee, Ana, from: Day, to: Day.PlusDays(7)),
        ];
        AssignmentPrecedence.Choose(candidates, AnaInPicking, Day.PlusDays(-1)).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(1), "the day before it starts");
        AssignmentPrecedence.Choose(candidates, AnaInPicking, Day).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(2), "its first day");
        AssignmentPrecedence.Choose(candidates, AnaInPicking, Day.PlusDays(6)).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(2), "its last day");
        AssignmentPrecedence.Choose(candidates, AnaInPicking, Day.PlusDays(7)).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(1), "ValidTo is exclusive");
    }

    [Fact]
    public void Among_the_assignments_of_several_teams_the_one_that_started_last_wins_then_the_lowest_id_and_the_choice_is_flagged()
    {
        var both = new WorkerOnDate(Ana, [Picking, Packing], Merida, Alfa, []);
        AssignmentCandidate[] candidates =
        [
            Candidate(9, ScheduleAssignmentTarget.Team, Picking, from: new LocalDate(2026, 12, 1)),
            Candidate(8, ScheduleAssignmentTarget.Team, Packing, from: new LocalDate(2026, 12, 15)),
            Candidate(1, ScheduleAssignmentTarget.WorkSite, Merida),
        ];
        var latest = AssignmentPrecedence.Choose(candidates, both, Day).ShouldNotBeNull();
        latest.Assignment.Id.ShouldBe(Id(8));
        latest.Ambiguous.ShouldBeTrue("SUPUESTO: two teams with an assignment is a configuration to review (RN-220)");

        AssignmentCandidate[] sameDay =
        [
            Candidate(7, ScheduleAssignmentTarget.Team, Packing, from: new LocalDate(2026, 12, 1)),
            Candidate(6, ScheduleAssignmentTarget.Team, Picking, from: new LocalDate(2026, 12, 1)),
        ];
        AssignmentPrecedence.Choose(sameDay, both, Day).ShouldNotBeNull().Assignment.Id.ShouldBe(Id(6), "the lowest id");

        // One team with an assignment is no tie, even if the worker is in two.
        AssignmentPrecedence.Choose(candidates[1..], both, Day).ShouldNotBeNull().Ambiguous.ShouldBeFalse();
    }

    [Fact]
    public void RN_040_among_the_assignments_of_several_groups_the_highest_priority_wins_whatever_started_last_and_a_tie_goes_to_the_lowest_group_id_flagged()
    {
        // Stores (10) since December and Sellers (20) since this very day: the priority, not the latest start nor the lowest id of the assignment.
        var inTwo = new WorkerOnDate(Ana, [Picking], Merida, Alfa, [new PolicyGroupOnDate(Stores, 10), new PolicyGroupOnDate(Sellers, 20)]);
        AssignmentCandidate[] candidates =
        [
            Candidate(1, ScheduleAssignmentTarget.PolicyGroup, Stores, from: Day),
            Candidate(9, ScheduleAssignmentTarget.PolicyGroup, Sellers, from: new LocalDate(2026, 12, 1)),
            Candidate(2, ScheduleAssignmentTarget.Team, Picking, from: Day),
        ];
        var chosen = AssignmentPrecedence.Choose(candidates, inTwo, Day).ShouldNotBeNull();
        (chosen.Assignment.Id, chosen.Ambiguous).ShouldBe((Id(9), false), "the highest priority is no tie (RN-220)");

        // The same priority: the group with the lowest id, flagged as ambiguous (RN-220), whatever the assignments.
        var tied = inTwo with { PolicyGroups = [new PolicyGroupOnDate(Sellers, 20), new PolicyGroupOnDate(Stores, 20)] };
        var lowest = AssignmentPrecedence.Choose(candidates, tied, Day).ShouldNotBeNull();
        (lowest.Assignment.Id, lowest.Ambiguous).ShouldBe((Id(1), true));

        // The other way round, so neither the latest start nor the lowest id of the assignment could pick it: Stores, the group with the lowest id, has
        // the oldest assignment with the highest id, and it still wins.
        AssignmentCandidate[] reversed =
        [
            Candidate(9, ScheduleAssignmentTarget.PolicyGroup, Stores, from: new LocalDate(2026, 12, 1)),
            Candidate(1, ScheduleAssignmentTarget.PolicyGroup, Sellers, from: Day),
        ];
        var byGroup = AssignmentPrecedence.Choose(reversed, tied, Day).ShouldNotBeNull();
        (byGroup.Assignment.Id, byGroup.Ambiguous).ShouldBe((Id(9), true), "the lowest group id (RN-220), not the assignment");

        // A group of higher priority without an assignment does not take the day: the priority orders the groups that have one.
        var withManagers = inTwo with { PolicyGroups = [.. inTwo.PolicyGroups, new PolicyGroupOnDate(Managers, 1000)] };
        var stillSellers = AssignmentPrecedence.Choose(candidates, withManagers, Day).ShouldNotBeNull();
        (stillSellers.Assignment.Id, stillSellers.Ambiguous).ShouldBe((Id(9), false));

        // One group with an assignment is no tie, even with another group of the same priority.
        var oneAssigned = AssignmentPrecedence.Choose(candidates[1..], tied, Day).ShouldNotBeNull();
        (oneAssigned.Assignment.Id, oneAssigned.Ambiguous).ShouldBe((Id(9), false));
    }

    [Fact]
    public void A_tenant_assignment_names_nobody_in_particular_and_one_with_a_target_is_not_of_the_tenant()
    {
        AssignmentPrecedence.Choose([Candidate(1, ScheduleAssignmentTarget.Tenant, Alfa)], AnaInPicking, Day).ShouldBeNull();
        AssignmentPrecedence.Choose([Candidate(1, ScheduleAssignmentTarget.Team, null)], AnaInPicking, Day).ShouldBeNull();
    }

    private static Guid Id(int number) => Guid.Parse($"50000000-0000-7000-8000-{number:D12}");

    private static AssignmentCandidate Candidate(int number, ScheduleAssignmentTarget level, Guid? target, LocalDate? from = null, LocalDate? to = null) =>
        new(Id(number), level, target, Guid.Parse("60000000-0000-7000-8000-000000000001"), from ?? new LocalDate(2026, 1, 1), to);
}
