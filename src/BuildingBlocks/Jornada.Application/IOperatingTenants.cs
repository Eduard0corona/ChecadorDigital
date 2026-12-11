using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// The tenants in operation, for the per-tenant jobs of a module that may not consume the contracts of Platform: Integrity depends on no module
/// (05 §3.4, rule 6), yet <c>AnchorDailyRootsJob</c> runs once per tenant (05 §5.6, §9.2). The worker host implements it with the tenant directory of
/// Platform, as the API host implements <see cref="Authorization.ITenantMembers"/> for the modules that may not map the schema of the identity.
/// </summary>
public interface IOperatingTenants
{
    /// <summary>The tenants in operation, in the order of their identifiers.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken);
}
