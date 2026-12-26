using Jornada.Application;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The date of the tenant of the scope (06 ENT-ApprovalRoute «Versiones y vigencias»: the first day of a version and the version in force are dates in the
/// zone of the tenant; BLK-F2-004 part 4h-2b-1, resolution of the owner on <c>PA-F2-004-54</c>): its <c>plat.Tenant.DefaultTimeZone</c>, read through
/// <see cref="ITenantTimeZones"/>, never UTC, the zone of the server, of a work site or of the client. A zone that is absent, is not of Mexico or is not
/// in the database of zones fails closed: nothing is written and nothing is answered with a date that was guessed (resolution of <c>PA-F2-004-57</c>: a 500
/// <c>InternalError</c> of the pipeline, no code of its own), with its own signal for operations (<c>EventId</c> 1911) that a failure of the database
/// reading the zone never gives.
/// </summary>
internal sealed partial class TenantCalendar(ITenantContext tenantContext, ITenantTimeZones zones, ILogger<TenantCalendar> logger)
{
    /// <summary>The zone of the tenant of the scope.</summary>
    /// <exception cref="InvalidOperationException">No tenant in scope, or a zone that is absent or not valid (it fails closed).</exception>
    public async Task<DateTimeZone> ZoneAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The date of the tenant is read with its tenant in scope.");

        // A failure reading it (SQL, a timeout) goes up as it is, without this signal: only a zone that was read and is not valid gives it.
        var id = await zones.FindDefaultTimeZoneAsync(tenant, cancellationToken).ConfigureAwait(false);
        if (Zone(id) is { } zone)
        {
            return zone;
        }

        // Only the reason: never the value read (it is data of the tenant that may be damaged), the tenant or its name (D26).
        LogZoneNotValid(logger, string.IsNullOrWhiteSpace(id) ? TenantZoneProblem.Absent : TenantZoneProblem.Invalid);
        throw new InvalidOperationException("The tenant has no valid default zone (06 §10.1): its date is never guessed.");
    }

    /// <summary>
    /// The date the tenant of the scope was created (<c>plat.Tenant.CreatedAtUtc</c>) in its zone (<see cref="ZoneAsync"/>): the first day of its seeded
    /// routes (06 ENT-ApprovalRoute «Rutas iniciales»; part 4h-2b-2). <c>SUPUESTO:</c> the zone is the one the tenant has today, not the one it had when it
    /// was created, which nobody keeps.
    /// </summary>
    /// <exception cref="InvalidOperationException">No tenant in scope, a zone that is absent or not valid, or no row of the tenant (it fails closed).</exception>
    public async Task<LocalDate> CreatedOnAsync(CancellationToken cancellationToken)
    {
        var zone = await ZoneAsync(cancellationToken).ConfigureAwait(false);
        var created = await zones.FindCreatedAtAsync(tenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The tenant in scope has no date of creation: the first day of its routes is never guessed.");
        return Today(created, zone);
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

    [LoggerMessage(
        EventId = 1911,
        Level = LogLevel.Error,
        Message = "The default zone of the tenant in scope is {Reason}: a date of the tenant is never guessed, so the request fails (PA-F2-004-57).")]
    private static partial void LogZoneNotValid(ILogger logger, TenantZoneProblem reason);
}

/// <summary>Why the zone of the tenant is not valid: the bounded reason of <c>EventId</c> 1911 (never the value that was read).</summary>
internal enum TenantZoneProblem
{
    /// <summary>No zone: no row of the tenant, or an empty or blank one.</summary>
    Absent,

    /// <summary>A zone that is not of Mexico or not in the database of zones.</summary>
    Invalid,
}
