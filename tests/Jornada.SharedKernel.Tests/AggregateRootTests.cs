using NodaTime;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class AggregateRootTests
{
    private static readonly FakeIdSource Ids = new();

    [Fact]
    public void A_new_aggregate_has_no_domain_events()
    {
        new TestAggregate(Ids.NewTenantId()).DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Raised_events_are_kept_in_the_order_they_were_raised()
    {
        var aggregate = new TestAggregate(Ids.NewTenantId());
        var first = new TestEvent(Instant.FromUtc(2026, 11, 15, 12, 0));
        var second = new TestEvent(Instant.FromUtc(2026, 11, 15, 12, 1));

        aggregate.Do(first);
        aggregate.Do(second);

        aggregate.DomainEvents.ShouldBe([first, second]);
    }

    [Fact]
    public void ClearDomainEvents_removes_them_and_new_events_can_be_raised_afterwards()
    {
        var aggregate = new TestAggregate(Ids.NewTenantId());
        aggregate.Do(new TestEvent(Instant.FromUtc(2026, 11, 15, 12, 0)));

        aggregate.ClearDomainEvents();
        aggregate.DomainEvents.ShouldBeEmpty();

        var later = new TestEvent(Instant.FromUtc(2026, 11, 15, 12, 5));
        aggregate.Do(later);
        aggregate.DomainEvents.ShouldBe([later]);
    }

    [Fact]
    public void Raising_a_null_event_is_rejected()
    {
        var aggregate = new TestAggregate(Ids.NewTenantId());

        Should.Throw<ArgumentNullException>(() => aggregate.Do(null!));
        aggregate.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void The_exposed_collection_is_a_live_read_only_view()
    {
        var aggregate = new TestAggregate(Ids.NewTenantId());
        var view = aggregate.DomainEvents;

        aggregate.Do(new TestEvent(Instant.FromUtc(2026, 11, 15, 12, 0)));

        view.Count.ShouldBe(1);
        (view is List<IDomainEvent>).ShouldBeFalse("callers must not be able to cast it back and mutate the pending events");
        Should.Throw<NotSupportedException>(() => ((ICollection<IDomainEvent>)view).Add(new TestEvent(Instant.FromUtc(2026, 11, 15, 12, 0))));
        aggregate.DomainEvents.Count.ShouldBe(1);
    }

    [Fact]
    public void An_aggregate_root_is_an_entity_and_compares_by_id()
    {
        var id = Ids.NewTenantId();

        new TestAggregate(id).ShouldBe(new TestAggregate(id));
    }

    private sealed record TestEvent(Instant OccurredAt) : IDomainEvent;

    private sealed class TestAggregate(TenantId id) : AggregateRoot<TenantId>(id)
    {
        public void Do(IDomainEvent domainEvent) => Raise(domainEvent);
    }
}
