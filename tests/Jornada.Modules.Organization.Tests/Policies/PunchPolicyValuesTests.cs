using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Policies;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>The values of the policies that the punch path reads (BLK-F1-006 parts 6b and 6d), by RN-220 or the defaults of 03 §12.3.</summary>
public sealed class PunchPolicyValuesTests
{
    private static readonly LocalDate Day = new(2027, 3, 10);

    private static readonly Guid Worker = Guid.Parse("0193a000-0000-7000-8000-000000000001");

    private static readonly Guid Employer = Guid.Parse("0193a000-0000-7000-8000-000000000002");

    private static readonly Guid Site = Guid.Parse("0193a000-0000-7000-8000-000000000003");

    private static readonly PolicyPlacement Placement = new(Worker, Employer, Site, [], []);

    [Fact]
    public void Without_values_of_the_tenant_the_punch_reads_the_defaults_of_03()
    {
        PunchPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>>(), Placement, Day)
            .ShouldBe(new PunchPolicies(
                Duration.FromSeconds(60), Duration.FromSeconds(300), RiskSeverities.Medium, 50, Duration.FromHours(4), Duration.FromHours(16), Duration.FromHours(72), 100, 0, 250));
    }

    [Fact]
    public void Each_value_comes_from_the_most_specific_level_that_sets_it()
    {
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Attendance.duplicate_window_seconds"] = [Value(PolicyScopeType.Tenant, null, 30), Value(PolicyScopeType.WorkSite, Site, 10)],
            ["Verification.clock_skew_threshold_seconds"] = [Value(PolicyScopeType.Employer, Employer, 120)],
            ["Verification.review_min_severity"] = [Value(PolicyScopeType.Employee, Worker, RiskSeverities.High)],
            ["Verification.risk_score_threshold"] = [Value(PolicyScopeType.Tenant, null, 80)],
            ["Attendance.missing_clockout_grace_hours"] = [Value(PolicyScopeType.Tenant, null, 3), Value(PolicyScopeType.Employer, Employer, 2)],
            ["Attendance.open_workday_max_hours"] = [Value(PolicyScopeType.WorkSite, Site, 12)],
            ["Verification.offline_max_window_hours"] = [Value(PolicyScopeType.Tenant, null, 48), Value(PolicyScopeType.Employer, Employer, 24)],
            ["Verification.max_accuracy_m"] = [Value(PolicyScopeType.Tenant, null, 80), Value(PolicyScopeType.WorkSite, Site, 50)],
            ["Verification.margin_m"] = [Value(PolicyScopeType.Employee, Worker, 20)],
            ["Verification.impossible_travel_kmh"] = [Value(PolicyScopeType.Tenant, null, 400), Value(PolicyScopeType.Employer, Employer, 300)],
        };

        PunchPolicyValues.Resolve(candidates, Placement, Day)
            .ShouldBe(new PunchPolicies(
                Duration.FromSeconds(10), Duration.FromSeconds(120), RiskSeverities.High, 80, Duration.FromHours(2), Duration.FromHours(12), Duration.FromHours(24), 50, 20, 300));
    }

    [Fact]
    public void Nobody_in_particular_reads_the_level_of_the_tenant_and_the_defaults()
    {
        // GET /time for a person without a labour relation in force (BLK-F1-006 part 6g-1): a value of a level below the tenant names nobody of them.
        var candidates = new Dictionary<string, List<PolicyValueCandidate>>
        {
            ["Verification.clock_skew_threshold_seconds"] = [Value(PolicyScopeType.Tenant, null, 120), Value(PolicyScopeType.Employer, Employer, 60)],
            ["Verification.offline_max_window_hours"] = [Value(PolicyScopeType.WorkSite, Site, 24), Value(PolicyScopeType.Employee, Worker, 12)],
        };

        var policies = PunchPolicyValues.Resolve(candidates, PolicyPlacement.Nobody, Day);

        policies.ClockSkewThreshold.ShouldBe(Duration.FromSeconds(120));
        policies.OfflineMaxWindow.ShouldBe(Duration.FromHours(72), "the default of 03 §12.3: no value of the tenant level");
    }

    [Fact]
    public void The_context_reads_the_ten_keys_and_the_rule_of_verification_once()
    {
        PunchPolicyValues.Keys.Select(static key => key.ToString()).ShouldBe(
            [
                "Attendance.duplicate_window_seconds",
                "Verification.clock_skew_threshold_seconds",
                "Verification.review_min_severity",
                "Verification.risk_score_threshold",
                "Attendance.missing_clockout_grace_hours",
                "Attendance.open_workday_max_hours",
                "Verification.offline_max_window_hours",
                "Verification.max_accuracy_m",
                "Verification.margin_m",
                "Verification.impossible_travel_kmh",
                "Verification.rule_id",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void The_severities_of_the_contract_are_the_choices_of_the_key()
    {
        var kind = PolicyCatalog.Find(PolicyArea.Verification, "review_min_severity").ShouldNotBeNull().Kind.ShouldBeOfType<ChoiceKind>();

        kind.Values.ShouldBe(RiskSeverities.All);
    }

    private static PolicyValueCandidate Value<T>(PolicyScopeType scope, Guid? scopeId, T value) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonSerializer.SerializeToElement(value), new LocalDate(2027, 1, 1), null);
}
