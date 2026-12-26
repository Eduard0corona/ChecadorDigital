using Jornada.Application;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Requests.Approvals;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The date of the tenant (BLK-F2-004 part 4h-2b-1; resolution of the owner on <c>PA-F2-004-54</c>; 06 ENT-ApprovalRoute «Versiones y vigencias»): the first
/// day of a new version is tomorrow in <c>Tenant.DefaultTimeZone</c>, never in UTC nor in another zone of Mexico, across midnight and the changes of the
/// hour of the border; a zone that is absent or not valid fails closed.
/// </summary>
public sealed class TenantCalendarTests
{
    private static readonly DateTimeZone MexicoCity = TenantCalendar.Zone("America/Mexico_City")!;
    private static readonly DateTimeZone Cancun = TenantCalendar.Zone("America/Cancun")!;
    private static readonly DateTimeZone Tijuana = TenantCalendar.Zone("America/Tijuana")!;

    [Fact]
    public void PA_F2_004_54_the_first_day_is_tomorrow_in_the_zone_of_the_tenant_and_not_in_utc_or_in_another_zone_of_Mexico()
    {
        // 05:30 UTC of the 15th: already the 15th in UTC and in Cancún, still the 14th in Mexico City and in Tijuana.
        var late = Instant.FromUtc(2027, 1, 15, 5, 30);
        TenantCalendar.FirstDay(late, MexicoCity).ShouldBe(new LocalDate(2027, 1, 15), "the 14th in the tenant: never the date of UTC");
        TenantCalendar.FirstDay(late, Tijuana).ShouldBe(new LocalDate(2027, 1, 15));
        TenantCalendar.FirstDay(late, Cancun).ShouldBe(new LocalDate(2027, 1, 16), "a tenant in Cancún is already on the 15th");
        TenantCalendar.Today(late, MexicoCity).ShouldBe(new LocalDate(2027, 1, 14), "the preview reads the same date");

        // The limit: the last instant of the 14th and the first of the 15th in Mexico City (UTC-6, no change of hour since 2022).
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 1, 15, 5, 59, 59), MexicoCity).ShouldBe(new LocalDate(2027, 1, 15));
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 1, 15, 6, 0), MexicoCity).ShouldBe(new LocalDate(2027, 1, 16));
    }

    [Fact]
    public void PA_F2_004_54_midnight_in_a_zone_of_the_border_follows_its_change_of_hour()
    {
        // Tijuana: UTC-8 until 02:00 of 14 March 2027, UTC-7 after. Midnight of the 14th is 08:00 UTC; midnight of the 15th, already 07:00 UTC.
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 14, 7, 59), Tijuana).ShouldBe(new LocalDate(2027, 3, 14));
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 14, 8, 0), Tijuana).ShouldBe(new LocalDate(2027, 3, 15));
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 15, 6, 59), Tijuana).ShouldBe(new LocalDate(2027, 3, 15));
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 15, 7, 0), Tijuana).ShouldBe(new LocalDate(2027, 3, 16), "with a fixed UTC-8 it would still be the 14th");

        // The same instant, the 15th at 07:00 UTC, is still the 15th at 01:00 in Mexico City: the zone of the tenant decides, not the one of a work site.
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 15, 7, 0), MexicoCity).ShouldBe(new LocalDate(2027, 3, 16));
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 15, 5, 0), MexicoCity).ShouldBe(new LocalDate(2027, 3, 15));
        TenantCalendar.FirstDay(Instant.FromUtc(2027, 3, 15, 5, 0), Tijuana).ShouldBe(new LocalDate(2027, 3, 15));
    }

    [Fact]
    public async Task PA_F2_004_54_a_zone_that_is_absent_or_not_a_zone_of_Mexico_fails_closed()
    {
        foreach (var zone in new[] { null, string.Empty, "UTC", "Etc/GMT+6", "America/Chicago", "america/mexico_city", "Mars/Olympus" })
        {
            TenantCalendar.Zone(zone).ShouldBeNull(zone);
            await Should.ThrowAsync<InvalidOperationException>(() => new TenantCalendar(new Tenant(), new Zones(zone), new Capture()).ZoneAsync(TestContext.Current.CancellationToken));
        }

        (await new TenantCalendar(new Tenant(), new Zones("America/Tijuana"), new Capture()).ZoneAsync(TestContext.Current.CancellationToken)).ShouldBe(Tijuana);
        await Should.ThrowAsync<InvalidOperationException>(
            () => new TenantCalendar(new Tenant(null), new Zones("America/Tijuana"), new Capture()).ZoneAsync(TestContext.Current.CancellationToken), "without a tenant in scope");
    }

    [Fact]
    public async Task PA_F2_004_57_a_zone_that_is_absent_or_not_valid_gives_its_own_signal_without_the_zone_and_a_failure_reading_it_does_not()
    {
        foreach (var (zone, reason) in new[]
        {
            ((string?)null, TenantZoneProblem.Absent), (string.Empty, TenantZoneProblem.Absent), ("  ", TenantZoneProblem.Absent), ("Etc/GMT+6", TenantZoneProblem.Invalid),
            ("America/Chicago", TenantZoneProblem.Invalid), ("Mars/Olympus", TenantZoneProblem.Invalid),
        })
        {
            var tenant = new Tenant();
            var log = new Capture();
            await Should.ThrowAsync<InvalidOperationException>(() => new TenantCalendar(tenant, new Zones(zone), log).ZoneAsync(TestContext.Current.CancellationToken));
            var entry = log.Entries.ShouldHaveSingleItem(zone);
            (entry.Id, entry.Level, entry.Values["Reason"]).ShouldBe((1911, LogLevel.Error, (object?)reason), zone);
            entry.Values.Keys.ShouldBe(["Reason", "{OriginalFormat}"], ignoreOrder: true, "only the bounded reason");
            if (!string.IsNullOrWhiteSpace(zone))
            {
                entry.Message.ShouldNotContain(zone, Case.Insensitive, "never the zone that was read");
            }

            entry.Message.ShouldNotContain(tenant.TenantId!.Value.Value.ToString(), Case.Insensitive, "never the tenant");
        }

        // A valid zone logs nothing; a failure of the database reading it goes up as it is, without the signal of a zone that is not valid.
        var quiet = new Capture();
        await new TenantCalendar(new Tenant(), new Zones("America/Mexico_City"), quiet).ZoneAsync(TestContext.Current.CancellationToken);
        await Should.ThrowAsync<TimeoutException>(() => new TenantCalendar(new Tenant(), new Failing(), quiet).ZoneAsync(TestContext.Current.CancellationToken));
        quiet.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_seeded_routes_start_on_the_date_of_creation_of_the_tenant_in_its_zone_and_without_one_it_fails_closed()
    {
        // 05:30 UTC of 1 March 2026: still the 28th in Mexico City and in Tijuana, already the 1st in Cancún (06 ENT-ApprovalRoute «Rutas iniciales»).
        var created = Instant.FromUtc(2026, 3, 1, 5, 30);
        var token = TestContext.Current.CancellationToken;
        (await new TenantCalendar(new Tenant(), new Zones("America/Mexico_City", created), new Capture()).CreatedOnAsync(token)).ShouldBe(new LocalDate(2026, 2, 28), "never the date of UTC");
        (await new TenantCalendar(new Tenant(), new Zones("America/Tijuana", created), new Capture()).CreatedOnAsync(token)).ShouldBe(new LocalDate(2026, 2, 28));
        (await new TenantCalendar(new Tenant(), new Zones("America/Cancun", created), new Capture()).CreatedOnAsync(token)).ShouldBe(new LocalDate(2026, 3, 1));

        // No date of creation, a zone that is not valid or no tenant in scope: nothing is guessed.
        await Should.ThrowAsync<InvalidOperationException>(() => new TenantCalendar(new Tenant(), new Zones("America/Mexico_City"), new Capture()).CreatedOnAsync(token));
        await Should.ThrowAsync<InvalidOperationException>(() => new TenantCalendar(new Tenant(), new Zones("Etc/GMT+6", created), new Capture()).CreatedOnAsync(token));
        await Should.ThrowAsync<InvalidOperationException>(() => new TenantCalendar(new Tenant(null), new Zones("America/Mexico_City", created), new Capture()).CreatedOnAsync(token));
    }

    private sealed class Tenant(TenantId? tenant) : ITenantContext
    {
        public Tenant()
            : this(Jornada.SharedKernel.TenantId.From(Guid.CreateVersion7()))
        {
        }

        public TenantId? TenantId { get; } = tenant;
    }

    private sealed class Zones(string? zone, Instant? created = null) : ITenantTimeZones
    {
        public Task<string?> FindDefaultTimeZoneAsync(TenantId tenant, CancellationToken cancellationToken) => Task.FromResult(zone);

        public Task<Instant?> FindCreatedAtAsync(TenantId tenant, CancellationToken cancellationToken) => Task.FromResult(created);
    }

    private sealed class Failing : ITenantTimeZones
    {
        public Task<string?> FindDefaultTimeZoneAsync(TenantId tenant, CancellationToken cancellationToken) => throw new TimeoutException("A transient failure.");

        public Task<Instant?> FindCreatedAtAsync(TenantId tenant, CancellationToken cancellationToken) => throw new TimeoutException("A transient failure.");
    }

    private sealed record LogEntry(int Id, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Values);

    private sealed class Capture : ILogger<TenantCalendar>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? pairs.ToDictionary(static pair => pair.Key, static pair => pair.Value) : [];
            Entries.Add(new(eventId.Id, logLevel, formatter(state, exception), values));
        }
    }
}
