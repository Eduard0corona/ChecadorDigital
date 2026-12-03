using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>Where a worker punches at one instant (<see cref="IOrganizationQueries.GetPunchContextAsync"/>): identifiers, a zone and a date only.</summary>
/// <param name="Employee">The worker.</param>
/// <param name="EmploymentId">The labour relation in force (06 ENT-Employment).</param>
/// <param name="EmployerId">The employer of that relation (06 ENT-Employer): the one whose records hold the punch.</param>
/// <param name="WorkSiteId">The work site of the adscription in force (06 ENT-EmployeeAssignment).</param>
/// <param name="TimeZone">The IANA zone of that work site (06 ENT-WorkSite).</param>
/// <param name="Date">
/// The day on which the relation and the adscription are in force: the date of the instant in that zone, except while the next adscription, at a work site
/// of a zone further west, has not started yet in its own zone; then the last day of this one.
/// </param>
public sealed record PunchContext(EmployeeId Employee, Guid EmploymentId, Guid EmployerId, Guid WorkSiteId, string TimeZone, LocalDate Date);
