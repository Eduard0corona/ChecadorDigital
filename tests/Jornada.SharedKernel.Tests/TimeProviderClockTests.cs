using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NodaTime;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

public class TimeProviderClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_clock_reports_the_instant_of_the_time_provider()
    {
        var time = new FakeTimeProvider(Start);
        var clock = new TimeProviderClock(time);

        clock.GetCurrentInstant().ShouldBe(Instant.FromUtc(2026, 11, 15, 12, 0));
    }

    [Fact]
    public void Advancing_the_fake_time_provider_moves_the_clock()
    {
        var time = new FakeTimeProvider(Start);
        var clock = new TimeProviderClock(time);

        time.Advance(TimeSpan.FromMinutes(5));
        clock.GetCurrentInstant().ShouldBe(Instant.FromUtc(2026, 11, 15, 12, 5));

        time.SetUtcNow(new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero));
        clock.GetCurrentInstant().ShouldBe(Instant.FromUtc(2027, 1, 2, 3, 4, 5));
    }

    [Fact]
    public void The_clock_keeps_sub_millisecond_precision()
    {
        var time = new FakeTimeProvider(Start);
        var clock = new TimeProviderClock(time);

        time.Advance(TimeSpan.FromTicks(1234567));

        (clock.GetCurrentInstant() - Instant.FromUtc(2026, 11, 15, 12, 0)).ShouldBe(Duration.FromTicks(1234567));
    }

    [Fact]
    public void The_instant_is_utc_whatever_the_offset_the_provider_reports()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 15, 6, 0, 0, TimeSpan.FromHours(-6)));

        new TimeProviderClock(time).GetCurrentInstant().ShouldBe(Instant.FromUtc(2026, 11, 15, 12, 0));
    }

    [Fact]
    public void A_null_time_provider_is_rejected()
    {
        Should.Throw<ArgumentNullException>(() => new TimeProviderClock(null!));
    }

    [Fact]
    public void AddJornadaTime_registers_the_system_time_provider_and_a_clock_over_it()
    {
        using var provider = new ServiceCollection().AddJornadaTime().BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().ShouldBeSameAs(TimeProvider.System);
        var clock = provider.GetRequiredService<IClock>();
        clock.ShouldBeOfType<TimeProviderClock>();
        var drift = clock.GetCurrentInstant() - Instant.FromDateTimeOffset(TimeProvider.System.GetUtcNow());
        drift.ToTimeSpan().Duration().ShouldBeLessThan(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void AddJornadaTime_respects_a_time_provider_registered_before_so_tests_can_fake_the_clock()
    {
        var time = new FakeTimeProvider(Start);
        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(time)
            .AddJornadaTime()
            .BuildServiceProvider();

        var clock = provider.GetRequiredService<IClock>();
        clock.GetCurrentInstant().ShouldBe(Instant.FromUtc(2026, 11, 15, 12, 0));
        time.Advance(TimeSpan.FromHours(1));
        clock.GetCurrentInstant().ShouldBe(Instant.FromUtc(2026, 11, 15, 13, 0));
        provider.GetRequiredService<TimeProvider>().ShouldBeSameAs(time);
    }

    [Fact]
    public void AddJornadaTime_respects_a_clock_registered_before_and_can_be_called_twice()
    {
        var custom = new FakeClock(Instant.FromUtc(2020, 1, 1, 0, 0));
        var services = new ServiceCollection().AddSingleton<IClock>(custom).AddJornadaTime().AddJornadaTime();

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IClock>().ShouldBeSameAs(custom);
        services.Count(descriptor => descriptor.ServiceType == typeof(TimeProvider)).ShouldBe(1);
        services.Count(descriptor => descriptor.ServiceType == typeof(IClock)).ShouldBe(1);
    }

    [Fact]
    public void AddJornadaTime_rejects_a_null_service_collection()
    {
        Should.Throw<ArgumentNullException>(() => TimeServiceCollectionExtensions.AddJornadaTime(null!));
    }

    private sealed class FakeClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
