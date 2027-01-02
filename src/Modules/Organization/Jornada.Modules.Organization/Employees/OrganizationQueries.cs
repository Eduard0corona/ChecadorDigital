using System.Net;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Geofences;
using Jornada.Modules.Organization.Domain.Network;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Geofences;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Policies;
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
    /// The zone of reference of the country, for a value of the tenant without a work site to give its zone (as the normative catalogue reads it), and whose
    /// date says which labour relations are in force (also for the recipients of a notification, BLK-F1-021 part 21e-2).
    /// </summary>
    internal static readonly DateTimeZone ReferenceZone = JornadaTzdb.Provider["America/Mexico_City"];

    /// <summary>The status of a registration with the IMSS that is in use (06 ENT-EmployerRegistration <c>Status</c>).</summary>
    private const string ActiveRegistration = "Active";

    /// <summary>
    /// The adscription in force at the instant, then the labour relation in force on its day (<c>HireDate ≤ day ≤ TerminationDate</c>, the last day
    /// inclusive). Each adscription is read on the date of the instant in the zone of its work site, and the one in force is the last one that has
    /// started there, as in the view of the worker (<c>EmployeeData.TodayAsync</c>):
    /// <list type="bullet">
    /// <item>Toward a zone further east, the new one has started while the old one is still on its last day in its own zone: the new one counts.</item>
    /// <item>Toward a zone further west, the old one has ended in its zone while the new one has not started in its own yet (up to three hours): the old
    /// one goes on until then, on its last day, so the punch of a worker with a relation in force is never refused for the zones (D18).</item>
    /// <item>An adscription that ended without another one from that same day (a termination, or the days between two relations) gives no context.</item>
    /// </list>
    /// Then the rule of verification on that date: <c>Verification.rule_id</c> at the levels of that employer, that work site, and the teams and groups of
    /// the worker that day (<see cref="EffectiveVerificationRules"/>).
    /// </summary>
    public async ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var adscriptions = await (
                from assignment in context.EmployeeAssignments.AsNoTracking()
                join site in context.WorkSites.AsNoTracking() on assignment.WorkSiteId equals site.Id
                where assignment.EmployeeId == id
                select new Adscription(assignment.Id, assignment.WorkSiteId, assignment.ValidFrom, assignment.ValidTo, site.TimeZone, site.Name, assignment.DepartmentId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (InForce(adscriptions, instant) is not (var adscription, var date))
        {
            return null;
        }

        var day = date.ToDateOnly();
        var employment = await context.Employments.AsNoTracking()
            .Where(row => row.EmployeeId == id && row.HireDate <= day && (row.TerminationDate == null || row.TerminationDate >= day))
            .OrderByDescending(static row => row.HireDate)
            .Select(static row => new { row.Id, row.EmployerId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (employment is null)
        {
            return null;
        }

        // The rule of verification and the values of the punch of that same date, at the employer and the work site just read (RF-VER-010, RN-220), in one
        // read of the values.
        var placement = await PolicyPlacements.WithMembershipsAsync(context, id, employment.EmployerId, adscription.WorkSiteId, date, cancellationToken)
            .ConfigureAwait(false);
        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, date, PunchPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        var rule = await EffectiveVerificationRules.ResolveAsync(context, placement, date, candidates, cancellationToken).ConfigureAwait(false);
        var policies = PunchPolicyValues.Resolve(candidates, placement, date);
        return new PunchContext(
            employee, employment.Id, employment.EmployerId, adscription.WorkSiteId, adscription.WorkSiteName, adscription.TimeZone, date, rule, policies);
    }

    /// <summary>
    /// One read of the values of the tenant level of the keys of the punch, then the default of each key the tenant does not set. Outside a tenant the filter
    /// of EF and the row-level security read nothing, so every value is the default.
    /// </summary>
    public async ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken)
    {
        var day = instant.InZone(ReferenceZone).Date;
        var candidates = await PolicyPlacements.CandidatesAsync(context, PolicyPlacement.Nobody, day, PunchPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        return PunchPolicyValues.Resolve(candidates, PolicyPlacement.Nobody, day);
    }

    /// <summary>
    /// The placement of the worker on the date (the relation and the adscription in force, the teams and the groups; <see cref="PolicyPlacements.LoadAsync"/>),
    /// then one read of the values of the ten keys at those levels.
    /// </summary>
    public async ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var placements = await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == id).Select(static row => row.Id), workdayDate, cancellationToken)
            .ConfigureAwait(false);
        if (placements is not [var placement])
        {
            return null;
        }

        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, workdayDate, WorkdayPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        return WorkdayPolicyValues.Resolve(candidates, placement, workdayDate);
    }

    /// <summary>
    /// The legacy reading of <see cref="ReadDirectManagerAsync"/>: the manager only when it accredits one; null both without a manager (A-2) and without an
    /// adscription in force or outside the tenant, which the callers before the cutover read alike (HR).
    /// </summary>
    public async ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken) =>
        (await ReadDirectManagerAsync(employee, instant, cancellationToken).ConfigureAwait(false)).Manager;

    /// <summary>
    /// One statement (<see cref="DirectManagerRows"/>): the person in the tenant, their adscriptions with the zone of each work site and their assignments
    /// of a manager, so both come from the same version of the data of the person under RCSI. Then the adscription in force at the instant and its local
    /// date, exactly as <see cref="GetPunchContextAsync"/> reads them (<see cref="InForce"/>), and the assignment in force on that date.
    /// </summary>
    public async ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken)
    {
        var person = await DirectManagerRows(context, employee.Value).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return person is null ? DirectManagerReading.NotPlaced : DirectManagerOn(person.Adscriptions, person.Managers, instant);
    }

    /// <summary>The rows of <see cref="ReadDirectManagerAsync"/> in one statement (<c>AsSingleQuery</c>); none outside the tenant (RLS and the filter of EF).</summary>
    internal static IQueryable<PersonRows> DirectManagerRows(OrganizationDbContext context, Guid id) =>
        context.Employees.AsNoTracking()
            .Where(row => row.Id == id)
            .Select(row => new PersonRows(
                (from assignment in context.EmployeeAssignments
                 join site in context.WorkSites on assignment.WorkSiteId equals site.Id
                 where assignment.EmployeeId == id
                 select new Adscription(assignment.Id, assignment.WorkSiteId, assignment.ValidFrom, assignment.ValidTo, site.TimeZone, site.Name, assignment.DepartmentId))
                    .ToList(),
                context.ManagerAssignments
                    .Where(manager => manager.EmployeeId == id)
                    .Select(static manager => new ManagerRow(manager.Id, manager.ManagerEmployeeId, manager.ValidFrom, manager.ValidTo))
                    .ToList()))
            .AsSingleQuery();

    /// <summary>The reading over the rows of one person: not placed without an adscription in force, else with or without the manager of its date.</summary>
    internal static DirectManagerReading DirectManagerOn(List<Adscription> adscriptions, IReadOnlyList<ManagerRow> managers, Instant instant)
    {
        if (InForce(adscriptions, instant) is not (var adscription, var date))
        {
            return DirectManagerReading.NotPlaced;
        }

        var day = date.ToDateOnly();
        var manager = managers.Where(row => row.ValidFrom <= day && (row.ValidTo is not { } to || to > day)).MaxBy(static row => row.ValidFrom);
        return manager is null
            ? DirectManagerReading.WithoutManager(adscription.Id, date)
            : DirectManagerReading.WithManager(adscription.Id, date, manager.Id, EmployeeId.From(manager.ManagerEmployeeId));
    }

    /// <summary>The direct manager now (<see cref="GetDirectManagerAsync"/>) and, only when there is one, the one of the date: two reads at most.</summary>
    public async ValueTask<EscalationRecipient> GetEscalationRecipientAsync(
        EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken)
    {
        if (await GetDirectManagerAsync(employee, instant, cancellationToken).ConfigureAwait(false) is not { } managerNow)
        {
            return EscalationRecipient.Hr;
        }

        var id = employee.Value;
        var day = workdayDate.ToDateOnly();
        var managerOfDate = await context.ManagerAssignments.AsNoTracking()
            .Where(row => row.EmployeeId == id && row.ValidFrom <= day && (row.ValidTo == null || row.ValidTo > day))
            .Select(static row => (Guid?)row.ManagerEmployeeId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return EscalationRecipients.Of(managerNow, managerOfDate is { } managerId ? EmployeeId.From(managerId) : null);
    }

    /// <summary>The placement of the worker on the date, as <see cref="GetWorkdayPoliciesAsync"/>, then one read of the values of the six keys at those levels.</summary>
    public async ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var placements = await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == id).Select(static row => row.Id), workdayDate, cancellationToken)
            .ConfigureAwait(false);
        if (placements is not [var placement])
        {
            return null;
        }

        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, workdayDate, CorrectionPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        return CorrectionPolicyValues.Resolve(candidates, placement, workdayDate);
    }

    /// <summary>The placement of the worker on the date, as <see cref="GetCorrectionPoliciesAsync"/>, then one read of the values of the approvals.</summary>
    public async ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var placements = await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == id).Select(static row => row.Id), day, cancellationToken)
            .ConfigureAwait(false);
        if (placements is not [var placement])
        {
            return null;
        }

        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, day, ApprovalPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        return ApprovalPolicyValues.Resolve(candidates, placement, day);
    }

    /// <summary>The placement of the worker on the date, as <see cref="GetCorrectionPoliciesAsync"/>, then one read of the values of the three keys.</summary>
    public async ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        var placements = await PolicyPlacements.LoadAsync(context, context.Employees.Where(row => row.Id == id).Select(static row => row.Id), day, cancellationToken)
            .ConfigureAwait(false);
        if (placements is not [var placement])
        {
            return null;
        }

        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, day, TimesheetPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        return TimesheetPolicyValues.Resolve(candidates, placement, day);
    }

    public async ValueTask<IReadOnlyDictionary<EmployeeId, string>> GetEmployeeDisplayNamesAsync(
        IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employees);
        if (employees.Count > IOrganizationQueries.MaxEmployeeDisplayNames)
        {
            throw new ArgumentException($"At most {IOrganizationQueries.MaxEmployeeDisplayNames} workers are read at once.", nameof(employees));
        }

        if (employees.Count == 0)
        {
            return new Dictionary<EmployeeId, string>();
        }

        Guid[] wanted = [.. employees.Select(static employee => employee.Value).Distinct()];
        var rows = await context.Employees.AsNoTracking()
            .Where(employee => wanted.Contains(employee.Id))
            .Select(static employee => new { employee.Id, employee.DisplayName })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(static row => EmployeeId.From(row.Id), static row => row.DisplayName);
    }

    /// <summary>An adscription with the zone of its work site.</summary>
    /// <summary>The work site, then its rows of <c>org.WorkSiteEmployer</c>, every period of every employer, by first day.</summary>
    public async ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workSites);
        if (workSites.Count > IOrganizationQueries.MaxWorkSiteNames)
        {
            throw new ArgumentException($"At most {IOrganizationQueries.MaxWorkSiteNames} work sites are read at once.", nameof(workSites));
        }

        if (workSites.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        Guid[] wanted = [.. workSites.Distinct()];
        return await context.WorkSites.AsNoTracking()
            .Where(site => wanted.Contains(site.Id))
            .ToDictionaryAsync(static site => site.Id, static site => site.Name, cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken)
    {
        if (!await context.WorkSites.AsNoTracking().AnyAsync(site => site.Id == workSite, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var periods = await context.WorkSiteEmployers.AsNoTracking()
            .Where(link => link.WorkSiteId == workSite)
            .OrderBy(static link => link.ValidFrom)
            .ThenBy(static link => link.EmployerId)
            .Select(static link => new { link.EmployerId, link.ValidFrom, link.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new WorkSiteEmployers(
            workSite,
            [.. periods.Select(static link => new EmployerAtWorkSite(link.EmployerId, LocalDate.FromDateOnly(link.ValidFrom), link.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null))]);
    }

    /// <inheritdoc />
    public async ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken) =>
        await context.Employers.AsNoTracking().AnyAsync(row => row.Id == employer, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string?> GetEmployerLegalNameAsync(Guid employer, CancellationToken cancellationToken) =>
        await context.Employers.AsNoTracking()
            .Where(row => row.Id == employer)
            .Select(static row => row.LegalName)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        return await context.Employees.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> DepartmentExistsAsync(Guid department, CancellationToken cancellationToken) =>
        await context.Departments.AsNoTracking().AnyAsync(row => row.Id == department, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken) =>
        await context.Teams.AsNoTracking().AnyAsync(row => row.Id == team, cancellationToken).ConfigureAwait(false);

    public async ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken) =>
        await context.PolicyGroups.AsNoTracking().AnyAsync(row => row.Id == policyGroup, cancellationToken).ConfigureAwait(false);

    /// <summary>The workers of the rows of <c>org.Employment</c> whose period touches the dates, each once.</summary>
    public async ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var employees = await context.Employments.AsNoTracking()
            .Where(row => row.HireDate <= last && (row.TerminationDate == null || row.TerminationDate >= first))
            .Select(static row => row.EmployeeId)
            .Distinct()
            .OrderBy(static id => id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. employees.Select(EmployeeId.From)];
    }

    public async ValueTask<IReadOnlyList<EmployerWorker>> ListEmployerWorkersAsync(Guid employer, Instant at, CancellationToken cancellationToken)
    {
        var day = at.InZone(ReferenceZone).Date.ToDateOnly();
        var rows = await context.Employments.AsNoTracking()
            .Where(row => row.EmployerId == employer && row.HireDate <= day && (row.TerminationDate == null || row.TerminationDate >= day))
            .Select(static row => new { row.EmployeeId, row.EmployeeNumber })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // One relation in force per worker and employer (a rehire starts after the termination); the first number is kept if the data ever said otherwise.
        return [.. rows.OrderBy(static row => row.EmployeeNumber, StringComparer.Ordinal).ThenBy(static row => row.EmployeeId)
            .DistinctBy(static row => row.EmployeeId)
            .Select(static row => new EmployerWorker(EmployeeId.From(row.EmployeeId), row.EmployeeNumber))];
    }

    /// <summary>The relations of the worker in force on the date, by hire date from the last one (one per employer, as in the list of the workers).</summary>
    public async ValueTask<IReadOnlyList<Guid>> GetEmployersInForceAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken)
    {
        var day = at.InZone(ReferenceZone).Date.ToDateOnly();
        var id = employee.Value;
        var rows = await context.Employments.AsNoTracking()
            .Where(row => row.EmployeeId == id && row.HireDate <= day && (row.TerminationDate == null || row.TerminationDate >= day))
            .Select(static row => new { row.EmployerId, row.HireDate })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.OrderByDescending(static row => row.HireDate).ThenBy(static row => row.EmployerId).Select(static row => row.EmployerId).Distinct()];
    }

    /// <summary>The employer, then its rows of <c>org.EmployerRegistration</c>, by number and then by id.</summary>
    public async ValueTask<EmployerProfile?> GetEmployerProfileAsync(Guid employer, CancellationToken cancellationToken)
    {
        var row = await context.Employers.AsNoTracking()
            .Where(candidate => candidate.Id == employer)
            .Select(static candidate => new { candidate.LegalName, candidate.Rfc })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var registrations = await context.EmployerRegistrations.AsNoTracking()
            .Where(registration => registration.EmployerId == employer)
            .Select(static registration => new { registration.Id, registration.RegistrationNumber, registration.WorkSiteId, registration.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new EmployerProfile(
            employer,
            row.LegalName,
            row.Rfc,
            [.. registrations.OrderBy(static registration => registration.RegistrationNumber, StringComparer.Ordinal).ThenBy(static registration => registration.Id)
                .Select(static registration => new EmployerRegistrationNumber(
                    registration.Id,
                    registration.RegistrationNumber,
                    registration.WorkSiteId,
                    registration.Status == ActiveRegistration))]);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<Guid, WorkSiteLabel>> GetWorkSiteLabelsAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workSites);
        if (workSites.Count > IOrganizationQueries.MaxWorkSiteLabels)
        {
            throw new ArgumentException($"At most {IOrganizationQueries.MaxWorkSiteLabels} work sites are read at once.", nameof(workSites));
        }

        if (workSites.Count == 0)
        {
            return new Dictionary<Guid, WorkSiteLabel>();
        }

        Guid[] wanted = [.. workSites.Distinct()];
        return await context.WorkSites.AsNoTracking()
            .Where(site => wanted.Contains(site.Id))
            .Select(static site => new WorkSiteLabel(site.Id, site.Code, site.Name))
            .ToDictionaryAsync(static site => site.WorkSiteId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The workers of the page (the distinct <c>EmployeeId</c> of the rows of <c>org.Employment</c> of the employer that touch the dates, after the cursor,
    /// ordered and cut in the database so the cursor and the order agree), then their relations and their adscriptions with the zone of the work site.
    /// </summary>
    public async ValueTask<IReadOnlyList<EmployerEmployment>> ListEmployerEmploymentsAsync(
        Guid employer,
        DateInterval dates,
        EmployeeId? after,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IOrganizationQueries.MaxEmployerEmploymentWorkers);
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var touching = context.Employments.AsNoTracking()
            .Where(row => row.EmployerId == employer && row.HireDate <= last && (row.TerminationDate == null || row.TerminationDate >= first));
        if (after is { } cursor)
        {
            var previous = cursor.Value;
            touching = touching.Where(row => row.EmployeeId > previous);
        }

        var workers = await touching.Select(static row => row.EmployeeId)
            .Distinct()
            .OrderBy(static id => id)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (workers.Count == 0)
        {
            return [];
        }

        var employments = await context.Employments.AsNoTracking()
            .Where(row => row.EmployerId == employer
                && workers.Contains(row.EmployeeId)
                && row.HireDate <= last
                && (row.TerminationDate == null || row.TerminationDate >= first))
            .Select(static row => new { row.Id, row.EmployeeId, row.EmployeeNumber, row.HireDate, row.TerminationDate })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var adscriptions = await (
                from assignment in context.EmployeeAssignments.AsNoTracking()
                join site in context.WorkSites.AsNoTracking() on assignment.WorkSiteId equals site.Id
                where workers.Contains(assignment.EmployeeId) && assignment.ValidFrom <= last && (assignment.ValidTo == null || assignment.ValidTo > first)
                select new { assignment.EmployeeId, assignment.WorkSiteId, site.TimeZone, assignment.ValidFrom, assignment.ValidTo, assignment.DepartmentId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var order = workers.Select(static (id, index) => (id, index)).ToDictionary(static pair => pair.id, static pair => pair.index);
        return [.. employments
            .OrderBy(row => order[row.EmployeeId])
            .ThenBy(static row => row.HireDate)
            .ThenBy(static row => row.Id)
            .Select(row =>
            {
                // The adscriptions that touch the relation within the dates: [from, to] against the half-open period of each adscription.
                var from = row.HireDate > first ? row.HireDate : first;
                var to = row.TerminationDate is { } end && end < last ? end : last;
                return new EmployerEmployment(
                    EmployeeId.From(row.EmployeeId),
                    row.Id,
                    row.EmployeeNumber,
                    LocalDate.FromDateOnly(row.HireDate),
                    row.TerminationDate is { } termination ? LocalDate.FromDateOnly(termination) : null,
                    [.. adscriptions
                        .Where(adscription => adscription.EmployeeId == row.EmployeeId
                            && adscription.ValidFrom <= to
                            && (adscription.ValidTo is not { } validTo || validTo > from))
                        .OrderBy(static adscription => adscription.ValidFrom)
                        .Select(static adscription => new AdscriptionPeriod(
                            adscription.WorkSiteId,
                            adscription.TimeZone,
                            LocalDate.FromDateOnly(adscription.ValidFrom),
                            adscription.ValidTo is { } validTo ? LocalDate.FromDateOnly(validTo) : null,
                            adscription.DepartmentId))]);
            })];
    }

    /// <summary>
    /// The worker, then all their rows of <c>org.Employment</c>, <c>org.EmployeeAssignment</c> (with the zone of the work site and the department),
    /// <c>org.TeamMembership</c>, <c>org.PolicyGroupMembership</c> (with the priority of the group) and <c>org.ManagerAssignment</c>.
    /// </summary>
    public async ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        if (!await context.Employees.AsNoTracking().AnyAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var employments = await context.Employments.AsNoTracking()
            .Where(row => row.EmployeeId == id)
            .OrderBy(static row => row.HireDate)
            .Select(static row => new { row.Id, row.EmployerId, row.HireDate, row.TerminationDate })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var adscriptions = await (
                from assignment in context.EmployeeAssignments.AsNoTracking()
                join site in context.WorkSites.AsNoTracking() on assignment.WorkSiteId equals site.Id
                where assignment.EmployeeId == id
                orderby assignment.ValidFrom
                select new Adscription(assignment.Id, assignment.WorkSiteId, assignment.ValidFrom, assignment.ValidTo, site.TimeZone, site.Name, assignment.DepartmentId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var teams = await context.TeamMemberships.AsNoTracking()
            .Where(row => row.EmployeeId == id)
            .OrderBy(static row => row.ValidFrom)
            .ThenBy(static row => row.TeamId)
            .Select(static row => new { row.TeamId, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var groups = await (
                from membership in context.PolicyGroupMemberships.AsNoTracking()
                join policyGroup in context.PolicyGroups.AsNoTracking() on membership.PolicyGroupId equals policyGroup.Id
                where membership.EmployeeId == id
                orderby membership.ValidFrom, membership.PolicyGroupId
                select new { membership.PolicyGroupId, policyGroup.Priority, membership.ValidFrom, membership.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var managers = await context.ManagerAssignments.AsNoTracking()
            .Where(row => row.EmployeeId == id)
            .OrderBy(static row => row.ValidFrom)
            .Select(static row => new { row.ManagerEmployeeId, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new EmployeePlacements(
            employee,
            [.. employments.Select(static row => new EmploymentPeriod(row.Id, row.EmployerId, LocalDate.FromDateOnly(row.HireDate), Date(row.TerminationDate)))],
            [.. adscriptions.Select(static row => new AdscriptionPeriod(row.WorkSiteId, row.TimeZone, LocalDate.FromDateOnly(row.ValidFrom), Date(row.ValidTo), row.DepartmentId))],
            [.. teams.Select(static row => new TeamPeriod(row.TeamId, LocalDate.FromDateOnly(row.ValidFrom), Date(row.ValidTo)))],
            [.. groups.Select(static row => new PolicyGroupPeriod(row.PolicyGroupId, row.Priority, LocalDate.FromDateOnly(row.ValidFrom), Date(row.ValidTo)))],
            [.. managers.Select(static row => new ManagerPeriod(EmployeeId.From(row.ManagerEmployeeId), LocalDate.FromDateOnly(row.ValidFrom), Date(row.ValidTo)))]);
    }

    /// <summary>
    /// The active ranges of the organization and of the work site in force on the day, of the family of the address, read whole (a tenant has a few), and
    /// then <see cref="AllowedIpRangeMatch.Best"/>: SQL Server would compare the <c>varbinary</c> addresses as well, but EF does not translate it.
    /// </summary>
    public async ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, IPAddress address, CancellationToken cancellationToken)
    {
        var bytes = AllowedIpRangeMatch.Bytes(address);
        var family = AllowedIpRangeMatch.Family(bytes);
        var date = day.ToDateOnly();
        var tenant = nameof(IpRangeScope.Tenant);
        var site = nameof(IpRangeScope.WorkSite);
        var candidates = await context.AllowedIpRanges.AsNoTracking()
            .Where(row => row.Status == Structure.StructureVocabulary.Active
                && row.Family == family
                && row.ValidFrom <= date
                && (row.ValidTo == null || date < row.ValidTo)
                && (row.ScopeType == tenant || (row.ScopeType == site && row.ScopeId == workSite)))
            .Select(static row => new { row.Id, row.ScopeType, row.RangeStart, row.RangeEnd })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return AllowedIpRangeMatch.Best(
            candidates.Select(row => new AllowedIpRangeCandidate(row.Id, row.ScopeType == site ? IpRangeScope.WorkSite : IpRangeScope.Tenant, row.RangeStart, row.RangeEnd)),
            bytes);
    }

    private static LocalDate? Date(DateOnly? value) => value is { } day ? LocalDate.FromDateOnly(day) : null;

    /// <summary>The rows of one person that <see cref="ReadDirectManagerAsync"/> reads.</summary>
    internal sealed record PersonRows(List<Adscription> Adscriptions, List<ManagerRow> Managers);

    /// <summary>An assignment of a manager (06 ENT-ManagerAssignment), <c>ValidTo</c> exclusive.</summary>
    internal sealed record ManagerRow(Guid Id, Guid ManagerEmployeeId, DateOnly ValidFrom, DateOnly? ValidTo);

    internal sealed record Adscription(Guid Id, Guid WorkSiteId, DateOnly ValidFrom, DateOnly? ValidTo, string TimeZone, string WorkSiteName, Guid? DepartmentId);

    /// <summary>
    /// The adscription in force at <paramref name="instant"/> and its local date (the rule of <see cref="GetPunchContextAsync"/>): each adscription is read
    /// on the date of the instant in the zone of its work site, and the candidate is the last one that has started there. When it has ended in its zone
    /// (<c>ValidTo</c> exclusive), only a successor from that same day that has not started in its own zone yet keeps it going, on its last day (D18);
    /// otherwise (a termination, the days between two relations) there is none.
    /// </summary>
    internal static (Adscription Adscription, LocalDate Date)? InForce(List<Adscription> adscriptions, Instant instant)
    {
        // A reference type for MaxBy: over value tuples it throws on an empty sequence (none started yet, or none at all) instead of giving null.
        var latest = adscriptions
            .Select(adscription => new { Adscription = adscription, Date = instant.InZone(JornadaTzdb.Provider[adscription.TimeZone]).Date })
            .Where(static item => item.Adscription.ValidFrom <= item.Date.ToDateOnly())
            .MaxBy(static item => item.Adscription.ValidFrom);
        if (latest is null)
        {
            return null;
        }

        if (latest.Adscription.ValidTo is { } end && latest.Date.ToDateOnly() >= end)
        {
            return adscriptions.Exists(next => next.ValidFrom == end) ? (latest.Adscription, LocalDate.FromDateOnly(end.AddDays(-1))) : null;
        }

        return (latest.Adscription, latest.Date);
    }

    public async ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
        Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken) =>
        await GeofenceChecks.EvaluateAsync(context, workSite, at, reading, new GeofenceThresholds(maxAccuracyM, marginM), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken) =>
        await GeofenceChecks.InForceAsync(context, workSite, at, cancellationToken).ConfigureAwait(false);
}
