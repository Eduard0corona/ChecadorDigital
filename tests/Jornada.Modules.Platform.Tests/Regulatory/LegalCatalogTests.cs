using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using Jornada.Modules.Platform.Regulatory;
using Jornada.SharedKernel;
using Microsoft.Extensions.Time.Testing;
using NodaTime;
using Shouldly;
using static Jornada.Modules.Platform.Tests.Regulatory.CatalogFixtures;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>The cache of the catalogue (RNF-027: a publication is in force ≤ 1 h later, without a deployment; 06: the instances refresh every 5 min).</summary>
public sealed class LegalCatalogTests
{
    private sealed class CountingSource(Func<CatalogSnapshot> next) : ICatalogSource
    {
        public int Loads { get; private set; }

        public Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken)
        {
            Loads++;
            return Task.FromResult(next());
        }
    }

    private static readonly LocalDate Day = new(2027, 3, 1);

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task A_publication_takes_effect_within_the_refresh_without_a_deployment()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero));
        var published = new List<ParameterVersion>(Lft202605());
        var source = new CountingSource(() => new CatalogSnapshot([.. published], []));
        using var catalog = new LegalCatalog(source, new TimeProviderClock(time));
        var token = TestContext.Current.CancellationToken;

        (await catalog.GetAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, Day, token))!.AsDecimal().ShouldBe(46);

        // A new set is published (a correction to 45 h for 2027); within the five minutes the snapshot is the same.
        published.Add(Version(LegalParameterKeys.WeeklyMaxOrdinaryHours, "45", new LocalDate(2027, 1, 1), new LocalDate(2028, 1, 1), set: "LFT-2027-FIX", published: Instant.FromUtc(2027, 3, 1, 12, 1)));
        time.Advance(TimeSpan.FromMinutes(4));
        (await catalog.GetAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, Day, token))!.AsDecimal().ShouldBe(46);
        source.Loads.ShouldBe(1);

        // After the refresh interval it is read again, and the new set is in force (well within the hour of RNF-027).
        time.Advance(TimeSpan.FromMinutes(1));
        (await catalog.GetAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, Day, token))!.AsDecimal().ShouldBe(45);
        source.Loads.ShouldBe(2);
        LegalCatalog.RefreshInterval.ShouldBeLessThanOrEqualTo(Duration.FromHours(1));
    }

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task A_version_with_a_future_validity_applies_on_its_date_and_never_before()
    {
        // The set of 2026 already holds 46 h from 1-ene-2027: on 31-dic-2026 the week is still of 48 h, the next day of 46 h, with the same snapshot.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero));
        var source = new CountingSource(() => new CatalogSnapshot(Lft202605(), []));
        using var catalog = new LegalCatalog(source, new TimeProviderClock(time));
        var token = TestContext.Current.CancellationToken;

        (await catalog.GetAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2026, 12, 31), token))!.AsDecimal().ShouldBe(48);
        (await catalog.GetAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2027, 1, 1), token))!.AsDecimal().ShouldBe(46);
        source.Loads.ShouldBe(1);
    }

    /// <summary>A source whose load waits until the test releases it, so that every reader arrives while the first load is in flight (MINOR of #98).</summary>
    private sealed class HeldSource : ICatalogSource
    {
        private int _loads;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Loads => Volatile.Read(ref _loads);

        public async Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _loads);
            await Release.Task.WaitAsync(cancellationToken);
            return new CatalogSnapshot(Lft202605(), []);
        }
    }

    [Fact]
    public async Task Concurrent_readers_share_one_load()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero));
        var source = new HeldSource();
        using var catalog = new LegalCatalog(source, new TimeProviderClock(time));
        var token = TestContext.Current.CancellationToken;

        // Twenty readers start while the first load is held: all of them must wait for it, none starts another.
        var readers = Enumerable.Range(0, 20).Select(_ => Task.Run(() => catalog.GetHolidaysAsync(2027, token), token)).ToList();
        while (source.Loads == 0)
        {
            await Task.Yield();
        }

        await Task.Delay(50, token);
        readers.ShouldAllBe(static reader => !reader.IsCompleted);
        source.Release.SetResult();
        await Task.WhenAll(readers);

        source.Loads.ShouldBe(1);
    }

    [Fact]
    public async Task A_load_in_flight_when_a_publication_commits_is_used_once_and_never_kept()
    {
        // MINOR of #99: the load started before the commit of the publication read the catalogue without it; after Invalidate it must not stay 5 min.
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero));
        var source = new HeldSource();
        using var catalog = new LegalCatalog(source, new TimeProviderClock(time));
        var token = TestContext.Current.CancellationToken;

        var inFlight = Task.Run(() => catalog.GetHolidaysAsync(2027, token), token);
        while (source.Loads == 0)
        {
            await Task.Yield();
        }

        catalog.Invalidate();
        source.Release.SetResult();
        await inFlight;
        await catalog.GetHolidaysAsync(2027, token);

        source.Loads.ShouldBe(2, "the snapshot of the load that began before the invalidation is not fresh");
        await catalog.GetHolidaysAsync(2027, token);
        source.Loads.ShouldBe(2, "the load after the invalidation is kept");
    }

    [Fact]
    public async Task The_weekly_value_comes_from_the_snapshot()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 12, 1, 12, 0, 0, TimeSpan.Zero));
        using var catalog = new LegalCatalog(new CountingSource(() => new CatalogSnapshot(Lft202605(), [])), new TimeProviderClock(time));

        var week = await catalog.GetWeeklyAsync(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2027, 12, 27), WeekCrossingRule.Prorate, TestContext.Current.CancellationToken);

        week.Minutes.ShouldBe(2_725);
    }
}
