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
/// of the worker in <c>identity.TenantMembership</c> (<see cref="IEmployeeAccounts"/>; BLK-F1-021 parts 21e-1 and 21e-2).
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

    /// <remarks>
    /// <para>
    /// One page is two bounded reads: the ids of at most <paramref name="limit"/> workers of the employer, in force on the date and with their data in use,
    /// by id after <paramref name="after"/> (keyset over the order of <c>uniqueidentifier</c> of SQL Server, in which both the filter and the order run);
    /// then the active accounts of those ids (<see cref="IEmployeeAccounts.FindActiveUsersAsync"/>). A page never grows with the employer, and the caller
    /// asks for the next one while <see cref="EmployerWorkerRecipients.Next"/> is set.
    /// </para>
    /// <para>
    /// <c>SUPUESTO</c> (BLK-F1-021 part 21e-2): the date is that of the zone of reference of the country, the same as <c>ListEmployerWorkersAsync</c>, so the
    /// recipients of N-25 are the workers that the progress of the agreement lists; a worker terminated before that date is no longer one of them, and one
    /// hired after it is not one yet.
    /// </para>
    /// </remarks>
    public async ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(
        Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, EmployerWorkerRecipients.MaxLimit);
        var day = at.InZone(OrganizationQueries.ReferenceZone).Date.ToDateOnly();
        var workers =
            from employment in context.Employments.AsNoTracking()
            join employee in context.Employees.AsNoTracking() on employment.EmployeeId equals employee.Id
            where employment.EmployerId == employer
                && employment.HireDate <= day
                && (employment.TerminationDate == null || employment.TerminationDate >= day)
                && employee.DataLifecycleState == EmployeeVocabulary.DataInUse
            select employment.EmployeeId;
        if (after is { } last)
        {
            var lastId = last.Value;
            workers = workers.Where(id => id > lastId);
        }

        var page = await workers.Distinct().OrderBy(static id => id).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
        var users = await accounts.FindActiveUsersAsync([.. page.Select(EmployeeId.From)], cancellationToken).ConfigureAwait(false);
        return new EmployerWorkerRecipients(
            [.. page.Select(EmployeeId.From).Where(users.ContainsKey).Select(id => users[id])],
            page.Count == limit ? EmployeeId.From(page[^1]) : null);
    }
}
