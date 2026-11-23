using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class EntityTests
{
    private static readonly FakeIdSource Ids = new();

    [Fact]
    public void Entities_with_the_same_type_and_id_are_equal_even_when_their_state_differs()
    {
        var id = Ids.NewEmployeeId();
        var first = new TestEmployee(id, "Ana");
        var second = new TestEmployee(id, "Beatriz");

        first.Equals(second).ShouldBeTrue();
        (first == second).ShouldBeTrue();
        (first != second).ShouldBeFalse();
        first.GetHashCode().ShouldBe(second.GetHashCode());
    }

    [Fact]
    public void Entities_with_different_ids_are_not_equal_even_when_their_state_is_identical()
    {
        var first = new TestEmployee(Ids.NewEmployeeId(), "Ana");
        var second = new TestEmployee(Ids.NewEmployeeId(), "Ana");

        first.Equals(second).ShouldBeFalse();
        (first == second).ShouldBeFalse();
        (first != second).ShouldBeTrue();
    }

    [Fact]
    public void Entities_of_different_types_with_the_same_id_are_not_equal()
    {
        var id = Ids.NewEmployeeId();
        var employee = new TestEmployee(id, "Ana");
        var other = new OtherTestEmployee(id);

        employee.Equals(other).ShouldBeFalse();
        employee.Equals((object)other).ShouldBeFalse();
    }

    [Fact]
    public void An_entity_is_equal_to_itself_and_never_to_null()
    {
        var entity = new TestEmployee(Ids.NewEmployeeId(), "Ana");

        entity.Equals(entity).ShouldBeTrue();
        entity.Equals(null).ShouldBeFalse();
        entity.Equals((object?)null).ShouldBeFalse();
        (entity == null).ShouldBeFalse();
        (null == entity).ShouldBeFalse();
    }

    [Fact]
    public void Two_null_references_are_equal_under_the_operators()
    {
        TestEmployee? left = null;
        TestEmployee? right = null;

        (left == right).ShouldBeTrue();
        (left != right).ShouldBeFalse();
    }

    [Fact]
    public void An_entity_cannot_be_created_with_the_default_id()
    {
        Should.Throw<ArgumentException>(() => new TestEmployee(default, "Ana"));
    }

    [Fact]
    public void Equal_entities_collapse_into_one_entry_of_a_hash_set()
    {
        var id = Ids.NewEmployeeId();

        var set = new HashSet<TestEmployee> { new(id, "Ana"), new(id, "Beatriz") };

        set.Count.ShouldBe(1);
    }

    [Fact]
    public void The_id_is_exposed()
    {
        var id = Ids.NewEmployeeId();

        new TestEmployee(id, "Ana").Id.ShouldBe(id);
    }

    private sealed class TestEmployee(EmployeeId id, string name) : Entity<EmployeeId>(id)
    {
        public string Name { get; } = name;
    }

    private sealed class OtherTestEmployee(EmployeeId id) : Entity<EmployeeId>(id);
}
