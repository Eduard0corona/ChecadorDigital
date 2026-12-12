using Jornada.Application.Authorization;
using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Access;

/// <summary>
/// The default <see cref="ITenantMembers"/> of a host that does not read the schema <c>identity</c> (the worker): nobody belongs to the tenant, so a role
/// is never assigned there, nobody has an employee record (no own records, no team, no derived direct manager), and the list of the people is empty. Jornada.Api replaces it with the one
/// over <c>identity.TenantMembership</c>.
/// </summary>
internal sealed class NoTenantMembers : ITenantMembers
{
    public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult(TenantMemberStatus.None);

    public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult<EmployeeId?>(null);

    public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult<TenantMember?>(null);

    public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<TenantMember>>([]);
}
