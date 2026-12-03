using Jornada.Application.Authorization;
using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Access;

/// <summary>
/// The default <see cref="ITenantMembers"/> of a host that does not read the schema <c>identity</c> (the worker): nobody belongs to the tenant, so a role
/// is never assigned there. Jornada.Api replaces it with the one over <c>identity.TenantMembership</c>.
/// </summary>
internal sealed class NoTenantMembers : ITenantMembers
{
    public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => ValueTask.FromResult(TenantMemberStatus.None);
}
