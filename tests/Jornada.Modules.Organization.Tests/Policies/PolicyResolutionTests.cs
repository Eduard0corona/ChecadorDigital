using System.Text.Json;
using Jornada.Modules.Organization.Domain.Policies;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>
/// RN-220: <c>Plataforma/Ley → Tenant → Employer → WorkSite → Team → PolicyGroup → Employee</c>, key by key; several groups by their priority, a tie by
/// the lowest id with an alert.
/// </summary>
public sealed class PolicyResolutionTests
{
    private static readonly LocalDate Day = new(2027, 3, 10);

    private static readonly Guid Worker = Guid.Parse("0193a000-0000-7000-8000-000000000001");

    private static readonly Guid Employer = Guid.Parse("0193a000-0000-7000-8000-000000000002");

    private static readonly Guid Site = Guid.Parse("0193a000-0000-7000-8000-000000000003");

    private static readonly Guid TeamA = Guid.Parse("0193a000-0000-7000-8000-00000000000a");

    private static readonly Guid TeamB = Guid.Parse("0193a000-0000-7000-8000-00000000000b");

    private static readonly Guid Stores = Guid.Parse("0193a000-0000-7000-8000-0000000000c1");

    private static readonly Guid Sellers = Guid.Parse("0193a000-0000-7000-8000-0000000000c2");

    private static readonly EffectivePolicyValue Default = EffectivePolicyValue.FromDefault(JsonSerializer.SerializeToElement(10));

    private static PolicyPlacement Placement(params PolicyGroupRank[] groups) => new(Worker, Employer, Site, [TeamA, TeamB], groups);

    [Fact]
    public void Without_a_value_of_the_tenant_the_default_applies()
    {
        var effective = PolicyResolution.Resolve([], Placement(), Day, Default);

        effective.ShouldBe(Default);
        effective.Origin.ShouldBe(PolicyOrigin.Default);
    }

    [Fact]
    public void The_most_specific_level_that_sets_the_key_wins()
    {
        List<PolicyValueCandidate> values =
        [
            Value(PolicyScopeType.Tenant, null, 5),
            Value(PolicyScopeType.Employer, Employer, 6),
            Value(PolicyScopeType.WorkSite, Site, 7),
        ];

        var atSite = PolicyResolution.Resolve(values, Placement(), Day, Default);
        atSite.Value.GetInt32().ShouldBe(7);
        atSite.Origin.ShouldBe(PolicyOrigin.WorkSite);
        atSite.ScopeId.ShouldBe(Site);
        atSite.ValueId.ShouldBe(values[2].Id);

        var exception = Value(PolicyScopeType.Employee, Worker, 9);
        var forTheWorker = PolicyResolution.Resolve([.. values, exception], Placement(), Day, Default);
        forTheWorker.Value.GetInt32().ShouldBe(9);
        forTheWorker.Origin.ShouldBe(PolicyOrigin.Employee);
        forTheWorker.Ambiguous.ShouldBeFalse();
    }

    [Fact]
    public void A_team_sits_between_the_work_site_and_the_policy_group()
    {
        // 03 S-21: Team between WorkSite and PolicyGroup.
        var site = Value(PolicyScopeType.WorkSite, Site, 7);
        var team = Value(PolicyScopeType.Team, TeamA, 8);
        var group = Value(PolicyScopeType.PolicyGroup, Stores, 12);

        PolicyResolution.Resolve([site, team], Placement(), Day, Default).Origin.ShouldBe(PolicyOrigin.Team);
        PolicyResolution.Resolve([site, team, group], Placement(new PolicyGroupRank(Stores, 1)), Day, Default).Origin.ShouldBe(PolicyOrigin.PolicyGroup);
    }

    [Fact]
    public void Two_groups_with_different_values_the_one_with_the_higher_priority_wins()
    {
        // The "Terminado cuando" of BLK-F1-005 (conflicts between two groups solved by priority) and the rule of RF-ADM-012 CA2; the view comes with 5d.
        // The group that wins has the higher id, so only its priority makes it win (the lowest id only breaks a tie).
        var stores = Value(PolicyScopeType.PolicyGroup, Stores, 10);
        var sellers = Value(PolicyScopeType.PolicyGroup, Sellers, 15);

        var effective = PolicyResolution.Resolve([stores, sellers], Placement(new PolicyGroupRank(Stores, 5), new PolicyGroupRank(Sellers, 20)), Day, Default);

        effective.Value.GetInt32().ShouldBe(15);
        effective.Origin.ShouldBe(PolicyOrigin.PolicyGroup);
        effective.ScopeId.ShouldBe(Sellers);
        effective.Ambiguous.ShouldBeFalse();
    }

    [Fact]
    public void Two_groups_with_the_same_priority_take_the_lowest_id_and_flag_the_configuration()
    {
        var stores = Value(PolicyScopeType.PolicyGroup, Stores, 10);
        var sellers = Value(PolicyScopeType.PolicyGroup, Sellers, 15);

        var effective = PolicyResolution.Resolve([sellers, stores], Placement(new PolicyGroupRank(Sellers, 5), new PolicyGroupRank(Stores, 5)), Day, Default);

        effective.ScopeId.ShouldBe(Stores);
        effective.Ambiguous.ShouldBeTrue();
    }

    [Fact]
    public void A_lower_priority_group_with_the_same_value_does_not_make_it_ambiguous()
    {
        var stores = Value(PolicyScopeType.PolicyGroup, Stores, 10);
        var sellers = Value(PolicyScopeType.PolicyGroup, Sellers, 10);

        PolicyResolution.Resolve([stores, sellers], Placement(new PolicyGroupRank(Stores, 1), new PolicyGroupRank(Sellers, 2)), Day, Default)
            .ShouldSatisfyAllConditions(
                effective => effective.ScopeId.ShouldBe(Sellers),
                effective => effective.Ambiguous.ShouldBeFalse());
    }

    [Fact]
    public void Two_teams_take_the_lowest_id_and_flag_the_configuration()
    {
        var effective = PolicyResolution.Resolve([Value(PolicyScopeType.Team, TeamB, 2), Value(PolicyScopeType.Team, TeamA, 1)], Placement(), Day, Default);

        effective.ScopeId.ShouldBe(TeamA);
        effective.Ambiguous.ShouldBeTrue();
    }

    [Fact]
    public void Values_of_other_targets_or_out_of_their_period_are_ignored()
    {
        List<PolicyValueCandidate> values =
        [
            Value(PolicyScopeType.Employer, Guid.CreateVersion7(), 1),
            Value(PolicyScopeType.PolicyGroup, Sellers, 2),
            Value(PolicyScopeType.Employee, Guid.CreateVersion7(), 3),
            Value(PolicyScopeType.WorkSite, Site, 4) with { ValidFrom = Day.PlusDays(1) },
            Value(PolicyScopeType.WorkSite, Site, 5) with { ValidFrom = Day.PlusDays(-30), ValidTo = Day },
        ];

        // Sellers is not a group of the worker; the site values start tomorrow or ended today (half-open).
        PolicyResolution.Resolve(values, Placement(new PolicyGroupRank(Stores, 1)), Day, Default).ShouldBe(Default);
    }

    [Fact]
    public void The_resolution_is_by_key_and_a_value_from_the_day_it_starts()
    {
        // CP-36: a change of grace from 10 to 5 in force from Wednesday 12-may; Monday keeps 10, Wednesday takes 5.
        var tenantBefore = Value(PolicyScopeType.Tenant, null, 10) with { ValidFrom = new LocalDate(2027, 1, 1), ValidTo = new LocalDate(2027, 5, 12) };
        var tenantAfter = Value(PolicyScopeType.Tenant, null, 5) with { ValidFrom = new LocalDate(2027, 5, 12) };

        PolicyResolution.Resolve([tenantBefore, tenantAfter], Placement(), new LocalDate(2027, 5, 10), Default).Value.GetInt32().ShouldBe(10);
        PolicyResolution.Resolve([tenantBefore, tenantAfter], Placement(), new LocalDate(2027, 5, 12), Default).Value.GetInt32().ShouldBe(5);
    }

    [Fact]
    public void An_improvement_of_a_legal_parameter_starts_from_the_law()
    {
        var law = EffectivePolicyValue.FromLaw(JsonSerializer.SerializeToElement(46));

        PolicyResolution.Resolve([], Placement(), Day, law).Origin.ShouldBe(PolicyOrigin.Law);
        PolicyResolution.Resolve([Value(PolicyScopeType.Tenant, null, 40)], Placement(), Day, law).Value.GetInt32().ShouldBe(40);
    }

    [Fact]
    public void A_value_reaches_the_worker_its_level_and_target_name_whatever_its_period()
    {
        var placement = Placement(new PolicyGroupRank(Stores, 10));
        var other = Guid.Parse("0193a000-0000-7000-8000-0000000000ff");

        PolicyResolution.Reaches(Value(PolicyScopeType.Tenant, null, 1), placement).ShouldBeTrue();
        PolicyResolution.Reaches(Value(PolicyScopeType.Employer, Employer, 1), placement).ShouldBeTrue();
        PolicyResolution.Reaches(Value(PolicyScopeType.WorkSite, Site, 1), placement).ShouldBeTrue();
        PolicyResolution.Reaches(Value(PolicyScopeType.Team, TeamB, 1), placement).ShouldBeTrue("one of their teams");
        PolicyResolution.Reaches(Value(PolicyScopeType.PolicyGroup, Stores, 1), placement).ShouldBeTrue();
        PolicyResolution.Reaches(Value(PolicyScopeType.Employee, Worker, 1), placement).ShouldBeTrue();
        PolicyResolution.Reaches(Value(PolicyScopeType.Tenant, null, 1) with { ValidFrom = Day.PlusDays(1) }, placement)
            .ShouldBeTrue("the period is for Resolve to look at");

        foreach (var level in new[] { PolicyScopeType.Employer, PolicyScopeType.WorkSite, PolicyScopeType.Team, PolicyScopeType.PolicyGroup, PolicyScopeType.Employee })
        {
            PolicyResolution.Reaches(Value(level, other, 1), placement).ShouldBeFalse($"{level} of someone else");
        }

        PolicyResolution.Reaches(Value(PolicyScopeType.PolicyGroup, Sellers, 1), placement).ShouldBeFalse("a group they are not a member of");
        PolicyResolution.Reaches(Value(PolicyScopeType.Tenant, Employer, 1), placement).ShouldBeFalse("the organization has no target");
    }

    private static PolicyValueCandidate Value(PolicyScopeType level, Guid? scope, int value) =>
        new(Guid.CreateVersion7(), level, scope, JsonSerializer.SerializeToElement(value), new LocalDate(2027, 1, 1), null);
}
