using System.Text.Json;
using Jornada.Modules.Organization.Contracts;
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

    [Fact]
    public void RN_203_the_fallback_is_the_default_of_03_12_3_or_the_value_of_the_approver_by_RN_220_and_nobody_reads_only_the_tenant()
    {
        ApprovalPolicyValues.FallbackKeys.Select(static key => key.ToString()).ShouldBe(["Approval.fallback_business_hours"]);
        var byDefault = ApprovalPolicyValues.ResolveFallback(new Dictionary<string, List<PolicyValueCandidate>>(), PolicyPlacement.Nobody, Day);
        byDefault.Days.ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday]);
        (byDefault.Start, byDefault.End, byDefault.Breaks.Count, byDefault.ValueId).ShouldBe((new LocalTime(9, 0), new LocalTime(18, 0), 0, (Guid?)null));

        // The key adjusted at the employer of the approver: the approver has it (RN-220), nobody in particular (HR as a group, PA-F2-004-49) has the tenant's.
        var employer = Guid.CreateVersion7();
        var placement = new PolicyPlacement(Guid.CreateVersion7(), employer, Guid.CreateVersion7(), [], []);
        var ofTenant = Fallback(PolicyScopeType.Tenant, null, """{"days":["Mon","Tue","Wed","Thu","Fri"],"start":"08:00","end":"17:00","breaks":[]}""");
        var ofEmployer = Fallback(PolicyScopeType.Employer, employer, """{"days":["Sat"],"start":"10:00","end":"14:00","breaks":[{"start":"12:00","end":"12:30"}]}""");
        Dictionary<string, List<PolicyValueCandidate>> candidates = new() { [FallbackKey] = [ofTenant, ofEmployer] };

        var approver = ApprovalPolicyValues.ResolveFallback(candidates, placement, Day);
        var tenant = ApprovalPolicyValues.ResolveFallback(candidates, PolicyPlacement.Nobody, Day);

        (approver.Days.Single(), approver.Start, approver.Breaks.Single(), approver.ValueId)
            .ShouldBe((IsoDayOfWeek.Saturday, new LocalTime(10, 0), new FallbackBreak(new LocalTime(12, 0), new LocalTime(12, 30)), (Guid?)ofEmployer.Id));
        (tenant.Start, tenant.ValueId).ShouldBe((new LocalTime(8, 0), (Guid?)ofTenant.Id));

        // A value kept that no longer reads fails closed: the calendar is never guessed.
        var damaged = Fallback(PolicyScopeType.Tenant, null, """{"days":["Mon"],"start":"18:00","end":"09:00","breaks":[]}""");
        Should.Throw<InvalidOperationException>(() =>
            ApprovalPolicyValues.ResolveFallback(new Dictionary<string, List<PolicyValueCandidate>> { [FallbackKey] = [damaged] }, PolicyPlacement.Nobody, Day));
    }

    private static string Key => ApprovalPolicyValues.Keys.Single().ToString();

    private static string FallbackKey => ApprovalPolicyValues.FallbackKeys.Single().ToString();

    private static PolicyValueCandidate Fallback(PolicyScopeType scope, Guid? scopeId, string json) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonDocument.Parse(json).RootElement, Day.PlusDays(-30), null);

    private static PolicyValueCandidate Candidate(PolicyScopeType scope, Guid? scopeId, bool value, LocalDate from) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonDocument.Parse(value ? "true" : "false").RootElement, from, null);
}
