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
    public void Without_a_value_of_the_tenant_the_default_has_no_id()
    {
        var policies = CorrectionPolicyValues.Resolve(new Dictionary<string, List<PolicyValueCandidate>>(), PolicyPlacement.Nobody, Day);

        policies.EmployeeRequestApproverValueId.ShouldBeNull();
    }
}
