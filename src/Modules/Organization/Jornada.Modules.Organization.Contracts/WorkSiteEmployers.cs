using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>A work site and the employers that operate there (<see cref="IOrganizationQueries.GetWorkSiteEmployersAsync"/>): identifiers and dates only.</summary>
/// <param name="WorkSiteId">The work site (06 ENT-WorkSite).</param>
/// <param name="Employers">Each period an employer operated there, by its first day.</param>
public sealed record WorkSiteEmployers(Guid WorkSiteId, IReadOnlyList<EmployerAtWorkSite> Employers);

/// <summary>A period in which an employer operates at a work site (06 ENT-WorkSiteEmployer).</summary>
/// <param name="EmployerId">The employer (06 ENT-Employer).</param>
/// <param name="ValidFrom">The first day it operates there (inclusive).</param>
/// <param name="ValidTo">The first day it no longer does (exclusive, 06 §1.4); null while it does.</param>
public sealed record EmployerAtWorkSite(Guid EmployerId, LocalDate ValidFrom, LocalDate? ValidTo);
