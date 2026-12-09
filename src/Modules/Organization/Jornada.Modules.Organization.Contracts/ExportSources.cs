using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// An employer as an export for the authority names it (<see cref="IOrganizationQueries.GetEmployerProfileAsync"/>; 06 ENT-Employer,
/// ENT-EmployerRegistration): the columns <c>employer.legalName</c>, <c>employer.rfc</c> and <c>employer.registrationNumber</c> (BLK-F1-029 part 29f-1).
/// Data of the company, not personal data.
/// </summary>
/// <param name="EmployerId">The employer.</param>
/// <param name="LegalName">Its legal name (06 <c>LegalName</c>).</param>
/// <param name="Rfc">Its RFC (06 <c>Rfc</c>).</param>
/// <param name="Registrations">Its registrations with the IMSS (06 ENT-EmployerRegistration), active or not, by number and then by id.</param>
public sealed record EmployerProfile(Guid EmployerId, string LegalName, string Rfc, IReadOnlyList<EmployerRegistrationNumber> Registrations)
{
    /// <summary>
    /// The registration a row of <paramref name="workSiteId"/> shows: among those of that work site and those of the whole employer (without a work
    /// site), an active one before an inactive one, then one of the work site before one of the whole employer, then the first by number; null when the
    /// employer has none of them.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-029 part 29f-1): 06 keeps no history of the status of a registration, so its current one decides for every date of the
    /// period; an inactive one is shown only when no active one fits, and a registration of another work site never stands in for the one of the row.
    /// </remarks>
    /// <param name="workSiteId">The work site of the row; null when the row has none.</param>
    public string? RegistrationNumberFor(Guid? workSiteId) => Registrations
        .Where(registration => registration.WorkSiteId is null || registration.WorkSiteId == workSiteId)
        .OrderByDescending(static registration => registration.Active)
        .ThenByDescending(static registration => registration.WorkSiteId is not null)
        .FirstOrDefault()?.Number;
}

/// <summary>A registration of an employer with the IMSS (06 ENT-EmployerRegistration).</summary>
/// <param name="RegistrationId">The registration.</param>
/// <param name="Number">Its number (06 <c>RegistrationNumber</c>).</param>
/// <param name="WorkSiteId">The work site it belongs to; null when it is of the whole employer.</param>
/// <param name="Active">Whether its status is active (06 <c>Status</c>).</param>
public sealed record EmployerRegistrationNumber(Guid RegistrationId, string Number, Guid? WorkSiteId, bool Active);

/// <summary>A work site as an export names it (<see cref="IOrganizationQueries.GetWorkSiteLabelsAsync"/>; 06 ENT-WorkSite): data of the company.</summary>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="Code">Its code (06 <c>Code</c>, the column <c>workSite.code</c>).</param>
/// <param name="Name">Its name (06 <c>Name</c>, the column <c>workSite.name</c>).</param>
public sealed record WorkSiteLabel(Guid WorkSiteId, string Code, string Name);

/// <summary>
/// A labour relation with an employer in an export (<see cref="IOrganizationQueries.ListEmployerEmploymentsAsync"/>): the rows of the data set
/// <c>employees</c> and who the rows of the other data sets are (RF-AUT-001 CA1). Identifiers, the number, zones and dates only.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="EmploymentId">The relation (06 ENT-Employment).</param>
/// <param name="EmployeeNumber">The number of the worker at the employer (06 <c>EmployeeNumber</c>, the column <c>employee.number</c>).</param>
/// <param name="HireDate">The first day of the relation (the column <c>employment.start</c>).</param>
/// <param name="TerminationDate">Its last day worked (inclusive, RF-ADM-015; the column <c>employment.end</c>); null while it is open.</param>
/// <param name="Adscriptions">
/// The adscriptions of the worker (06 ENT-EmployeeAssignment) that touch the relation within the dates asked, each with its whole period, by first day.
/// </param>
public sealed record EmployerEmployment(
    EmployeeId Employee,
    Guid EmploymentId,
    string EmployeeNumber,
    LocalDate HireDate,
    LocalDate? TerminationDate,
    IReadOnlyList<AdscriptionPeriod> Adscriptions);
