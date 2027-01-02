using System.Net;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The synchronous queries other modules make to the structure of the organization (05 §3.4): read only, in the tenant of the request, with identifiers
/// only (never personal data).
/// </summary>
public interface IOrganizationQueries
{
    /// <summary>
    /// The context of a punch of <paramref name="employee"/> at <paramref name="instant"/> (05 §3.4, 10 BLK-F1-002): the labour relation in force, its
    /// employer and the work site of the adscription in force, each on the date of that instant in the zone of that work site. Null when there is none:
    /// a worker not yet hired, one whose termination has taken effect (from the day after it, RF-ADM-015 CA1) or an id that is not a worker of the tenant.
    /// The punch is then not recorded (RN-144, RF-MAR-001 CA3). With the effective rule of verification of that date (BLK-F1-005, RF-VER-010); the
    /// geofences in force (BLK-F1-010) join it with their block.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="instant">The trusted instant of the punch (RN-007).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<PunchContext?> GetPunchContextAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken);

    /// <summary>
    /// The values of the policies of the punch at the level of the tenant (RN-220 for nobody in particular): each one from the tenant, or the default of
    /// 03 §12.3 when the tenant does not set it, on the date of <paramref name="instant"/> in the zone of reference of the country (<c>America/Mexico_City</c>).
    /// For a person without a labour relation in force (<c>GET /time</c>); outside a tenant, the defaults.
    /// </summary>
    /// <param name="instant">The instant.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<PunchPolicies> GetTenantPunchPoliciesAsync(Instant instant, CancellationToken cancellationToken);

    /// <summary>
    /// The values of the <c>Attendance</c> policies that the calculation of the workdays of <paramref name="employee"/> on <paramref name="workdayDate"/> and the
    /// escalation of their missing punches read (RN-220, RN-222, RN-025; BLK-F1-017): each one at the levels where the worker is that date (the employer of the labour relation in force, the work site of
    /// the adscription in force, the teams and the groups of policies), or the default of 03 §12.3. Null when the worker is not placed that date (no
    /// relation or no adscription in force, or an id that is not a worker of the tenant), the same days Scheduling gives no context of a day.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="workdayDate">The date of the workday (<c>WorkdayDate</c>).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<WorkdayPolicies?> GetWorkdayPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken);

    /// <summary>
    /// The values of the <c>Correction</c> policies of <paramref name="employee"/> on <paramref name="workdayDate"/> (RN-220, RN-222; BLK-F1-019): each one at the
    /// levels where the worker is that date, as <see cref="GetWorkdayPoliciesAsync"/>, or the default of 03 §12.3. Null when the worker is not placed that
    /// date (no relation or no adscription in force, or an id that is not a worker of the tenant).
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="workdayDate">The workday that a correction corrects (<c>WorkdayDate</c>).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<CorrectionPolicies?> GetCorrectionPoliciesAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken);

    /// <summary>
    /// The values of the <c>Approval</c> policies of <paramref name="employee"/> on <paramref name="day"/> (RN-201, RN-220, RN-222; BLK-F2-004 part 4i-2b):
    /// each one at the levels where the worker is that date, as <see cref="GetCorrectionPoliciesAsync"/>, or the default of 03 §12.3. Null when the worker
    /// is not placed that date.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="day">The date the route of the approval is resolved on.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<ApprovalPolicies?> GetApprovalPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken);

    /// <summary>
    /// The values of the three keys of the weekly summary of <paramref name="employee"/> on <paramref name="day"/> (RN-169, RN-220, RN-222; BLK-F1-028 part
    /// 28d-1): each one at the levels where the worker is that date, as <see cref="GetCorrectionPoliciesAsync"/>, or the default of 03 §12.3. Null when the
    /// worker is not placed that date.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="day">A date of the week of the summary (the issuing reads the last one on which the worker is placed).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<TimesheetPolicies?> GetTimesheetPoliciesAsync(EmployeeId employee, LocalDate day, CancellationToken cancellationToken);

    /// <summary>
    /// The direct manager of <paramref name="employee"/> at <paramref name="instant"/> (06 ENT-ManagerAssignment, D38): the manager of the assignment in force on
    /// the local date of the instant in the zone of the work site of the adscription in force that day, as <see cref="GetPunchContextAsync"/> reads it.
    /// The approvals of Requests freeze it when they open a step (RN-200: "el jefe directo vigente en la fecha de creación"). Null when the worker has no
    /// direct manager that day, no adscription, or is not a worker of the tenant (A-2: the step goes to HR); <see cref="ReadDirectManagerAsync"/> tells those
    /// apart.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="instant">When the subject was created.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<EmployeeId?> GetDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken);

    /// <summary>
    /// The direct manager of <paramref name="employee"/> at <paramref name="instant"/> with what accredits it (<c>SUPUESTO</c> 271): the adscription in force
    /// at the instant and its local date, as <see cref="GetPunchContextAsync"/> reads them, and the assignment of the manager in force on that date, read
    /// in one statement. It tells apart a manager, a person placed that day without one (A-2) and data that accredit nothing (no adscription in force, or
    /// not a worker of the tenant), which <see cref="GetDirectManagerAsync"/> folds into one null. The opening after the cutover reads it to fail closed on
    /// unknown data instead of reading it as A-2.
    /// </summary>
    /// <param name="employee">The person.</param>
    /// <param name="instant">When the subject was created.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<DirectManagerReading> ReadDirectManagerAsync(EmployeeId employee, Instant instant, CancellationToken cancellationToken);

    /// <summary>
    /// Whom an escalation about the workday of <paramref name="employee"/> on <paramref name="workdayDate"/> goes to at <paramref name="instant"/> (RN-025,
    /// D59, D63; BLK-F1-017 part 17d-3b): <see cref="EscalationRecipient.Manager"/> when the worker has a direct manager in force at the instant (as
    /// <see cref="GetDirectManagerAsync"/> reads it) and that manager was also their direct manager on the date, so the date falls in their scope;
    /// <see cref="EscalationRecipient.Hr"/> otherwise: no manager now (a termination ends the assignments of the worker, D38), none on the date, or a
    /// manager who arrived after it (D63: the new manager sees from the effective date of the transfer). Attendance asks it when it escalates a missing
    /// punch, and Notifications when its reconciliation recovers an escalation whose event was lost, so both decide alike.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (17d-3b): the scope of a manager over a past date is the one the reports read (D54 DD-1 with the rules of D63): the worker is in their
    /// team now and they were the manager of the date. A manager who was the manager of the date, stopped being it and is it again now counts as the manager
    /// of the date, as in the reports. Never an authorization: whoever delivers revalidates it.
    /// </remarks>
    /// <param name="employee">The worker.</param>
    /// <param name="workdayDate">The date of the workday.</param>
    /// <param name="instant">When it escalates.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<EscalationRecipient> GetEscalationRecipientAsync(EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken);

    /// <summary>
    /// A work site of the tenant with the employers that operate there and the days each one does (06 ENT-WorkSiteEmployer, O-3), active or not: the
    /// holidays of a work site add those of its employers (RN-048, BLK-F1-004). Null when no work site of the tenant has that id.
    /// </summary>
    /// <param name="workSite">The work site.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<WorkSiteEmployers?> GetWorkSiteEmployersAsync(Guid workSite, CancellationToken cancellationToken);

    /// <summary>
    /// The name of each work site of the tenant among <paramref name="workSites"/> (06 ENT-WorkSite), active or not, by id: a punch shows the work site it
    /// was recorded at (07 <c>WorkSiteRef</c>, RF-MAR-012). The name is of the company, not personal data. An id that is not a work site of the tenant is
    /// not in the answer.
    /// </summary>
    /// <param name="workSites">The work sites, at most <see cref="MaxWorkSiteNames"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">More than <see cref="MaxWorkSiteNames"/> ids.</exception>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetWorkSiteNamesAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken);

    /// <summary>The most work sites <see cref="GetWorkSiteNamesAsync"/> reads at once: those of a page of punches (07 <c>Limit</c>, 200).</summary>
    public const int MaxWorkSiteNames = 200;

    /// <summary>
    /// The names of workers of the tenant as a list shows them (06 ENT-Employee <c>DisplayName</c>): the column "trabajador" of the inbox of review of
    /// punches (RF-VER-014, REP-018). Personal data: the caller shows each one only to a person whose scope reaches that worker, and never logs it. An id
    /// that is not a worker of the tenant is not in the answer.
    /// </summary>
    /// <param name="employees">The workers, at most <see cref="MaxEmployeeDisplayNames"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">More than <see cref="MaxEmployeeDisplayNames"/> ids.</exception>
    ValueTask<IReadOnlyDictionary<EmployeeId, string>> GetEmployeeDisplayNamesAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken);

    /// <summary>The most workers <see cref="GetEmployeeDisplayNamesAsync"/> reads at once: those of a page of the inbox (07 <c>Limit</c>, 200).</summary>
    public const int MaxEmployeeDisplayNames = 200;

    /// <summary>Whether an employer of the tenant has that id (06 ENT-Employer), active or not.</summary>
    /// <param name="employer">The employer.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<bool> EmployerExistsAsync(Guid employer, CancellationToken cancellationToken);

    /// <summary>
    /// The legal name of an employer of the tenant (06 ENT-Employer <c>LegalName</c>), active or not; null when the tenant has no employer with that id. The
    /// agreement of the electronic record inserts it as <c>{razon_social}</c> when a version is published (BLK-F1-020).
    /// </summary>
    /// <param name="employer">The employer.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<string?> GetEmployerLegalNameAsync(Guid employer, CancellationToken cancellationToken);

    /// <summary>Whether a worker of the tenant has that id (06 ENT-Employee), hired, terminated or not yet hired: an assignment of schedule names them (BLK-F1-004).</summary>
    /// <param name="employee">The worker.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<bool> EmployeeExistsAsync(EmployeeId employee, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a department of the tenant has that id (06 ENT-Department), active or not: the board of the day filters by one (07
    /// <c>GET /dashboards/today?departmentId=</c>, BLK-F1-032 part 32c-1), and one of another tenant is a 404.
    /// </summary>
    /// <param name="department">The department.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<bool> DepartmentExistsAsync(Guid department, CancellationToken cancellationToken);

    /// <summary>Whether a team of the tenant has that id (06 ENT-Team), active or not: an assignment of schedule names it (BLK-F1-004).</summary>
    /// <param name="team">The team.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<bool> TeamExistsAsync(Guid team, CancellationToken cancellationToken);

    /// <summary>Whether a group of policies of the tenant has that id (06 ENT-PolicyGroup), whatever its status: an assignment of schedule names it (RN-040).</summary>
    /// <param name="policyGroup">The group.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<bool> PolicyGroupExistsAsync(Guid policyGroup, CancellationToken cancellationToken);

    /// <summary>
    /// Every labour relation, adscription, membership of a team or a group of policies and direct manager of a worker, each with its period
    /// (06 ENT-Employment, ENT-EmployeeAssignment, ENT-Team, ENT-PolicyGroup, ENT-ManagerAssignment): the effective schedule of a day reads the employer,
    /// the work site, the teams and the groups in force on it (RN-040, BLK-F1-004 and BLK-F1-005), and the attendance of a date its manager (D38,
    /// BLK-F1-032). Null when no worker of the tenant has that id.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<EmployeePlacements?> GetEmployeePlacementsAsync(EmployeeId employee, CancellationToken cancellationToken);

    /// <summary>
    /// The workers with a labour relation in force on some date of <paramref name="dates"/> (06 ENT-Employment: from the hire date to the termination
    /// date, both included), each once and ordered by id: the nightly sweep of the daily fact visits each of them (04 §2.7 step 6, BLK-F1-017 part 17f-3).
    /// </summary>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<EmployeeId>> ListEmployeesInForceAsync(DateInterval dates, CancellationToken cancellationToken);

    /// <summary>
    /// The workers with a labour relation in force at <paramref name="employer"/> on the date of <paramref name="at"/> in the zone of reference of the
    /// country (<c>America/Mexico_City</c>; 06 ENT-Employment: from the hire date to the termination date, both included), each once with their number at
    /// that employer, ordered by number and then by id: the progress of the agreement of the employer lists them (RF-ADM-013 CA1, BLK-F1-020 part 20d-2).
    /// </summary>
    /// <param name="employer">The employer.</param>
    /// <param name="at">The moment whose date counts.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<EmployerWorker>> ListEmployerWorkersAsync(Guid employer, Instant at, CancellationToken cancellationToken);

    /// <summary>
    /// The employers with which <paramref name="employee"/> has a labour relation in force on the date of <paramref name="at"/> in the zone of reference of
    /// the country (<c>America/Mexico_City</c>, the same date as <see cref="ListEmployerWorkersAsync"/>), the one hired last first; empty when they have
    /// none or the worker is not of the tenant: the person accepts the agreement of their employer (RF-ADM-013, BLK-F1-020 part 20f-1).
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="at">The moment whose date counts.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<Guid>> GetEmployersInForceAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken);

    /// <summary>
    /// An employer of the tenant as an export for the authority names it (06 ENT-Employer, ENT-EmployerRegistration): its legal name, its RFC and its
    /// registrations with the IMSS, active or not, each with the work site it belongs to when it has one (RF-AUT-001, BLK-F1-029 part 29f-1). Data of the
    /// company, not personal data. Null when the tenant has no employer with that id.
    /// </summary>
    /// <param name="employer">The employer.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<EmployerProfile?> GetEmployerProfileAsync(Guid employer, CancellationToken cancellationToken);

    /// <summary>
    /// The code and the name of each work site of the tenant among <paramref name="workSites"/> (06 ENT-WorkSite), active or not, by id: the columns
    /// <c>workSite.code</c> and <c>workSite.name</c> of an export (BLK-F1-029 part 29f-1). Data of the company. An id that is not a work site of the tenant
    /// is not in the answer.
    /// </summary>
    /// <param name="workSites">The work sites, at most <see cref="MaxWorkSiteLabels"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">More than <see cref="MaxWorkSiteLabels"/> ids.</exception>
    ValueTask<IReadOnlyDictionary<Guid, WorkSiteLabel>> GetWorkSiteLabelsAsync(IReadOnlyCollection<Guid> workSites, CancellationToken cancellationToken);

    /// <summary>The most work sites <see cref="GetWorkSiteLabelsAsync"/> reads at once (as <see cref="MaxWorkSiteNames"/>).</summary>
    public const int MaxWorkSiteLabels = 200;

    /// <summary>
    /// A page of the labour relations with <paramref name="employer"/> that touch <paramref name="dates"/> (06 ENT-Employment: from the hire date to the
    /// termination date, both included), those that ended within the period included (RF-AUT-001 CA1), each with the number of the worker at the employer
    /// and the adscriptions of the worker that touch it within the dates (BLK-F1-029 part 29f-1). The page holds every such relation of at most
    /// <paramref name="limit"/> workers, those that come after <paramref name="after"/> in the order of the database, ordered by worker and then by hire
    /// date: the next page starts after the last worker of this one, and an empty page is the end. Identifiers, numbers, zones and dates only: the names
    /// come from <see cref="GetEmployeeDisplayNamesAsync"/>.
    /// </summary>
    /// <param name="employer">The employer.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="after">The last worker of the previous page; null for the first one.</param>
    /// <param name="limit">The most workers of the page, from 1 to <see cref="MaxEmployerEmploymentWorkers"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentOutOfRangeException">A limit out of range.</exception>
    ValueTask<IReadOnlyList<EmployerEmployment>> ListEmployerEmploymentsAsync(
        Guid employer,
        DateInterval dates,
        EmployeeId? after,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>The most workers of a page of <see cref="ListEmployerEmploymentsAsync"/> (07 <c>Limit</c>, 200).</summary>
    public const int MaxEmployerEmploymentWorkers = 200;

    /// <summary>
    /// The allowed range (RF-VER-009, 05 §7.6, 06 ENT-AllowedIpRange) that a web punch from <paramref name="address"/> matches: an active range of the whole
    /// organization or of <paramref name="workSite"/>, in force on <paramref name="day"/> (<c>[ValidFrom, ValidTo)</c>), whose first and last addresses
    /// hold the address. When several do, the one of the work site before the one of the organization, then the narrowest, then the smallest id, so the
    /// same punch always names the same range. Null when none does: the method <c>WebIp</c> gives <c>Fail(IpNotAllowed)</c> (RN-142).
    /// </summary>
    /// <param name="workSite">The work site of the punch (its adscription in force, <see cref="PunchContext.WorkSiteId"/>).</param>
    /// <param name="day">The day of the punch in the zone of that work site (<see cref="PunchContext.Date"/>).</param>
    /// <param name="address">The address of the client, as the trusted proxies gave it (SEC-020); an IPv4 address mapped in IPv6 is the IPv4 one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<Guid?> FindAllowedIpRangeAsync(Guid workSite, LocalDate day, IPAddress address, CancellationToken cancellationToken);

    /// <summary>
    /// What the geofences of <paramref name="workSite"/> say of <paramref name="reading"/> at <paramref name="at"/> (RN-142, RF-VER-002, RF-ADM-004): every
    /// version in force at that instant (<c>ValidFrom ≤ at &lt; ValidTo</c>), of an active geofence or of one deactivated after it, combined as ADR-IMP-006
    /// says (inside any is inside; otherwise the nearest). <c>Indeterminate</c> without a version when none was in force there, or when no work site of
    /// the tenant has that id: a rule that asks for a geofence at a work site without one cannot tell (RF-ADM-003 CA2).
    /// </summary>
    /// <param name="workSite">The work site of the punch (its adscription in force, <see cref="PunchContext.WorkSiteId"/>).</param>
    /// <param name="at">The trusted time of the punch (RN-007), or the time a simulation asks for.</param>
    /// <param name="reading">The reading.</param>
    /// <param name="maxAccuracyM"><c>Verification.max_accuracy_m</c> (<see cref="PunchPolicies.MaxAccuracyM"/>), 1 or more.</param>
    /// <param name="marginM"><c>Verification.margin_m</c> (<see cref="PunchPolicies.MarginM"/>), 0 or more.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentOutOfRangeException">A threshold out of its range.</exception>
    ValueTask<GeofenceOutcome> EvaluateGeofencesAsync(
        Guid workSite, Instant at, GeofenceReading reading, int maxAccuracyM, int marginM, CancellationToken cancellationToken);

    /// <summary>
    /// The versions of the geofences of <paramref name="workSite"/> in force at <paramref name="at"/> (<c>ValidFrom ≤ at &lt; ValidTo</c>), the same ones
    /// <see cref="EvaluateGeofencesAsync"/> evaluates, by name and then by version (05 §6.3, BLK-F1-010 part 10e). Empty when none is in force, or when no
    /// work site of the tenant has that id.
    /// </summary>
    /// <param name="workSite">The work site of the worker (<see cref="PunchContext.WorkSiteId"/>).</param>
    /// <param name="at">The instant, the one of the server.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<GeofenceInForce>> GetGeofencesInForceAsync(Guid workSite, Instant at, CancellationToken cancellationToken);
}
