using System.Text.Json;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Policies;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// <c>Approval.require_distinct_approvers</c> of a worker (RN-201 (3), RN-220; 03 §12.3; BLK-F2-004 part 4i-2b): the default of the catalogue without a
/// value of the tenant, the value of the tenant, and a more specific level over it.
/// </summary>
public sealed class ApprovalPolicyValuesTests
{
    private static readonly LocalDate Day = new(2027, 1, 18);

    [Fact]
    public void RN_201_without_a_value_it_is_the_default_of_the_catalogue_and_the_value_of_the_tenant_or_of_a_more_specific_level_wins()
    {
        ApprovalPolicyValues.Keys.Select(static key => key.ToString()).ShouldBe(["Approval.require_distinct_approvers"]);
        var byDefault = ApprovalPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>>(), PolicyPlacement.Nobody, Day);
        (byDefault.RequireDistinctApprovers, byDefault.RequireDistinctApproversValueId).ShouldBe((true, (Guid?)null), "the default has no org.PolicyValue");

        var ofTenant = Candidate(PolicyScopeType.Tenant, null, false, Day.PlusDays(-30));
        var tenant = ApprovalPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>> { [Key] = [ofTenant] }, PolicyPlacement.Nobody, Day);
        (tenant.RequireDistinctApprovers, tenant.RequireDistinctApproversValueId).ShouldBe((false, (Guid?)ofTenant.Id), "part 4i-3a: its provenance");

        // RN-220: the value of the work site of the worker beats the one of the tenant; one that starts tomorrow does not apply yet.
        var site = Guid.CreateVersion7();
        var placement = new PolicyPlacement(Guid.CreateVersion7(), Guid.CreateVersion7(), site, [], []);
        var ofSite = Candidate(PolicyScopeType.WorkSite, site, true, Day.PlusDays(-10));
        var ofItsSite = ApprovalPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>> { [Key] = [ofTenant, ofSite] }, placement, Day);
        (ofItsSite.RequireDistinctApprovers, ofItsSite.RequireDistinctApproversValueId).ShouldBe((true, (Guid?)ofSite.Id));
        var later = ApprovalPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>> { [Key] = [ofTenant, ofSite with { ValidFrom = Day.PlusDays(1) }] }, placement, Day);
        (later.RequireDistinctApprovers, later.RequireDistinctApproversValueId).ShouldBe((false, (Guid?)ofTenant.Id));
    }

    private static string Key => ApprovalPolicyValues.Keys.Single().ToString();

    private static PolicyValueCandidate Candidate(PolicyScopeType scope, Guid? scopeId, bool value, LocalDate from) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonDocument.Parse(value ? "true" : "false").RootElement, from, null);
}
