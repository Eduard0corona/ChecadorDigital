using Jornada.Application;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The date of the tenant of the scope (06 ENT-ApprovalRoute «Versiones y vigencias»: the first day of a version and the version in force are dates in the
/// zone of the tenant; BLK-F2-004 part 4h-2b-1, resolution of the owner on <c>PA-F2-004-54</c>): its <c>plat.Tenant.DefaultTimeZone</c>, read through
/// <see cref="ITenantTimeZones"/>, never UTC, the zone of the server, of a work site or of the client. A zone that is absent, is not of Mexico or is not
/// in the database of zones fails closed: nothing is written and nothing is answered with a date that was guessed.
/// </summary>
internal sealed class TenantCalendar(ITenantContext tenantContext, ITenantTimeZones zones)
{
    /// <summary>The zone of the tenant of the scope.</summary>
    /// <exception cref="InvalidOperationException">No tenant in scope, or a zone that is absent or not valid (it fails closed).</exception>
    public async Task<DateTimeZone> ZoneAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The date of the tenant is read with its tenant in scope.");
        var id = await zones.FindDefaultTimeZoneAsync(tenant, cancellationToken).ConfigureAwait(false);
        return Zone(id) ?? throw new InvalidOperationException("The tenant has no valid default zone (06 §10.1): its date is never guessed.");
    }

    /// <summary>The zone of <paramref name="id"/> when it is a zone of Mexico of the database of zones (06 §10.1, as the creation of a tenant checks it), or null.</summary>
    public static DateTimeZone? Zone(string? id) => id is not null && MexicoTimeZones.All.Contains(id) ? JornadaTzdb.Provider.GetZoneOrNull(id) : null;

    /// <summary>The date of <paramref name="now"/> in <paramref name="zone"/>.</summary>
    public static LocalDate Today(Instant now, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return now.InZone(zone).Date;
    }

    /// <summary>
    /// The first day a new version of a route may take: the day after <see cref="Today"/> (resolution of <c>PA-F2-004-54</c>: never today nor earlier, so
    /// closing the version before it never takes away a day it was already in force).
    /// </summary>
    public static LocalDate FirstDay(Instant now, DateTimeZone zone) => Today(now, zone).PlusDays(1);
}
