namespace Jornada.Modules.Organization.Structure;

// The bodies of API-Admin-Organization for the structure of BLK-F1-002 part 2a: employers, their registrations with the IMSS and work sites (07). A PUT
// replaces the whole editable DTO (07 §1.1), so the same draft creates and edits. The members of a request are nullable because System.Text.Json does
// not enforce the annotations: the validator says what is missing. Every view carries its etag (07 §1.6: "<RowVersion in base64url>"), the value that a
// PUT or a deactivation sends back in If-Match, as the item of a list needs it as much as the response of a GET.

/// <summary>An employer as human resources capture it (RF-ADM-002).</summary>
/// <param name="LegalName">The legal name (razón social), as the SAT has it.</param>
/// <param name="Rfc">The RFC: 12 characters for a legal person, 13 for a natural person, in upper case.</param>
/// <param name="PersonType"><c>Moral</c> (legal person) or <c>Physical</c> (natural person).</param>
/// <param name="TaxRegime">The key of its fiscal regime in the catalogue of the SAT (c_RegimenFiscal, three digits), when known.</param>
/// <param name="FiscalAddress">The fiscal address.</param>
/// <param name="LegalRepresentativeName">The name of the legal representative, when there is one.</param>
/// <param name="CompanySizeBand">The size band (RN-240), only when the instrument of the STPS in force declares bands.</param>
/// <param name="ScianCode">The code of its activity in the SCIAN (2 to 6 digits), when known.</param>
/// <param name="Jurisdiction"><c>Federal</c> or <c>Local</c> labour jurisdiction (RN-240).</param>
internal sealed record EmployerDraft(
    string? LegalName,
    string? Rfc,
    string? PersonType,
    string? TaxRegime,
    PostalAddress? FiscalAddress,
    string? LegalRepresentativeName,
    string? CompanySizeBand,
    string? ScianCode,
    string? Jurisdiction);

/// <summary>An employer of the tenant.</summary>
/// <param name="Id">Its id.</param>
/// <param name="LegalName">The legal name.</param>
/// <param name="Rfc">The RFC.</param>
/// <param name="PersonType"><c>Moral</c> or <c>Physical</c>.</param>
/// <param name="TaxRegime">The key of its fiscal regime.</param>
/// <param name="FiscalAddress">The fiscal address.</param>
/// <param name="LegalRepresentativeName">The legal representative.</param>
/// <param name="CompanySizeBand">The size band.</param>
/// <param name="ScianCode">The code of its activity.</param>
/// <param name="Jurisdiction"><c>Federal</c> or <c>Local</c>.</param>
/// <param name="RegistrationMandatoryFrom">
/// The date from which RN-240 obliges it to keep the record, as the last instrument of the STPS published says; null until one says it.
/// </param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
/// <param name="Etag">Its version, for If-Match.</param>
internal sealed record EmployerView(
    Guid Id,
    string LegalName,
    string Rfc,
    string PersonType,
    string? TaxRegime,
    PostalAddress FiscalAddress,
    string? LegalRepresentativeName,
    string? CompanySizeBand,
    string? ScianCode,
    string Jurisdiction,
    string? RegistrationMandatoryFrom,
    string Status,
    string Etag);

/// <summary>A page of employers, by legal name (07 §1.5).</summary>
/// <param name="Items">The employers.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record EmployerPage(IReadOnlyList<EmployerView> Items, string? NextCursor);

/// <summary>A registration of an employer with the IMSS.</summary>
/// <param name="RegistrationNumber">The number of the registration: 11 characters, a letter or digit and ten digits.</param>
/// <param name="WorkSiteId">The work site it belongs to, when it is of one.</param>
internal sealed record EmployerRegistrationDraft(string? RegistrationNumber, Guid? WorkSiteId);

/// <summary>A registration of an employer with the IMSS.</summary>
/// <param name="Id">Its id.</param>
/// <param name="EmployerId">The employer.</param>
/// <param name="RegistrationNumber">The number.</param>
/// <param name="WorkSiteId">The work site it belongs to.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
/// <param name="Etag">Its version, for If-Match.</param>
internal sealed record EmployerRegistrationView(Guid Id, Guid EmployerId, string RegistrationNumber, Guid? WorkSiteId, string Status, string Etag);

/// <summary>The registrations of an employer, by number (an employer has a handful, so there is one page).</summary>
/// <param name="Items">The registrations.</param>
/// <param name="NextCursor">Always null: the list fits one page.</param>
internal sealed record EmployerRegistrationPage(IReadOnlyList<EmployerRegistrationView> Items, string? NextCursor);

/// <summary>A work site as human resources capture it (RF-ADM-003).</summary>
/// <param name="Code">A short code, unique in the tenant: upper case, digits, <c>-</c> and <c>_</c>.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind"><c>Office</c>, <c>Plant</c>, <c>Store</c>, <c>Warehouse</c>, <c>Site</c> or <c>Other</c>.</param>
/// <param name="Address">Its address (of the company, never of a person).</param>
/// <param name="MunicipalityCode">The INEGI code of its municipality (five digits), when known.</param>
/// <param name="Latitude">Its latitude, inside Mexico; with <paramref name="Longitude"/> or neither.</param>
/// <param name="Longitude">Its longitude, inside Mexico.</param>
/// <param name="TimeZone">
/// Its IANA zone. When absent, the zone of its state is suggested (RF-ADM-003 CA1: an address in Hermosillo gives <c>America/Hermosillo</c>).
/// </param>
/// <param name="EmployerIds">The employers that operate at it (O-3): at least one.</param>
internal sealed record WorkSiteDraft(
    string? Code,
    string? Name,
    string? Kind,
    PostalAddress? Address,
    string? MunicipalityCode,
    decimal? Latitude,
    decimal? Longitude,
    string? TimeZone,
    IReadOnlyList<Guid>? EmployerIds);

/// <summary>A work site of the tenant.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Address">Its address.</param>
/// <param name="MunicipalityCode">The INEGI code of its municipality.</param>
/// <param name="Latitude">Its latitude.</param>
/// <param name="Longitude">Its longitude.</param>
/// <param name="TimeZone">Its IANA zone.</param>
/// <param name="EmployerIds">The employers that operate at it today.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
/// <param name="Etag">Its version, for If-Match.</param>
internal sealed record WorkSiteView(
    Guid Id,
    string Code,
    string Name,
    string Kind,
    PostalAddress Address,
    string? MunicipalityCode,
    decimal? Latitude,
    decimal? Longitude,
    string TimeZone,
    IReadOnlyList<Guid> EmployerIds,
    string Status,
    string Etag);

/// <summary>A page of work sites, by name (07 §1.5).</summary>
/// <param name="Items">The work sites.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record WorkSitePage(IReadOnlyList<WorkSiteView> Items, string? NextCursor);
