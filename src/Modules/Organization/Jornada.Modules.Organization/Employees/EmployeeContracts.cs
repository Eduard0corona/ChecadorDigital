namespace Jornada.Modules.Organization.Employees;

// The bodies of API-Admin-Organization for the workers of BLK-F1-002 part 2d (07: /employees, /employees/{id}, /employees/{id}/assignments). Dates are ISO
// dates (yyyy-MM-dd); a validity is half-open [validFrom, validTo) (06 §1.4). The members of a request are nullable because System.Text.Json does not
// enforce the annotations: the validator says what is missing. A view carries its etag (07 §1.6) for If-Match.

/// <summary>The personal data of a worker as human resources capture it (RF-ADM-006): the minimum to control attendance.</summary>
/// <param name="GivenNames">The given name or names.</param>
/// <param name="FamilyName">The first family name.</param>
/// <param name="SecondFamilyName">The second family name, when there is one.</param>
/// <param name="DisplayName">The short name of the kiosk and the lists; the given names and the family name when absent.</param>
/// <param name="Email">The email of the invitation.</param>
/// <param name="Phone">The mobile phone in E.164 (<c>+52…</c>).</param>
/// <param name="UsesKioskOnly">
/// True when the worker has neither email nor phone and punches at a kiosk only (RF-ADM-006 CA1: allowed, with this explicit confirmation as its
/// warning); false otherwise.
/// </param>
/// <param name="Curp">The CURP (optional, validated), stored encrypted.</param>
/// <param name="Rfc">The RFC of the worker as a natural person (13 characters, optional), stored encrypted.</param>
/// <param name="Nss">The number of social security (11 digits, optional), stored encrypted.</param>
/// <param name="Age16Date">The day the person turns 16, only if they have not (D36: the date of birth is never asked).</param>
/// <param name="MajorityDate">The day the person turns 18, only if they have not.</param>
/// <param name="OvertimeRestricted">No overtime (RN-086), without its cause; false when absent.</param>
internal sealed record PersonDraft(
    string? GivenNames,
    string? FamilyName,
    string? SecondFamilyName,
    string? DisplayName,
    string? Email,
    string? Phone,
    bool? UsesKioskOnly,
    string? Curp,
    string? Rfc,
    string? Nss,
    string? Age16Date,
    string? MajorityDate,
    bool? OvertimeRestricted);

/// <summary>The labour relation of a new worker with an employer (06 ENT-Employment).</summary>
/// <param name="EmployerId">The employer (razón social).</param>
/// <param name="EmployeeNumber">The number of the worker, unique in the employer among the relations in force (RF-ADM-006 CA2).</param>
/// <param name="HireDate">The first day of the relation.</param>
/// <param name="SeniorityDate">The day the seniority counts from (RN-100); the hire date when absent, never after it.</param>
/// <param name="IsTrustedPosition">Personal of trust (it does not exempt from the record); false when absent.</param>
/// <param name="PayPeriodFrequency"><c>Weekly</c>, <c>Biweekly14</c>, <c>Semimonthly</c> or <c>Monthly</c>.</param>
internal sealed record EmploymentDraft(
    Guid? EmployerId, string? EmployeeNumber, string? HireDate, string? SeniorityDate, bool? IsTrustedPosition, string? PayPeriodFrequency);

/// <summary>Where a new worker is adscribed from the hire date (O-2: a physical work site, also for remote and travelling workers).</summary>
/// <param name="WorkSiteId">The work site of adscription, where the employer operates.</param>
/// <param name="DepartmentId">The department, when there is one.</param>
/// <param name="Position">The position, when there is one.</param>
internal sealed record AssignmentDraft(Guid? WorkSiteId, Guid? DepartmentId, string? Position);

/// <summary>A new worker: their personal data, their labour relation and their first adscription (RF-ADM-006).</summary>
/// <param name="Person">The personal data.</param>
/// <param name="Employment">The labour relation.</param>
/// <param name="Assignment">The adscription from the hire date.</param>
internal sealed record NewEmployeeDraft(PersonDraft? Person, EmploymentDraft? Employment, AssignmentDraft? Assignment);

/// <summary>A change of adscription from a day: every value of the new row (06 ENT-EmployeeAssignment).</summary>
/// <param name="ValidFrom">The first day of the new adscription; after the start of the one in force, which it closes.</param>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="DepartmentId">The department, when there is one.</param>
/// <param name="Position">The position, when there is one.</param>
internal sealed record AssignmentChangeDraft(string? ValidFrom, Guid? WorkSiteId, Guid? DepartmentId, string? Position);

/// <summary>A labour relation of a worker.</summary>
/// <param name="Id">Its id.</param>
/// <param name="EmployerId">The employer.</param>
/// <param name="EmployeeNumber">The number of the worker.</param>
/// <param name="HireDate">The first day.</param>
/// <param name="SeniorityDate">The day the seniority counts from.</param>
/// <param name="TerminationDate">The last day worked, when it ended.</param>
/// <param name="IsTrustedPosition">Personal of trust.</param>
/// <param name="PayPeriodFrequency">The frequency of the pay period.</param>
internal sealed record EmploymentView(
    Guid Id, Guid EmployerId, string EmployeeNumber, string HireDate, string SeniorityDate, string? TerminationDate, bool IsTrustedPosition, string PayPeriodFrequency);

/// <summary>An adscription of a worker, valid in <c>[validFrom, validTo)</c>.</summary>
/// <param name="Id">Its id.</param>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="DepartmentId">The department.</param>
/// <param name="Position">The position.</param>
/// <param name="ValidFrom">The first day.</param>
/// <param name="ValidTo">The first day after it, or null while it is the last one.</param>
internal sealed record AssignmentView(Guid Id, Guid WorkSiteId, Guid? DepartmentId, string? Position, string ValidFrom, string? ValidTo);

/// <summary>The adscriptions of a worker, from the first one.</summary>
/// <param name="Items">The adscriptions by their first day.</param>
internal sealed record AssignmentHistory(IReadOnlyList<AssignmentView> Items);

/// <summary>A worker as human resources see them (UX-078): the personal data, decrypted for whom may manage them, and the relation and adscription of today.</summary>
/// <param name="Id">Its id (the only link with the chain of hashes).</param>
/// <param name="GivenNames">The given names.</param>
/// <param name="FamilyName">The first family name.</param>
/// <param name="SecondFamilyName">The second family name.</param>
/// <param name="DisplayName">The short name.</param>
/// <param name="Email">The email.</param>
/// <param name="Phone">The mobile phone.</param>
/// <param name="UsesKioskOnly">Whether the worker punches at a kiosk only.</param>
/// <param name="Curp">The CURP.</param>
/// <param name="Rfc">The RFC.</param>
/// <param name="Nss">The NSS.</param>
/// <param name="Age16Date">The day the person turns 16.</param>
/// <param name="MajorityDate">The day the person turns 18.</param>
/// <param name="OvertimeRestricted">No overtime.</param>
/// <param name="Employment">The last labour relation.</param>
/// <param name="Assignment">The adscription in force today at its work site, or the first one when the worker starts later.</param>
/// <param name="Etag">The version of the personal data, for If-Match.</param>
internal sealed record EmployeeView(
    Guid Id,
    string GivenNames,
    string FamilyName,
    string? SecondFamilyName,
    string DisplayName,
    string? Email,
    string? Phone,
    bool UsesKioskOnly,
    string? Curp,
    string? Rfc,
    string? Nss,
    string? Age16Date,
    string? MajorityDate,
    bool OvertimeRestricted,
    EmploymentView? Employment,
    AssignmentView? Assignment,
    string Etag);

/// <summary>A worker in a list (UX-077): who they are and where they work, without official identifiers.</summary>
/// <param name="Id">Its id.</param>
/// <param name="DisplayName">The short name.</param>
/// <param name="GivenNames">The given names.</param>
/// <param name="FamilyName">The first family name.</param>
/// <param name="SecondFamilyName">The second family name.</param>
/// <param name="EmployeeNumber">The number in the last relation.</param>
/// <param name="EmployerId">The employer of the last relation.</param>
/// <param name="WorkSiteId">The work site of today (or of the first adscription when the worker starts later).</param>
/// <param name="DepartmentId">The department of that adscription.</param>
/// <param name="Position">The position of that adscription.</param>
/// <param name="UsesKioskOnly">Whether the worker punches at a kiosk only.</param>
internal sealed record EmployeeSummary(
    Guid Id,
    string DisplayName,
    string GivenNames,
    string FamilyName,
    string? SecondFamilyName,
    string? EmployeeNumber,
    Guid? EmployerId,
    Guid? WorkSiteId,
    Guid? DepartmentId,
    string? Position,
    bool UsesKioskOnly);

/// <summary>A page of workers by family name and given names (07 §1.5).</summary>
/// <param name="Items">The workers.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record EmployeePage(IReadOnlyList<EmployeeSummary> Items, string? NextCursor);
