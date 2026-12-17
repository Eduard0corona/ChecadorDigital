using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Authorization;

/// <summary>
/// <see cref="IPersonAccess"/> over <c>identity.TenantMembership</c> (<see cref="IEmployeeAccounts"/>, which every host that adds the module may read,
/// <c>db/security/050_identity.sql</c>), <c>org.RoleAssignment</c> and <c>org.ManagerClosure</c>, with the rules of <see cref="AssignedRolesReader"/> and
/// without its cache: a job reads the roles of today when it runs, not those of up to a minute before (BLK-F1-032 part 32i-1).
/// </summary>
internal sealed class PersonAccessReader(OrganizationDbContext context, IEmployeeAccounts accounts, IClock clock) : IPersonAccess
{
    public async ValueTask<PersonAccess> ReadAsync(UserId user, CancellationToken cancellationToken)
    {
        var (status, employee) = await accounts.FindMembershipAsync(user, cancellationToken).ConfigureAwait(false);
        if (status != TenantMemberStatus.Active)
        {
            return new PersonAccess(status, null, []);
        }

        var rows = await AssignedRolesReader.ReadAsync(context, user, employee, cancellationToken).ConfigureAwait(false);
        return new PersonAccess(status, employee, AssignedRolesReader.Valid(rows, clock));
    }
}
