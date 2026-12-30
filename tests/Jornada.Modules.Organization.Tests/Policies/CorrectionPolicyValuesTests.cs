using System.Text.Json;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Policies;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// The provenance of <c>Correction.employee_request_approver</c> that the frozen route keeps (RN-161, RN-200; resolution of <c>PA-F2-004-43</c>; BLK-F2-004
/// part 4i-1, review 5093258732): the id of the value of the tenant that won, or null when the default of the catalogue applies.
/// </summary>
public sealed class CorrectionPolicyValuesTests
{
    private static readonly LocalDate Day = new(2027, 1, 18);

    [Fact]
    public void The_value_of_the_tenant_that_wins_gives_its_own_id()
    {
        var winner = new PolicyValueCandidate(Guid.CreateVersion7(), PolicyScopeType.Tenant, null, JsonDocument.Parse("\"hr_of_scope\"").RootElement, Day.PlusDays(-30), null);
        var key = CorrectionPolicyValues.Keys.Single(static key => key.ToString().EndsWith("employee_request_approver", StringComparison.Ordinal)).ToString();

        var policies = CorrectionPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>> { [key] = [winner] }, PolicyPlacement.Nobody, Day);

        policies.EmployeeRequestApproverValueId.ShouldBe(winner.Id);
    }

    [Fact]
    public void Between_the_tenant_and_a_more_specific_level_the_id_is_the_one_of_the_value_that_wins_and_an_expired_one_gives_nothing()
    {
        // RN-220: the value of the work site of the worker beats the one of the tenant, so the frozen route cites the row whose value it applies.
        var site = Guid.CreateVersion7();
        var placement = new PolicyPlacement(Guid.CreateVersion7(), Guid.CreateVersion7(), site, [], []);
        var ofTenant = Candidate(PolicyScopeType.Tenant, null, "hr_of_scope", Day.PlusDays(-30), null);
        var ofSite = Candidate(PolicyScopeType.WorkSite, site, "direct_manager", Day.PlusDays(-10), null);

        var policies = CorrectionPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>> { [Key] = [ofTenant, ofSite] }, placement, Day);

        (policies.EmployeeRequestApprover, policies.EmployeeRequestApproverValueId).ShouldBe(("direct_manager", (Guid?)ofSite.Id));

        // The value of the work site ended the day before: it neither applies nor lends its id, and the one of the tenant wins again.
        var expired = ofSite with { ValidTo = Day };
        policies = CorrectionPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>> { [Key] = [expired, ofTenant] }, placement, Day);

        (policies.EmployeeRequestApprover, policies.EmployeeRequestApproverValueId).ShouldBe(("hr_of_scope", (Guid?)ofTenant.Id));
    }

    [Fact]
    public void Without_a_value_of_the_tenant_the_default_has_no_id()
    {
        var policies = CorrectionPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>>(), PolicyPlacement.Nobody, Day);

        policies.EmployeeRequestApproverValueId.ShouldBeNull();
    }

    private static string Key => CorrectionPolicyValues.Keys.Single(static key => key.ToString().EndsWith("employee_request_approver", StringComparison.Ordinal)).ToString();

    private static PolicyValueCandidate Candidate(PolicyScopeType scope, Guid? scopeId, string value, LocalDate from, LocalDate? to) =>
        new(Guid.CreateVersion7(), scope, scopeId, JsonDocument.Parse($"\"{value}\"").RootElement, from, to);
}
