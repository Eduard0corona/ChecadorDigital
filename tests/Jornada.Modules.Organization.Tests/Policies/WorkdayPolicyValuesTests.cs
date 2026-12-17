using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Policies;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>The values of the <c>Attendance</c> policies that the calculation of a workday and the escalation of its missing punches read (BLK-F1-017 parts 17a-3 and 17d-3b), by RN-220 or the defaults of 03 §12.3.</summary>
public sealed class WorkdayPolicyValuesTests
{
    private static readonly LocalDate Day = new(2027, 3, 10);

    private static readonly Guid Worker = Guid.Parse("0193a000-0000-7000-8000-000000000001");

    private static readonly Guid Employer = Guid.Parse("0193a000-0000-7000-8000-000000000002");

    private static readonly Guid Site = Guid.Parse("0193a000-0000-7000-8000-000000000003");

    private static readonly Guid Team = Guid.Parse("0193a000-0000-7000-8000-000000000004");

    private static readonly PolicyPlacement Placement = new(Worker, Employer, Site, [Team], []);

    [Fact]
    public void Without_values_of_the_tenant_the_workday_reads_the_defaults_of_03()
    {
        WorkdayPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>>(), Placement, Day)
            .ShouldBe(new WorkdayPolicies(
                Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.Zero, true,
                null, Duration.FromMinutes(10), Duration.FromDays(2)),
                "without a tolerance of the entry (NRM-047), with the reminder of 10 min (RN-069) and escalating a missing punch after 2 days (RN-025)");
    }

    [Fact]
    public void Each_value_comes_from_the_most_specific_level_that_sets_it_with_its_unit()
    {
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Attendance.workday_association_window_minutes"] = [Value(PolicyScopeType.Tenant, null, 180), Value(PolicyScopeType.Team, Team, 90)],
            ["Attendance.segment_merge_gap_hours"] = [Value(PolicyScopeType.Employer, Employer, 3)],
            ["Attendance.missing_clockout_grace_hours"] = [Value(PolicyScopeType.Tenant, null, 3), Value(PolicyScopeType.WorkSite, Site, 1)],
            ["Attendance.open_workday_max_hours"] = [Value(PolicyScopeType.Employee, Worker, 12)],
            ["Attendance.duplicate_window_seconds"] = [Value(PolicyScopeType.Tenant, null, 30)],
            ["Attendance.break_overrun_grace_minutes"] = [Value(PolicyScopeType.WorkSite, Site, 5), Value(PolicyScopeType.Employee, Worker, 7)],
            ["Attendance.early_arrival_counts"] = [Value(PolicyScopeType.Employer, Employer, false)],
            ["Attendance.grace_in_minutes"] = [Value(PolicyScopeType.Tenant, null, 10), Value(PolicyScopeType.WorkSite, Site, 5)],
            ["Attendance.reminder_in_minutes"] = [Value(PolicyScopeType.Team, Team, 20)],
            ["Attendance.missing_punch_escalation_days"] = [Value(PolicyScopeType.Tenant, null, 5), Value(PolicyScopeType.Employer, Employer, 3)],
        };

        WorkdayPolicyValues.Resolve(candidates, Placement, Day)
            .ShouldBe(new WorkdayPolicies(
                Duration.FromMinutes(90), Duration.FromHours(3), Duration.FromHours(1), Duration.FromHours(12), Duration.FromSeconds(30), Duration.FromMinutes(7), false,
                Duration.FromMinutes(5), Duration.FromMinutes(20), Duration.FromDays(3)));
    }

    [Fact]
    public void A_tolerance_of_the_entry_set_back_to_null_at_a_more_specific_level_leaves_none()
    {
        // NRM-047: grace_in_minutes may be null, "sin tolerancia definida"; a work site that clears the one of the tenant leaves the worker without one.
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Attendance.grace_in_minutes"] = [Value(PolicyScopeType.Tenant, null, 10), Value<int?>(PolicyScopeType.WorkSite, Site, null)],
        };

        var policies = WorkdayPolicyValues.Resolve(candidates, Placement, Day);

        (policies.GraceIn, policies.ReminderIn).ShouldBe(((Duration?)null, Duration.FromMinutes(10)));
    }

    [Fact]
    public void RN_025_an_escalation_of_zero_days_is_a_deadline_equal_to_the_detection()
    {
        // 03 §12.3: missing_punch_escalation_days is Days(0), 0..366. SUPUESTO (17d-3b): 0 is a valid value, the deadline is the detection itself.
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Attendance.missing_punch_escalation_days"] = [Value(PolicyScopeType.Employee, Worker, 0)],
        };

        WorkdayPolicyValues.Resolve(candidates, Placement, Day).MissingPunchEscalation.ShouldBe(Duration.Zero);
    }

    [Fact]
    public void A_value_of_a_team_the_worker_is_not_a_member_of_names_nobody()
    {
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Attendance.open_workday_max_hours"] = [Value(PolicyScopeType.Team, Guid.CreateVersion7(), 10)],
        };

        WorkdayPolicyValues.Resolve(candidates, Placement, Day).OpenWorkdayMax.ShouldBe(Duration.FromHours(16));
    }

    [Fact]
    public void The_calculation_reads_the_seven_keys_of_RN_004_RN_005_RN_023_RN_026_and_RN_027_the_attendance_the_two_of_the_entry_and_the_escalation_the_one_of_RN_025()
    {
        WorkdayPolicyValues.Keys.Select(static key => key.ToString()).ShouldBe(
            [
                "Attendance.workday_association_window_minutes",
                "Attendance.segment_merge_gap_hours",
                "Attendance.missing_clockout_grace_hours",
                "Attendance.open_workday_max_hours",
                "Attendance.duplicate_window_seconds",
                "Attendance.break_overrun_grace_minutes",
                "Attendance.early_arrival_counts",
                "Attendance.grace_in_minutes",
                "Attendance.reminder_in_minutes",
                "Attendance.missing_punch_escalation_days",
            ],
            ignoreOrder: true);
    }

    private static PolicyValueCandidate Value<T>(PolicyScopeType scope, Guid? scopeId, T value) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonSerializer.SerializeToElement(value), new LocalDate(2027, 1, 1), null);
}
