using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Recipients;

/// <summary>
/// <see cref="IRecipientQueries"/> over the tables of the module in the tenant of the scope (row-level security and the tenant filter of EF) and the account
/// of the worker in <c>identity.TenantMembership</c> (<see cref="IEmployeeAccounts"/>; BLK-F1-021 parts 21e-1 and 21e-2); since part 21g-1 also the direct
/// manager and the HR of an escalated missing punch, with the direct manager of <see cref="IOrganizationQueries"/>, the roles of a person as the API reads
/// them (<see cref="AssignedRolesReader"/>) and the scope of a permission over the structure (<see cref="IEmployeeScopeFilter"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 21e-1): a worker whose data is blocked or dissociated (<c>DataLifecycleState</c> other than <c>Active</c>, PRV-023, PRV-024) is no
/// recipient: their data is out of every ordinary use, and a notice about their record is one. A terminated worker with an active account still is: a
/// correction or a resolution about their last workdays reaches them while they can sign in.
/// </remarks>
internal sealed class RecipientQueries(
    OrganizationDbContext context, IEmployeeAccounts accounts, IOrganizationQueries organization, IEmployeeScopeFilter scopes, IClock clock)
    : IRecipientQueries
{
    /// <summary>
    /// Who may receive the notice of an escalated missing punch as HR: only the role <c>HR</c> (RN-025: a tenant administrator only "con permiso explícito
    /// y alcance de RH"), with the scope its grant of <c>Punch.View</c> gives.
    /// </summary>
    private static readonly IReadOnlyCollection<Role> HrAudience = [Roles.HrGeneralist];

    public async ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        if (!await InUseAsync(employee, cancellationToken).ConfigureAwait(false)
            || await accounts.FindActiveUserAsync(employee, cancellationToken).ConfigureAwait(false) is not { } user)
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

        // Each adscription read on the date of the instant in the zone of its own work site, the latest one that had started then, ended or not: only the
        // zone to write a date in (WorkerRecipient), not the adscription in force of GetDirectManagerAsync.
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

    /// <remarks>
    /// Three reads at most before the account: the data of the worker, the direct manager now (<see cref="IOrganizationQueries.GetDirectManagerAsync"/>)
    /// and, only when there is one, the one of the date; then <see cref="EscalationRecipients.Of"/>, the same rule that gave the event its category.
    /// <c>SUPUESTO</c> (<c>PA-021-26</c>): the reach of a manager over the workday of a report is that of <c>Punch.View</c> with the scope <c>Team</c>
    /// (07 §2.3), whose team is today's (<c>org.ManagerClosure</c>), and D63 adds the date: so the manager now who was also the one of the date. The
    /// second factor their role asks for is asked when they open the workday, not here.
    /// </remarks>
    public async ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken)
    {
        if (!await InUseAsync(employee, cancellationToken).ConfigureAwait(false)
            || await organization.GetDirectManagerAsync(employee, at, cancellationToken).ConfigureAwait(false) is not { } managerNow
            || managerNow == employee)
        {
            return null;
        }

        var id = employee.Value;
        var day = workdayDate.ToDateOnly();
        var managerOfDate = await context.ManagerAssignments.AsNoTracking()
            .Where(row => row.EmployeeId == id && row.ValidFrom <= day && (row.ValidTo == null || row.ValidTo > day))
            .Select(static row => (Guid?)row.ManagerEmployeeId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (EscalationRecipients.Of(managerNow, managerOfDate is { } manager ? EmployeeId.From(manager) : null) != EscalationRecipient.Manager
            || !await InUseAsync(managerNow, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return await accounts.FindActiveUserAsync(managerNow, cancellationToken).ConfigureAwait(false);
    }

    /// <remarks>
    /// <para>
    /// One page reads at most <paramref name="limit"/> role assignments <c>HR</c> in force today and not revoked, by id after <paramref name="after"/> (keyset
    /// over the order of <c>uniqueidentifier</c> of SQL Server, in which both the filter and the order run); a user with an assignment of an earlier page was
    /// considered there, so each user is considered once, on the page of their first assignment. Then, for each user: an active account in the tenant
    /// (<see cref="IEmployeeAccounts.FindMembershipAsync"/>), not the worker; all their roles in force as the API reads them
    /// (<see cref="AssignedRolesReader.ReadAsync"/> and <see cref="AssignedRolesReader.Valid"/>, without the cache: the decision is taken now); and the
    /// scope of <c>Punch.View</c> among the role <c>HR</c> (<see cref="PermissionReach.ResolveAsync"/>, as <c>ResolveAmongAsync</c> of the API).
    /// </para>
    /// <para>
    /// <c>SUPUESTO</c> (<c>PA-021-26</c>): "RH con permiso y alcance sobre el historial de esa relación laboral y ese periodo" (RN-025) is read as the
    /// permission that lets HR see the punches of others (<c>Punch.View</c>, <c>O(HrGeneralist)</c> in 07 §2.3), the closest one to the workday of UX-055,
    /// whose endpoint has no permission of its own yet; and its scope as the reports read a past date (D63): the whole tenant reaches it; a unit reaches it
    /// when the worker is in it today (<see cref="IEmployeeScopeFilter.ContainsAsync"/>) and the structure of the worker on that date falls in it: the
    /// employer of the labour relation of the date, the work site or the department (with its subtree) of the adscription of the date, or a team of the
    /// date. A grant over one's own records reaches only oneself, who is never a recipient. The second factor the role asks for is asked when the person
    /// opens the workday, not here. When in doubt the rule gives fewer recipients, never more: the notice then waits as <c>Unroutable</c>.
    /// </para>
    /// </remarks>
    public async ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
        EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, EscalationHrRecipients.MaxLimit);
        var (users, next) = await ListHrAsync(
                new WorkerStructure(employee, [workdayDate]), Permissions.PunchView, after, limit, cancellationToken)
            .ConfigureAwait(false);
        return new EscalationHrRecipients(users, next);
    }

    /// <remarks>
    /// <para>
    /// The same pages and steps as <see cref="ListEscalationHrAsync"/>, with the permission with which HR reads the cases of objection
    /// (<c>Timesheet.Manage</c>, 07 <c>GET /timesheet-objection-cases</c>) and the seven dates of the week instead of one date.
    /// </para>
    /// <para>
    /// <c>SUPUESTO</c> (BLK-F1-028 part 28h-1, "RH del alcance" of 09 §7.2 N-35, D63 DD-1): the same crossing as the reads of the cases (part 28f-1a,
    /// <c>TimesheetWeekReach</c>): the whole tenant reaches the worker; a unit reaches them when the worker is in it today and their structure on at least
    /// one date of the week falls in it. A tenant administrator without the role HR is not "RH del alcance" and gets no notice, though the API lets them
    /// read the case; the worker is never a recipient of the case of their own objection (the conflict of interest of 28a).
    /// </para>
    /// </remarks>
    public async ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
        EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, ObjectionCaseHrRecipients.MaxLimit);
        List<LocalDate> week = [.. Enumerable.Range(0, ObjectionCaseHrRecipients.DaysOfTheWeek).Select(weekStart.PlusDays)];
        var (users, next) = await ListHrAsync(new WorkerStructure(employee, week), Permissions.TimesheetManage, after, limit, cancellationToken)
            .ConfigureAwait(false);
        return new ObjectionCaseHrRecipients(users, next);
    }

    /// <summary>A page of the users of HR who reach the worker of <paramref name="structure"/> with <paramref name="permission"/> (see <see cref="ListEscalationHrAsync"/>).</summary>
    private async Task<(List<UserId> Users, Guid? Next)> ListHrAsync(
        WorkerStructure structure, PermissionCode permission, Guid? after, int limit, CancellationToken cancellationToken)
    {
        if (!await InUseAsync(structure.Worker, cancellationToken).ConfigureAwait(false))
        {
            return ([], null);
        }

        var assignments = HrAssignmentsInForce();
        if (after is { } last)
        {
            assignments = assignments.Where(row => row.Id > last);
        }

        var page = await assignments.OrderBy(static row => row.Id)
            .Select(static row => new { row.Id, row.UserId })
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var next = page.Count == limit ? page[^1].Id : (Guid?)null;
        List<UserId> candidates = [.. page.Select(static row => row.UserId).Distinct()];
        if (after is { } previous && candidates.Count > 0)
        {
            var considered = await HrAssignmentsInForce()
                .Where(row => candidates.Contains(row.UserId) && row.Id <= previous)
                .Select(static row => row.UserId)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            candidates.RemoveAll(considered.Contains);
        }

        var users = new List<UserId>();
        foreach (var user in candidates)
        {
            if (await ReachesAsHrAsync(user, permission, structure, cancellationToken).ConfigureAwait(false))
            {
                users.Add(user);
            }
        }

        return (users, next);
    }

    private Task<bool> InUseAsync(EmployeeId employee, CancellationToken cancellationToken)
    {
        var id = employee.Value;
        return context.Employees.AsNoTracking().AnyAsync(row => row.Id == id && row.DataLifecycleState == EmployeeVocabulary.DataInUse, cancellationToken);
    }

    /// <summary>The role assignments <c>HR</c> not revoked and in force today in the zone of their validity, as <see cref="AssignedRolesReader.Valid"/> reads them.</summary>
    private IQueryable<RoleAssignment> HrAssignmentsInForce()
    {
        var today = clock.GetCurrentInstant().InZone(AssignedRolesReader.ValidityZone).Date.ToDateOnly();
        var hr = Roles.HrGeneralist.Code;
        return context.RoleAssignments.AsNoTracking()
            .Where(row => row.Role == hr && row.RevokedAtUtc == null && row.ValidFrom <= today && (row.ValidTo == null || row.ValidTo >= today));
    }

    /// <summary>
    /// Whether the user <paramref name="user"/> reaches, as HR and with <paramref name="permission"/>, the worker of <paramref name="structure"/> today and on
    /// at least one of its dates (<see cref="ListEscalationHrAsync"/>, <see cref="ListObjectionCaseHrAsync"/>).
    /// </summary>
    private async Task<bool> ReachesAsHrAsync(UserId user, PermissionCode permission, WorkerStructure structure, CancellationToken cancellationToken)
    {
        var (status, own) = await accounts.FindMembershipAsync(user, cancellationToken).ConfigureAwait(false);
        if (status != TenantMemberStatus.Active || own == structure.Worker)
        {
            return false;
        }

        var rows = await AssignedRolesReader.ReadAsync(context, user, own, cancellationToken).ConfigureAwait(false);
        var (scope, held) = await PermissionReach.ResolveAsync(
                AssignedRolesReader.Valid(rows, clock),
                permission,
                PermissionCondition.None,
                HrAudience,
                _ => ValueTask.FromResult(own),
                static _ => ValueTask.FromResult(ManagerReach.DirectReports),
                cancellationToken)
            .ConfigureAwait(false);
        if (!held)
        {
            return false;
        }

        if (scope.IsWholeTenant)
        {
            return true;
        }

        if (scope.Units.IsEmpty || !await scopes.ContainsAsync(scope, structure.Worker, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        foreach (var unit in scope.Units)
        {
            foreach (var date in structure.Dates)
            {
                if (await OnTheDateAsync(unit, structure, date, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether the structure of the worker on <paramref name="date"/> falls in <paramref name="unit"/> (D63, as <c>ReportReach.Reaches</c> reads a row of a date).</summary>
    private async Task<bool> OnTheDateAsync(OrganizationUnit unit, WorkerStructure structure, LocalDate date, CancellationToken cancellationToken)
    {
        if (!structure.Read)
        {
            structure.Placements = await organization.GetEmployeePlacementsAsync(structure.Worker, cancellationToken).ConfigureAwait(false);
            structure.Read = true;
        }

        if (structure.Placements is not { } placements)
        {
            return false;
        }

        switch (unit.Type)
        {
            case AssignmentScope.Employer:
                return placements.EmploymentOn(date)?.EmployerId == unit.Id;
            case AssignmentScope.WorkSite:
                return placements.AdscriptionOn(date)?.WorkSiteId == unit.Id;
            case AssignmentScope.Department:
                if (placements.AdscriptionOn(date)?.DepartmentId is not { } department)
                {
                    return false;
                }

                var ancestor = unit.Id;
                return await context.DepartmentClosures.AsNoTracking()
                    .AnyAsync(link => link.AncestorId == ancestor && link.DescendantId == department, cancellationToken)
                    .ConfigureAwait(false);
            case AssignmentScope.Team:
                return placements.TeamsOn(date).Any(team => team.TeamId == unit.Id);
            default:
                return false;
        }
    }

    /// <summary>
    /// The worker and the dates of one call of <see cref="ListEscalationHrAsync"/> (one date) or <see cref="ListObjectionCaseHrAsync"/> (the week), with their
    /// structure read once, the first time a unit needs it.
    /// </summary>
    private sealed class WorkerStructure(EmployeeId worker, IReadOnlyList<LocalDate> dates)
    {
        public EmployeeId Worker { get; } = worker;

        public IReadOnlyList<LocalDate> Dates { get; } = dates;

        public bool Read { get; set; }

        public EmployeePlacements? Placements { get; set; }
    }
}
