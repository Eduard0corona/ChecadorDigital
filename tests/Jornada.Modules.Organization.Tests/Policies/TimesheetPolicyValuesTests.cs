using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Policies;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>The three keys of the weekly summary that its issuing reads (BLK-F1-028 part 28d-1), by RN-220 or the defaults of 03 §12.3, with the window of D37.</summary>
public sealed class TimesheetPolicyValuesTests
{
    private static readonly LocalDate Day = new(2027, 3, 14);

    private static readonly Guid Worker = Guid.Parse("0193a000-0000-7000-8000-000000000001");

    private static readonly Guid Employer = Guid.Parse("0193a000-0000-7000-8000-000000000002");

    private static readonly Guid Site = Guid.Parse("0193a000-0000-7000-8000-000000000003");

    private static readonly PolicyPlacement Placement = new(Worker, Employer, Site, [], []);

    [Fact]
    public void D37_without_values_of_the_tenant_the_summary_is_on_issued_24_h_after_the_close_answered_within_5_days_and_its_window_is_24_h()
    {
        TimesheetPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>>(), Placement, Day).ShouldBe(new TimesheetPolicies(true, 24, 5, 24));
    }

    [Fact]
    public void Each_value_comes_from_the_most_specific_level_that_sets_it_and_the_window_stays_the_bound_of_the_catalogue()
    {
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Correction.weekly_summary_enabled"] = [Value(PolicyScopeType.Tenant, null, true), Value(PolicyScopeType.Employer, Employer, false)],
            ["Correction.summary_delay_hours"] = [Value(PolicyScopeType.Tenant, null, 12), Value(PolicyScopeType.Employee, Worker, 6)],
            ["Correction.summary_response_days"] = [Value(PolicyScopeType.WorkSite, Site, 7)],
        };

        TimesheetPolicyValues.Resolve(candidates, Placement, Day).ShouldBe(new TimesheetPolicies(false, 6, 7, 24));
    }

    [Fact]
    public void The_issuing_reads_the_three_keys_of_the_weekly_summary()
    {
        TimesheetPolicyValues.Keys.Select(static key => key.ToString())
            .ShouldBe(["Correction.weekly_summary_enabled", "Correction.summary_delay_hours", "Correction.summary_response_days"], ignoreOrder: true);
    }

    private static PolicyValueCandidate Value<T>(PolicyScopeType scope, Guid? scopeId, T value) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonSerializer.SerializeToElement(value), new LocalDate(2027, 1, 1), null);
}
