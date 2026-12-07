using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Api.Session;

/// <summary>
/// <see cref="ITenantMembers"/> over <c>identity.TenantMembership</c> and the view <c>identity.TenantMemberDirectory</c>, the two objects of the schema that
/// <c>jornada_app_role</c> may read (<c>db/security/050_identity.sql</c>). The schema has no row-level security (06 §4.2), so the tenant of the scope is an
/// explicit filter of every query.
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

    public async ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken)
    {
        var tenant = Tenant();
        var entries = await db.MemberDirectory.AsNoTracking()
            .Where(entry => entry.TenantId == tenant && entry.UserId == user.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entries switch
        {
            [] => null,
            [var entry] => Member(entry),
            _ => throw new InvalidOperationException("A person has one membership per tenant (its key)."),
        };
    }

    public async ValueTask<IReadOnlyDictionary<UserId, TenantMember>> FindManyAsync(IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(users);
        Guid[] ids = [.. users.Select(static user => user.Value).Distinct()];
        var found = new Dictionary<UserId, TenantMember>(ids.Length);
        if (ids.Length == 0)
        {
            return found;
        }

        var tenant = Tenant();
        var entries = await db.MemberDirectory.AsNoTracking()
            .Where(entry => entry.TenantId == tenant && ids.Contains(entry.UserId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var member in entries.Select(Member))
        {
            if (!found.TryAdd(member.User, member))
            {
                throw new InvalidOperationException("A person has one membership per tenant (its key).");
            }
        }

        return found;
    }

    public async ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = Tenant();
        var entries = db.MemberDirectory.AsNoTracking().Where(entry => entry.TenantId == tenant);
        if (query.Status is { } status)
        {
            var stored = Stored(status);
            entries = entries.Where(entry => entry.Status == stored);
        }

        if (query.Search is { Length: > 0 } search)
        {
            // The start of the name or of one of its words. EF sends the text as a parameter and escapes the wildcards of LIKE in it.
            var word = " " + search;
            entries = entries.Where(entry => entry.DisplayName.StartsWith(search) || entry.DisplayName.Contains(word));
        }

        if (query.After is var (name, after))
        {
            var id = after.Value;
            entries = entries.Where(entry => entry.DisplayName.CompareTo(name) > 0 || (entry.DisplayName == name && entry.UserId > id));
        }

        var page = await entries
            .OrderBy(static entry => entry.DisplayName)
            .ThenBy(static entry => entry.UserId)
            .Take(query.Take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. page.Select(Member)];
    }

    private Guid Tenant() =>
        (tenantContext.TenantId ?? throw new InvalidOperationException("The members of a tenant are read inside the scope of a tenant.")).Value;

    private static TenantMember Member(TenantMemberDirectoryEntry entry) =>
        new(UserId.From(entry.UserId), entry.DisplayName, Status(entry.Status), entry.HasMfa, entry.EmployeeId is { } employee ? EmployeeId.From(employee) : null);

    private static TenantMemberStatus Status(MembershipStatus status) => status switch
    {
        MembershipStatus.Invited => TenantMemberStatus.Invited,
        MembershipStatus.Active => TenantMemberStatus.Active,
        MembershipStatus.Suspended => TenantMemberStatus.Suspended,
        MembershipStatus.Revoked => TenantMemberStatus.Revoked,
        _ => throw new InvalidOperationException("A membership is invited, active, suspended or revoked (CK_TenantMembership_Status)."),
    };

    private static MembershipStatus Stored(TenantMemberStatus status) => status switch
    {
        TenantMemberStatus.Invited => MembershipStatus.Invited,
        TenantMemberStatus.Active => MembershipStatus.Active,
        TenantMemberStatus.Suspended => MembershipStatus.Suspended,
        TenantMemberStatus.Revoked => MembershipStatus.Revoked,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "A membership is invited, active, suspended or revoked."),
    };
}
