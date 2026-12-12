using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.Employer</c> (06 ENT-Employer, O-1): an employer of the tenant (razón social), with its RFC, its fiscal address and what RN-240 needs to
/// know when it must keep the record. It is never deleted once it has history: it is deactivated (RF-ADM-002 CA2).
/// </summary>
internal sealed class Employer : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string LegalName { get; set; } = string.Empty;

    public string Rfc { get; set; } = string.Empty;

    /// <summary><c>Moral</c> (12 characters of RFC) or <c>Physical</c> (13).</summary>
    public string PersonType { get; set; } = string.Empty;

    public string? TaxRegime { get; set; }

    /// <summary>The fiscal address, structured (<see cref="Structure.PostalAddress"/> in JSON).</summary>
    public string FiscalAddressJson { get; set; } = "{}";

    public string? LegalRepresentativeName { get; set; }

    public string? LogoBlobPath { get; set; }

    /// <summary>The size band captured by human resources (RN-240); it counts only when the instrument in force declares it.</summary>
    public string? CompanySizeBand { get; set; }

    public string? ScianCode { get; set; }

    /// <summary><c>Federal</c> or <c>Local</c> labour jurisdiction (RN-240).</summary>
    public string Jurisdiction { get; set; } = string.Empty;

    /// <summary>The cache of RN-240, recalculated when an instrument of the STPS is published; null until then.</summary>
    public DateOnly? RegistrationMandatoryFrom { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>A row of <c>org.EmployerRegistration</c> (06 ENT-EmployerRegistration): a registration of an employer with the IMSS (1..n per employer).</summary>
internal sealed class EmployerRegistration : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid EmployerId { get; set; }

    /// <summary>The number of the registration (11 characters), unique in the tenant.</summary>
    public string RegistrationNumber { get; set; } = string.Empty;

    /// <summary>The work site the registration belongs to, when it is of one.</summary>
    public Guid? WorkSiteId { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.WorkSite</c> (06 ENT-WorkSite, O-2, O-3): a physical work site with its address and its IANA zone, the reference zone by default (Z3).
/// Geofences, IP ranges, kiosks and local holidays hang from it in their blocks.
/// </summary>
internal sealed class WorkSite : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>The address of the work site (<see cref="Structure.PostalAddress"/> in JSON): of the company, never personal.</summary>
    public string AddressJson { get; set; } = "{}";

    /// <summary>The INEGI code of its municipality (a reference to <c>plat.Municipality</c>), when known.</summary>
    public string? MunicipalityCode { get; set; }

    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    /// <summary>The IANA zone of the work site.</summary>
    public string TimeZone { get; set; } = string.Empty;

    public Guid? ResponsibleEmployeeId { get; set; }

    public Guid? HolidayCalendarId { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.WorkSiteEmployer</c> (06 ENT-WorkSiteEmployer, O-3): an employer that operates at a work site, from a day; <see cref="ValidTo"/> closes
/// it (exclusive, 06 §1.4). The key is the pair, so a pair closed and opened again reopens its row.
/// </summary>
internal sealed class WorkSiteEmployer : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid WorkSiteId { get; set; }

    public Guid EmployerId { get; set; }

    /// <summary>The first day it operates there (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer operates there (exclusive), or null while it does.</summary>
    public DateOnly? ValidTo { get; set; }
}

/// <summary>
/// A row of <c>org.Department</c> (06 ENT-Department, RF-ADM-005): a node of the tree of areas. A root has no parent; <see cref="DepartmentClosure"/>
/// keeps every ancestor of every node.
/// </summary>
internal sealed class Department : ITenantOwned, IAudited
{
    public TenantId TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid? ParentId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.DepartmentClosure</c> (06 ENT-Department, 05 §4.6): <see cref="AncestorId"/> is <see cref="Depth"/> levels above
/// <see cref="DescendantId"/>; every node is its own ancestor at depth 0. The scope of a department reaches its descendants through these rows.
/// </summary>
internal sealed class DepartmentClosure : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid AncestorId { get; set; }

    public Guid DescendantId { get; set; }

    public short Depth { get; set; }
}

/// <summary>
/// A row of <c>org.Team</c> (06 ENT-Team, RF-ADM-005): an operational team across the tree. It gives a scope of query, never authority of approval (D38).
/// Its members, with their validity, are the rows of <c>org.TeamMembership</c>.
/// </summary>
internal sealed class Team : ITenantOwned, IAudited
{
    public TenantId TenantId { get; set; }

    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The worker responsible for the team, if any; never the direct manager of its members (D38).</summary>
    public Guid? LeaderEmployeeId { get; set; }

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>The columns <c>[C]</c> of 06 §1.4 that the handlers fill in a change: who and when.</summary>
internal interface IAudited
{
    DateTime? UpdatedAtUtc { get; set; }

    UserId? UpdatedByUserId { get; set; }

    byte[] RowVersion { get; set; }
}
