using System.Globalization;

namespace Jornada.Identity.Oidc;

/// <summary>The names of the tenants a person chooses from (UX-130, choice of tenant).</summary>
internal interface ITenantDirectory
{
    /// <summary>A display name for each tenant.</summary>
    Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> tenants, CancellationToken cancellationToken);
}

/// <summary>
/// SUPUESTO: the names live in <c>plat.Tenant</c> (06 §3.1), which does not exist yet and which the identity role does not read; until the platform module
/// arrives (with a minimal view for <c>jornada_identity</c>, 05 §4.4), each tenant is shown as "Empresa" and the start of its id.
/// </summary>
internal sealed class UnnamedTenantDirectory : ITenantDirectory
{
    public Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> tenants, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(tenants.ToDictionary(
            static tenant => tenant,
            static tenant => "Empresa " + tenant.ToString("N", CultureInfo.InvariantCulture)[..8].ToUpperInvariant()));
}
