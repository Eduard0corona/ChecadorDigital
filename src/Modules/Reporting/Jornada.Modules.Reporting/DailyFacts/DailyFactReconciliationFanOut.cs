using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// The recurring job behind <see cref="DailyFactReconciliationJob"/> (04 §2.7 step 6: "02:00 hora del tenant"; BLK-F1-017 part 17f-3). It runs every hour
/// and enqueues one of them, in the queue <c>recalc</c>, for each tenant in operation whose 02:00 of today, in its default zone, fell within the last hour
/// (<see cref="ITenantDirectory.ListOperatingWithZonesAsync"/>), with its tenant and its zone as arguments. It has no tenant of its own
/// (<see cref="PlatformJobAttribute"/>) and only reads identifiers and zones of tenants.
/// </summary>
/// <remarks>
/// The zones of Mexico are whole hours from UTC, so a run on the hour finds each tenant once a day. When a change of hour skips 02:00 (the zones of the border
/// with daylight saving time), the hour after the gap takes its place, as Hangfire does with a recurring job in a zone.
/// </remarks>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
/// <param name="clock">The clock.</param>
[PlatformJob]
internal sealed class DailyFactReconciliationFanOut(ITenantDirectory tenants, IBackgroundJobClient client, IClock clock)
{
    /// <summary>The hour of the tenant at which its reconciliation starts (04 §2.7 step 6).</summary>
    public static readonly LocalTime StartsAt = new(2, 0);

    /// <summary>Enqueues a <see cref="DailyFactReconciliationJob"/> for each tenant in operation whose 02:00 fell within the last hour.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <remarks>Retried by Hangfire a few times within the hour: enqueuing the job of a tenant twice only reconciles twice.</remarks>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        foreach (var tenant in await tenants.ListOperatingWithZonesAsync(cancellationToken).ConfigureAwait(false))
        {
            if (IsDue(tenant.DefaultTimeZone, now))
            {
                var (id, zone) = (tenant.Id, tenant.DefaultTimeZone);
                client.Enqueue<DailyFactReconciliationJob>(JornadaQueues.Recalc, job => job.RunAsync(id, zone, CancellationToken.None));
            }
        }
    }

    /// <summary>Whether 02:00 of the date of <paramref name="now"/> in the zone (the first instant after it when a gap skips it) is in the last hour.</summary>
    /// <param name="timeZone">The IANA zone of the tenant; one that the database of zones does not know is read as the default zone of <c>plat.Tenant</c>.</param>
    /// <param name="now">The instant of the run.</param>
    internal static bool IsDue(string timeZone, Instant now)
    {
        var zone = DailyFactReconciliationJob.ZoneOf(timeZone);
        var start = now.InZone(zone).Date.At(StartsAt).InZoneLeniently(zone).ToInstant();
        return start <= now && now - start < Duration.FromHours(1);
    }
}
