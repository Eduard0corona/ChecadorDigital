using Jornada.SharedKernel;

namespace Jornada.Modules.Platform.Contracts.Tenants;

/// <summary>
/// The tenants of the platform, for the jobs of the worker that run once per tenant (05 §9.2: "por tenant"; BLK-F1-017 part 17d-2). Only identifiers:
/// <c>plat.Tenant</c> has no tenant of its own (06 §4.2), so a platform job reads it without a tenant in scope.
/// </summary>
public interface ITenantDirectory
{
    /// <summary>
    /// The tenants in operation, in the order of their identifiers: <c>Trial</c>, <c>Active</c> and <c>Grace</c> (06 ENT-Tenant), whose workers punch.
    /// <c>SUPUESTO:</c> a <c>Suspended</c> tenant is left out (PA-12: its punches are blocked after the grace), and so are the ones being closed
    /// (<c>Cancelled</c>, <c>Offboarding</c>, <c>Purged</c>).
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken);

    /// <summary>The tenants of <see cref="ListOperatingAsync"/>, in the same order, each with its default zone (BLK-F1-017 part 17f-3).</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken);
}
