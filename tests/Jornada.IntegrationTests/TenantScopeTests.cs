using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>The ambient tenant (05 §4.3): it flows into awaited calls, ends with its handle, and one flow never switches to another tenant.</summary>
public sealed class TenantScopeTests
{
    [Fact]
    public async Task A_scope_flows_into_awaited_calls_and_ends_when_disposed()
    {
        TenantScope.Current.ShouldBeNull();
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await Task.Yield();
            (await Task.Run(() => TenantScope.Current)).ShouldBe(TestDatabase.TenantA);
        }

        TenantScope.Current.ShouldBeNull();
    }

    [Fact]
    public void A_scope_for_the_same_tenant_nests_and_one_for_another_tenant_is_refused()
    {
        using var outer = TenantScope.Begin(TestDatabase.TenantA);
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            TenantScope.Current.ShouldBe(TestDatabase.TenantA);
        }

        TenantScope.Current.ShouldBe(TestDatabase.TenantA, "the inner scope restores the outer one");
        Should.Throw<InvalidOperationException>(() => TenantScope.Begin(TestDatabase.TenantB)).Message.ShouldContain("another tenant");
        Should.Throw<ArgumentException>(() => TenantScope.Begin(default(TenantId)));
    }
}
