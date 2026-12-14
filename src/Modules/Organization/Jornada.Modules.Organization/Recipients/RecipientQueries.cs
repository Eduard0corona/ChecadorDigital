using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Recipients;

/// <summary>
/// <see cref="IRecipientQueries"/> over the tables of the module in the tenant of the scope (row-level security and the tenant filter of EF) and the account
/// of the worker in <c>identity.TenantMembership</c> (<see cref="IEmployeeAccounts"/>; BLK-F1-021 part 21e-1).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 21e-1): a worker whose data is blocked or dissociated (<c>DataLifecycleState</c> other than <c>Active</c>, PRV-023, PRV-024) is no
/// recipient: their data is out of every ordinary use, and a notice about their record is one. A terminated worker with an active account still is: a
/// correction or a resolution about their last workdays reaches them while they can sign in.
/// </remarks>
internal sealed class RecipientQueries(OrganizationDbContext context, IEmployeeAccounts accounts) : IRecipientQueries
{
    public async ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var inUse = await context.Employees.AsNoTracking()
            .AnyAsync(row => row.Id == id && row.DataLifecycleState == EmployeeVocabulary.DataInUse, cancellationToken)
            .ConfigureAwait(false);
        if (!inUse || await accounts.FindActiveUserAsync(employee, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return null;
        }

        var adscriptions = await (
                from assignment in context.EmployeeAssignments.AsNoTracking()
                join site in context.WorkSites.AsNoTracking() on assignment.WorkSiteId equals site.Id
                where assignment.EmployeeId == id
                select new { assignment.ValidFrom, site.TimeZone })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Each adscription read on the date of the instant in the zone of its own work site, the latest one that had started then (as GetDirectManagerAsync).
        var latest = adscriptions
            .Where(adscription => adscription.ValidFrom <= at.InZone(JornadaTzdb.Provider[adscription.TimeZone]).Date.ToDateOnly())
            .MaxBy(static adscription => adscription.ValidFrom);
        return new WorkerRecipient(user, latest?.TimeZone);
    }

    public ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken) => accounts.FindUserAsync(employee, cancellationToken);
}
