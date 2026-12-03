using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// The queries of the structure for other modules (<see cref="IOrganizationQueries"/>), over the tables of the module in the tenant of the request
/// (row-level security and the tenant filter of EF).
/// </summary>
internal sealed class OrganizationQueries(OrganizationDbContext context) : IOrganizationQueries
{
    /// <summary>
    /// The adscription in force on the date of the instant at its work site (<c>ValidFrom ≤ date &lt; ValidTo</c>, the end exclusive), then the labour
    /// relation in force on that same date (<c>HireDate ≤ date ≤ TerminationDate</c>, the last day inclusive). A termination closes both, so from the day after
    /// it there is no context. Around a change of adscription between work sites of different zones, the old one may still be in force in its zone while
    /// the new one already is in its own: the later one counts, as in the view of the worker.
    /// </summary>
    public async ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var adscriptions = await (
                from assignment in context.EmployeeAssignments.AsNoTracking()
                join site in context.WorkSites.AsNoTracking() on assignment.WorkSiteId equals site.Id
                where assignment.EmployeeId == id
                select new Adscription(assignment.WorkSiteId, assignment.ValidFrom, assignment.ValidTo, site.TimeZone))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var inForce = adscriptions
            .Select(adscription => new { Adscription = adscription, Date = instant.InZone(DateTimeZoneProviders.Tzdb[adscription.TimeZone]).Date })
            .Where(static item => item.Adscription.Covers(item.Date.ToDateOnly()))
            .MaxBy(static item => item.Adscription.ValidFrom);
        if (inForce is null)
        {
            return null;
        }

        var day = inForce.Date.ToDateOnly();
        var employment = await context.Employments.AsNoTracking()
            .Where(row => row.EmployeeId == id && row.HireDate <= day && (row.TerminationDate == null || row.TerminationDate >= day))
            .OrderByDescending(static row => row.HireDate)
            .Select(static row => new { row.Id, row.EmployerId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return employment is null
            ? null
            : new PunchContext(employee, employment.Id, employment.EmployerId, inForce.Adscription.WorkSiteId, inForce.Adscription.TimeZone, inForce.Date);
    }

    /// <summary>An adscription with the zone of its work site.</summary>
    private sealed record Adscription(Guid WorkSiteId, DateOnly ValidFrom, DateOnly? ValidTo, string TimeZone)
    {
        public bool Covers(DateOnly day) => ValidFrom <= day && (ValidTo is null || day < ValidTo);
    }
}
