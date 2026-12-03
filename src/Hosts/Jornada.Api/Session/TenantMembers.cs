using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Api.Session;

/// <summary>
/// <see cref="ITenantMembers"/> over <c>identity.TenantMembership</c>, which <c>jornada_app_role</c> may read (<c>db/security/050_identity.sql</c>). The
/// schema has no row-level security (06 §4.2), so the tenant of the scope is an explicit filter of the query.
/// </summary>
internal sealed class TenantMembers(JornadaIdentityDbContext db, ITenantContext tenantContext) : ITenantMembers
{
    public async ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The members of a tenant are read inside the scope of a tenant.");
        var statuses = await db.Memberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenant.Value && membership.UserId == user.Value)
            .Select(static membership => membership.Status)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return statuses switch
        {
            [] => TenantMemberStatus.None,
            [MembershipStatus.Invited] => TenantMemberStatus.Invited,
            [MembershipStatus.Active] => TenantMemberStatus.Active,
            [MembershipStatus.Suspended] => TenantMemberStatus.Suspended,
            [MembershipStatus.Revoked] => TenantMemberStatus.Revoked,
            _ => throw new InvalidOperationException("A person has one membership per tenant (its key)."),
        };
    }

    public async ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The members of a tenant are read inside the scope of a tenant.");
        var employees = await db.Memberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenant.Value && membership.UserId == user.Value && membership.Status == MembershipStatus.Active)
            .Select(static membership => membership.EmployeeId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return employees switch
        {
            [] or [null] => null,
            [{ } employee] => EmployeeId.From(employee),
            _ => throw new InvalidOperationException("A person has one membership per tenant (its key)."),
        };
    }
}
