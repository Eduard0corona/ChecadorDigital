using System.Globalization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Persistence;

namespace Jornada.Modules.Organization.Structure;

/// <summary>The views of the rows of the structure, with the ETag of each (07 §1.6).</summary>
internal static class StructureViews
{
    public static EmployerView Employer(Employer employer) => new(
        employer.Id,
        employer.LegalName,
        employer.Rfc,
        employer.PersonType,
        employer.TaxRegime,
        PostalAddress.FromJson(employer.FiscalAddressJson),
        employer.LegalRepresentativeName,
        employer.CompanySizeBand,
        employer.ScianCode,
        employer.Jurisdiction,
        employer.RegistrationMandatoryFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        employer.Status,
        EntityTags.Format(employer.RowVersion));

    public static EmployerRegistrationView Registration(EmployerRegistration registration) => new(
        registration.Id,
        registration.EmployerId,
        registration.RegistrationNumber,
        registration.WorkSiteId,
        registration.Status,
        EntityTags.Format(registration.RowVersion));

    public static WorkSiteView WorkSite(WorkSite site, IReadOnlyList<Guid> employerIds) => new(
        site.Id,
        site.Code,
        site.Name,
        site.Kind,
        PostalAddress.FromJson(site.AddressJson),
        site.MunicipalityCode,
        site.Latitude,
        site.Longitude,
        site.TimeZone,
        employerIds,
        site.Status,
        EntityTags.Format(site.RowVersion));

    public static DepartmentView Department(Department department) => new(
        department.Id,
        department.Code,
        department.Name,
        department.ParentId,
        department.Status,
        EntityTags.Format(department.RowVersion));

    public static TeamView Team(Team team) => new(team.Id, team.Name, team.LeaderEmployeeId, team.Status, EntityTags.Format(team.RowVersion));
}
