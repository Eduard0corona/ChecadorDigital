using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class StronglyTypedIdTypeSafetyTests
{
    [Fact]
    public void Ids_of_different_types_never_compare_equal_even_with_the_same_guid()
    {
        var guid = Guid.Parse("0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b");

        TenantId.From(guid).Equals((object)UserId.From(guid)).ShouldBeFalse();
        UserId.From(guid).Equals((object)EmployeeId.From(guid)).ShouldBeFalse();
        EmployeeId.From(guid).Equals((object)TenantId.From(guid)).ShouldBeFalse();
    }

    [Fact]
    public void Ids_of_the_same_type_and_value_are_equal_and_hash_alike()
    {
        var guid = Guid.Parse("0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b");

        TenantId.From(guid).ShouldBe(TenantId.From(guid));
        (TenantId.From(guid) == TenantId.From(guid)).ShouldBeTrue();
        TenantId.From(guid).GetHashCode().ShouldBe(TenantId.From(guid).GetHashCode());
    }

    [Fact]
    public void Ids_can_be_used_as_entity_ids()
    {
        var id = UserId.From(Guid.Parse("0192f4a0-7b3c-7d2e-8a1f-3c4d5e6f7a8b"));

        new FakeUser(id).Id.ShouldBe(id);
    }

    private sealed class FakeUser(UserId id) : Entity<UserId>(id);
}
