using Jornada.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Identity.Oidc;

/// <summary>The active memberships of a person (06 §3.2): the tenants a token can be issued for.</summary>
internal sealed class TenantMemberships(JornadaIdentityDbContext db)
{
    /// <summary>The tenants where the person has an active membership.</summary>
    public Task<List<Guid>> ActiveTenantsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Memberships.AsNoTracking()
            .Where(membership => membership.UserId == userId && membership.Status == MembershipStatus.Active)
            .Select(static membership => membership.TenantId)
            .ToListAsync(cancellationToken);

    /// <summary>Whether the membership of the person in the tenant is still active.</summary>
    public Task<bool> IsActiveAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken) =>
        db.Memberships.AsNoTracking()
            .AnyAsync(membership => membership.UserId == userId && membership.TenantId == tenantId && membership.Status == MembershipStatus.Active, cancellationToken);
}
