using System.ComponentModel;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Jornada.Modules.Organization.Authorization;

/// <summary>
/// <see cref="IAssignedRoles"/> over <c>org.RoleAssignment</c>: the assignments of the person in the tenant of the scope (row-level security and the tenant
/// filter keep the others out), cached for <see cref="CacheDuration"/> with a key that carries the tenant (05 §4.5, point 5), and filtered by today on
/// every call, so a role that ends at midnight does not outlive its last day by the cache. A revoked assignment is never read; its revocation removes the
/// entry of the person from the cache of this instance (<c>RoleAssignmentEndpoints</c>), and the others see it within <see cref="CacheDuration"/>. A code
/// outside the assignable catalogue is ignored (the check constraint of the table already refuses it): a role never comes from a row that the code does
/// not know.
/// </summary>
internal sealed class AssignedRolesReader(IServiceScopeFactory scopes, ITenantContext tenantContext, HybridCache cache, IClock clock) : IAssignedRoles
{
    /// <summary>05 §8.5: roles are loaded per request from SQL with a cache of 60 seconds; a change is effective within a minute.</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    /// <summary>
    /// SUPUESTO: the validity of an assignment (a date) is read in the zone of Mexico City until the tenant has its own zone (BLK-F1-002: the zone of its
    /// work sites). The days of a role start and end there, one or two hours apart from the other zones of the country.
    /// </summary>
    public static readonly DateTimeZone ValidityZone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    private static readonly HybridCacheEntryOptions EntryOptions = new() { Expiration = CacheDuration, LocalCacheExpiration = CacheDuration };

    /// <summary>The key of the cache of a person in a tenant; the tenant is part of it, so two tenants never share an entry.</summary>
    public static string CacheKey(TenantId tenant, UserId user) => $"jornada:roles:{tenant.Value:N}:{user.Value:N}";

    public async ValueTask<IReadOnlyList<AssignedRole>> GetAsync(UserId user, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The roles of a person are read inside the scope of a tenant.");
        var rows = await cache.GetOrCreateAsync(
            CacheKey(tenant, user),
            (Scopes: scopes, User: user, Tenant: tenant),
            static async (state, token) =>
            {
                // HybridCache runs the factory without the execution context of the caller, so the ambient scope of the tenant does not reach it: without
                // it the tenant filter and row-level security would return nothing. The scope of the same tenant is opened again for its query.
                using var tenantScope = TenantScope.Begin(state.Tenant);

                // Its own scope of DI, so its own context and connection: the callers that join this factory (protection against a stampede) must not
                // depend on the request that started it, which may end or be cancelled first.
                await using var services = state.Scopes.CreateAsyncScope();
                var db = services.ServiceProvider.GetRequiredService<OrganizationDbContext>();
                return new CachedAssignments(
                    await db.RoleAssignments
                        .AsNoTracking()
                        .Where(assignment => assignment.UserId == state.User && assignment.RevokedAtUtc == null)
                        .Select(static assignment => new CachedAssignment(assignment.Role, assignment.ScopeType, assignment.ScopeId, assignment.ValidFrom, assignment.ValidTo))
                        .ToListAsync(token)
                        .ConfigureAwait(false));
            },
            EntryOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var today = clock.GetCurrentInstant().InZone(ValidityZone).Date.ToDateOnly();
        var valid = new List<AssignedRole>();
        foreach (var row in rows.Items.Where(row => row.ValidFrom <= today && (row.ValidTo is null || row.ValidTo >= today)))
        {
            var role = OrganizationDbContext.AssignableRoles.FirstOrDefault(candidate => candidate.Code == row.Role);
            if (role is not null && Enum.GetNames<AssignmentScope>().Contains(row.ScopeType, StringComparer.Ordinal))
            {
                valid.Add(new AssignedRole(role, Enum.Parse<AssignmentScope>(row.ScopeType), row.ScopeId));
            }
        }

        return valid;
    }

    /// <summary>What the cache keeps: the rows as they are in the table, without filtering by date.</summary>
    [ImmutableObject(true)]
    internal sealed record CachedAssignments(IReadOnlyList<CachedAssignment> Items);

    [ImmutableObject(true)]
    internal sealed record CachedAssignment(string Role, string ScopeType, Guid? ScopeId, DateOnly ValidFrom, DateOnly? ValidTo);
}
