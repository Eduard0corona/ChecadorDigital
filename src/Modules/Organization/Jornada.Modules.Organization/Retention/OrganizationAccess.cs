using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Persistence;
using NodaTime;

namespace Jornada.Modules.Organization.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>org</c> (BLK-F1-033 part 33i-1c-1; 08 §4.10: the access to the record of the workday and to the
/// account "Procede"): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: who created, changed, granted or revoked a row (<c>CreatedByUserId</c>, <c>UpdatedByUserId</c>, <c>GrantedByUserId</c>,
/// <c>RevokedByUserId</c>, <c>LegalWarningAcceptedByUserId</c>: <see cref="DataCategory.Audit"/>, §2); the tenant and the id of the titular, which the
/// package names; the version of the row; the encrypted identifiers and their blind indexes (CURP, RFC and NSS go in the clear); the activation code of an
/// invitation, not even its id; the free text of whoever configured a policy (<c>changeReasonWithheld</c>); and the structure of the tenant around the
/// titular (the name of a team or a work site, the rest of the rows of a manager).
/// </para>
/// <para>
/// Each value is the stored one: the days as dates, the instants in UTC to the millisecond, the ids as ids, and a value of a policy as its JSON text.
/// Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class OrganizationAccess
{
    /// <summary>The identification of a worker (<c>TimeRecord</c>, 08 §3 D01), with its identifiers in the clear.</summary>
    public static PersonalDataRecord Identification(Employee employee, string? curp, string? rfc, string? nss)
    {
        ArgumentNullException.ThrowIfNull(employee);
        return new PersonalDataRecord(employee.Id.ToString("D"), Fields(
            ("givenNames", PersonalDataValue.Text(employee.GivenNames)),
            ("familyName", PersonalDataValue.Text(employee.FamilyName)),
            ("secondFamilyName", PersonalDataValue.Text(employee.SecondFamilyName)),
            ("displayName", PersonalDataValue.Text(employee.DisplayName)),
            ("curp", PersonalDataValue.Text(curp)),
            ("rfc", PersonalDataValue.Text(rfc)),
            ("nss", PersonalDataValue.Text(nss)),
            ("age16Date", Day(employee.Age16Date)),
            ("majorityDate", Day(employee.MajorityDate)),
            ("overtimeRestricted", PersonalDataValue.Boolean(employee.OvertimeRestricted)),
            ("dataLifecycleState", PersonalDataValue.Text(employee.DataLifecycleState)),
            ("blockedAt", Utc(employee.BlockedAtUtc)),
            ("dissociatedAt", Utc(employee.DissociatedAtUtc)),
            ("createdAt", Utc(employee.CreatedAtUtc)),
            ("updatedAt", Utc(employee.UpdatedAtUtc))));
    }

    /// <summary>The contact of a worker (<c>Account</c>, 08 §3 D02) and whether they mark only at a kiosk.</summary>
    public static PersonalDataRecord Contact(Employee employee)
    {
        ArgumentNullException.ThrowIfNull(employee);
        return new PersonalDataRecord(employee.Id.ToString("D"), Fields(
            ("email", PersonalDataValue.Text(employee.Email)),
            ("phone", PersonalDataValue.Text(employee.Phone)),
            ("usesKioskOnly", PersonalDataValue.Boolean(employee.UsesKioskOnly))));
    }

    /// <summary>A labour relation, with its number of employee.</summary>
    public static PersonalDataRecord Record(Employment row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("employerId", PersonalDataValue.Id(row.EmployerId)),
            ("employeeNumber", PersonalDataValue.Text(row.EmployeeNumber)),
            ("hireDate", Day(row.HireDate)),
            ("seniorityDate", Day(row.SeniorityDate)),
            ("terminationDate", Day(row.TerminationDate)),
            ("terminationReasonCode", PersonalDataValue.Text(row.TerminationReasonCode)),
            ("isTrustedPosition", PersonalDataValue.Boolean(row.IsTrustedPosition)),
            ("payPeriodFrequency", PersonalDataValue.Text(row.PayPeriodFrequency)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>An adscription: work site, department and position, with its validity.</summary>
    public static PersonalDataRecord Record(EmployeeAssignment row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workSiteId", PersonalDataValue.Id(row.WorkSiteId)),
            ("departmentId", PersonalDataValue.Id(row.DepartmentId)),
            ("position", PersonalDataValue.Text(row.Position)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>A direct manager of the titular, by their id only, with its validity.</summary>
    public static PersonalDataRecord Record(ManagerAssignment row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("managerEmployeeId", PersonalDataValue.Id(row.ManagerEmployeeId)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>A manager above the titular in the closure, by their id and their depth, as <c>{ancestor}</c>.</summary>
    public static PersonalDataRecord Record(ManagerClosure row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.AncestorEmployeeId.ToString("D"), Fields(
            ("ancestorEmployeeId", PersonalDataValue.Id(row.AncestorEmployeeId)),
            ("depth", PersonalDataValue.WholeNumber(row.Depth))));
    }

    /// <summary>A team of the titular, by its id, with its validity, as <c>{team}/{validFrom}</c>.</summary>
    public static PersonalDataRecord Record(TeamMembership row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(Composite(row.TeamId, row.ValidFrom), Fields(
            ("teamId", PersonalDataValue.Id(row.TeamId)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>A team the titular leads: its id and its status, never its name (the structure of the tenant).</summary>
    public static PersonalDataRecord Leader(Team team)
    {
        ArgumentNullException.ThrowIfNull(team);
        return new PersonalDataRecord(team.Id.ToString("D"), Fields(("role", PersonalDataValue.Text("Leader")), ("status", PersonalDataValue.Text(team.Status))));
    }

    /// <summary>A work site the titular is responsible for: its id and its status, never its name, code or address (the structure of the tenant).</summary>
    public static PersonalDataRecord Responsible(WorkSite site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return new PersonalDataRecord(site.Id.ToString("D"), Fields(("role", PersonalDataValue.Text("Responsible")), ("status", PersonalDataValue.Text(site.Status))));
    }

    /// <summary>A role of the user of the titular, with its scope and validity; never who granted or revoked it.</summary>
    public static PersonalDataRecord Record(RoleAssignment row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("role", PersonalDataValue.Text(row.Role)),
            ("scopeType", PersonalDataValue.Text(row.ScopeType)),
            ("scopeId", PersonalDataValue.Id(row.ScopeId)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("revokedAt", Utc(row.RevokedAtUtc)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>A group of policies of the titular, with its validity, as <c>{group}/{validFrom}</c>.</summary>
    public static PersonalDataRecord Record(PolicyGroupMembership row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(Composite(row.PolicyGroupId, row.ValidFrom), Fields(
            ("policyGroupId", PersonalDataValue.Id(row.PolicyGroupId)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("source", PersonalDataValue.Text(row.Source)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>A value of a policy set for the titular alone, as its JSON text, with its validity; the reason of the change is withheld and it says so.</summary>
    public static PersonalDataRecord Record(PolicyValue row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("policy", PersonalDataValue.Text(row.Policy)),
            ("key", PersonalDataValue.Text(row.Key)),
            ("value", PersonalDataValue.Text(row.ValueJson)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("changeReasonWithheld", PersonalDataValue.Boolean(true)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>An invitation to activate the account: its channel, status, instants and reminders; never its activation code.</summary>
    public static PersonalDataRecord Record(Invitation row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("channel", PersonalDataValue.Text(row.Channel)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("sentAt", Utc(row.SentAtUtc)),
            ("expiresAt", Utc(row.ExpiresAtUtc)),
            ("activatedAt", Utc(row.ActivatedAtUtc)),
            ("reminderCount", PersonalDataValue.WholeNumber(row.ReminderCount)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>The id of a row whose key is a relation and the day it starts (<c>{relation}/{yyyy-MM-dd}</c>).</summary>
    internal static string Composite(Guid relation, DateOnly validFrom) => FormattableString.Invariant($"{relation:D}/{validFrom:yyyy'-'MM'-'dd}");

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Day(DateOnly? day) => PersonalDataValue.Date(day is { } value ? LocalDate.FromDateOnly(value) : null);
}
