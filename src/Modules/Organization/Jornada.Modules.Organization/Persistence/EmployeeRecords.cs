using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.Employee</c> (06 ENT-Employee, RF-ADM-006): the identification of a worker, apart from the evidentiary record (05 §5.8). Its
/// <see cref="Id"/> is the only link with the chain of hashes; the personal data around it is what the retention dissociates. CURP, RFC and NSS are
/// encrypted per value with the data key of the tenant and the year (06 §6, SEC-034), each with a blind index for an exact search.
/// </summary>
internal sealed class Employee : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    /// <summary>
    /// The <c>ImportJob</c> that created the row (06 ENT-ImportJob, Procedencia de los efectos; P-09, opción A): set only in the insert of an imported
    /// registration, never afterwards (db/security/090_import_provenance.sql refuses any change), and never a foreign key, so the purge of the job keeps it.
    /// A pseudonymised metadatum: never in responses, logs nor telemetry.
    /// </summary>
    public Guid? SourceImportJobId { get; set; }

    public TenantId TenantId { get; set; }

    public string GivenNames { get; set; } = string.Empty;

    public string FamilyName { get; set; } = string.Empty;

    public string? SecondFamilyName { get; set; }

    /// <summary>The short name of the kiosk and the lists.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public string? Email { get; set; }

    /// <summary>The mobile phone in E.164.</summary>
    public string? Phone { get; set; }

    public byte[]? CurpCipher { get; set; }

    public byte[]? CurpBlindIndex { get; set; }

    public byte[]? RfcCipher { get; set; }

    public byte[]? RfcBlindIndex { get; set; }

    public byte[]? NssCipher { get; set; }

    public byte[]? NssBlindIndex { get; set; }

    /// <summary>The day the person turns 16, only while they have not (RN-051, D36: the date of birth is never stored).</summary>
    public DateOnly? Age16Date { get; set; }

    /// <summary>The day the person turns 18, only while they have not.</summary>
    public DateOnly? MajorityDate { get; set; }

    /// <summary>No overtime (RN-086, LFT art. 166), without its cause.</summary>
    public bool OvertimeRestricted { get; set; }

    /// <summary>Neither email nor phone: the person punches at a kiosk only (RF-ADM-006 CA1).</summary>
    public bool UsesKioskOnly { get; set; }

    /// <summary><c>Active</c>, <c>Blocked</c> or <c>Dissociated</c> (PRV-023, PRV-024).</summary>
    public string DataLifecycleState { get; set; } = string.Empty;

    public DateTime? BlockedAtUtc { get; set; }

    public DateTime? DissociatedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.Employment</c> (06 ENT-Employment, O-1, RF-ADM-015): the labour relation of a worker with one employer, with its number and its dates.
/// A worker has one in force at a time; a rehire or a transfer between employers is a new row.
/// </summary>
internal sealed class Employment : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    /// <summary>
    /// The <c>ImportJob</c> that created the row (06 ENT-ImportJob, Procedencia de los efectos; P-09, opción A): set only in the insert of an imported
    /// registration, never afterwards (db/security/090_import_provenance.sql refuses any change), and never a foreign key, so the purge of the job keeps it.
    /// A pseudonymised metadatum: never in responses, logs nor telemetry.
    /// </summary>
    public Guid? SourceImportJobId { get; set; }

    public TenantId TenantId { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid EmployerId { get; set; }

    /// <summary>The number of the worker, unique among the relations in force of the employer (RF-ADM-006 CA2).</summary>
    public string EmployeeNumber { get; set; } = string.Empty;

    /// <summary>The first day of the relation.</summary>
    public DateOnly HireDate { get; set; }

    /// <summary>The day the seniority counts from (vacations, RN-100); human resources may recognize an earlier one.</summary>
    public DateOnly SeniorityDate { get; set; }

    /// <summary>The last day worked; null while the relation is open.</summary>
    public DateOnly? TerminationDate { get; set; }

    public string? TerminationReasonCode { get; set; }

    /// <summary>Personal of trust (it does not exempt from the record, S-06).</summary>
    public bool IsTrustedPosition { get; set; }

    /// <summary><c>Weekly</c>, <c>Biweekly14</c>, <c>Semimonthly</c> or <c>Monthly</c>.</summary>
    public string PayPeriodFrequency { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.EmployeeAssignment</c> (06 ENT-EmployeeAssignment, O-2): where a worker is adscribed (a physical work site), their department and
/// their position, valid in <c>[ValidFrom, ValidTo)</c>. A change closes the row in force and opens another with every value (06 §1.4).
/// </summary>
internal sealed class EmployeeAssignment : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    /// <summary>
    /// The <c>ImportJob</c> that created the row (06 ENT-ImportJob, Procedencia de los efectos; P-09, opción A): set only in the insert of an imported
    /// registration, never afterwards (db/security/090_import_provenance.sql refuses any change), and never a foreign key, so the purge of the job keeps it.
    /// A pseudonymised metadatum: never in responses, logs nor telemetry.
    /// </summary>
    public Guid? SourceImportJobId { get; set; }

    public TenantId TenantId { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid WorkSiteId { get; set; }

    public Guid? DepartmentId { get; set; }

    public string? Position { get; set; }

    /// <summary>The first day (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day after it (exclusive), or null while it is the last one.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.TeamMembership</c> (06 ENT-Team, D38): a worker in a team, valid in <c>[ValidFrom, ValidTo)</c>. A worker can be in several teams at
/// once, but two rows of the same pair never overlap (06 §1.4: the command checks it under the lock of the worker). It gives a scope of report and of
/// query, never authority of approval: that comes from the direct manager.
/// </summary>
internal sealed class TeamMembership : ITenantOwned, IAudited
{
    public TenantId TenantId { get; set; }

    public Guid TeamId { get; set; }

    public Guid EmployeeId { get; set; }

    /// <summary>The first day in the team (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day out of the team (exclusive), or null while it lasts.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
