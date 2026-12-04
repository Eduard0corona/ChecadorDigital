using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// Where a worker punches at one instant and what the punch must pass (<see cref="IOrganizationQueries.GetPunchContextAsync"/>): identifiers, a zone, a
/// date and the rule of verification; never personal data.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="EmploymentId">The labour relation in force (06 ENT-Employment).</param>
/// <param name="EmployerId">The employer of that relation (06 ENT-Employer): the one whose records hold the punch.</param>
/// <param name="WorkSiteId">The work site of the adscription in force (06 ENT-EmployeeAssignment).</param>
/// <param name="TimeZone">The IANA zone of that work site (06 ENT-WorkSite).</param>
/// <param name="Date">
/// The day on which the relation and the adscription are in force: the date of the instant in that zone, except while the next adscription, at a work site
/// of a zone further west, has not started yet in its own zone; then the last day of this one.
/// </param>
/// <param name="VerificationRule">
/// The rule of verification of the worker on <paramref name="Date"/> (RF-VER-010, RN-220), with every mode: the caller picks the mode of the day (RN-140).
/// </param>
public sealed record PunchContext(
    EmployeeId Employee, Guid EmploymentId, Guid EmployerId, Guid WorkSiteId, string TimeZone, LocalDate Date, EffectiveVerificationRule VerificationRule);
