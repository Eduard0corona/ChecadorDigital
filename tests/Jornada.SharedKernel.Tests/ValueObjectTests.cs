using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class ValueObjectTests
{
    [Fact]
    public void Value_objects_with_equal_components_are_equal()
    {
        var first = new Money(150m, "MXN");
        var second = new Money(150m, "MXN");

        first.Equals(second).ShouldBeTrue();
        (first == second).ShouldBeTrue();
        (first != second).ShouldBeFalse();
        first.GetHashCode().ShouldBe(second.GetHashCode());
    }

    [Fact]
    public void Value_objects_that_differ_in_any_component_are_not_equal()
    {
        var money = new Money(150m, "MXN");

        money.Equals(new Money(151m, "MXN")).ShouldBeFalse();
        money.Equals(new Money(150m, "USD")).ShouldBeFalse();
        (money == new Money(150m, "USD")).ShouldBeFalse();
        (money != new Money(150m, "USD")).ShouldBeTrue();
    }

    [Fact]
    public void Value_objects_of_different_types_with_the_same_components_are_not_equal()
    {
        new Money(150m, "MXN").Equals(new Voucher(150m, "MXN")).ShouldBeFalse();
    }

    [Fact]
    public void Null_components_are_supported_and_compared_by_position()
    {
        var withNull = new Voucher(10m, null);

        withNull.Equals(new Voucher(10m, null)).ShouldBeTrue();
        withNull.GetHashCode().ShouldBe(new Voucher(10m, null).GetHashCode());
        withNull.Equals(new Voucher(10m, "MXN")).ShouldBeFalse();
    }

    [Fact]
    public void A_value_object_is_never_equal_to_null_and_two_null_references_are_equal()
    {
        var money = new Money(1m, "MXN");
        Money? none = null;

        money.Equals(null).ShouldBeFalse();
        (money == null).ShouldBeFalse();
        (none == null).ShouldBeTrue();
        (none != null).ShouldBeFalse();
    }

    [Fact]
    public void Nested_value_objects_compare_by_value()
    {
        var first = new Price(new Money(5m, "MXN"));
        var second = new Price(new Money(5m, "MXN"));

        first.ShouldBe(second);
        first.GetHashCode().ShouldBe(second.GetHashCode());
        first.ShouldNotBe(new Price(new Money(6m, "MXN")));
    }

    [Fact]
    public void Equal_value_objects_collapse_into_one_entry_of_a_hash_set()
    {
        var set = new HashSet<Money> { new(1m, "MXN"), new(1m, "MXN"), new(2m, "MXN") };

        set.Count.ShouldBe(2);
    }

    private sealed class Money(decimal amount, string currency) : ValueObject
    {
        protected override IEnumerable<object?> GetEqualityComponents()
        {
            yield return amount;
            yield return currency;
        }
    }

    private sealed class Voucher(decimal amount, string? currency) : ValueObject
    {
        protected override IEnumerable<object?> GetEqualityComponents()
        {
            yield return amount;
            yield return currency;
        }
    }

    private sealed class Price(Money money) : ValueObject
    {
        protected override IEnumerable<object?> GetEqualityComponents()
        {
            yield return money;
        }
    }
}
