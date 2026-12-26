using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Tenants;

/// <summary>
/// The default zone of one tenant (06 §10.1 <c>plat.Tenant.DefaultTimeZone</c>), for the modules that take a date "en la zona del tenant" inside a request
/// or a command of that tenant (06 ENT-ApprovalRoute «Versiones y vigencias»; BLK-F2-004 part 4h-2b-1, resolution of the owner on <c>PA-F2-004-54</c>).
/// <c>plat.Tenant</c> has no tenant of its own (06 §4.2), so it is read by its id; the caller passes the tenant of its scope. Since part 4h-2b-2, also the
/// instant the tenant was created (<c>plat.Tenant.CreatedAtUtc</c>), whose date in that zone is the first day of its seeded routes of approval (06
/// ENT-ApprovalRoute «Rutas iniciales»).
/// </summary>
public interface ITenantTimeZones
{
    /// <summary>The IANA id kept as the default zone of <paramref name="tenant"/>, as it is stored (not checked here), or null when it has no row.</summary>
    /// <param name="tenant">The tenant of the scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<string?> FindDefaultTimeZoneAsync(TenantId tenant, CancellationToken cancellationToken);

    /// <summary>The instant <paramref name="tenant"/> was created (<c>plat.Tenant.CreatedAtUtc</c>), or null when it has no row.</summary>
    /// <param name="tenant">The tenant of the scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<Instant?> FindCreatedAtAsync(TenantId tenant, CancellationToken cancellationToken);
}
