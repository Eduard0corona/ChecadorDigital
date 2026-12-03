using System.Text.Json.Nodes;
using Jornada.Application.Auditing;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Auditing;

/// <summary>
/// The audited actions of <c>org</c> (06 ENT-AuditEntry, RF-ADM-017; BLK-F1-003 part 3c-3): the name of each action and of each kind of entity, and the
/// columns of each row that reach the audit log. A command records its entry as its last step, after it saves, in its own transaction (ADR-IMP-004),
/// and only when it changed something: a retry already applied or a <c>PUT</c> that repeats the data records nothing.
/// </summary>
internal static class OrganizationAudit
{
    /// <summary>The kinds of entity (<c>EntityType</c>): the name of the row.</summary>
    public static class Entities
    {
        public const string Employer = nameof(Persistence.Employer);
        public const string EmployerRegistration = nameof(Persistence.EmployerRegistration);
        public const string WorkSite = nameof(Persistence.WorkSite);
        public const string Department = nameof(Persistence.Department);
        public const string Team = nameof(Persistence.Team);
        public const string RoleAssignment = nameof(Persistence.RoleAssignment);
    }

    /// <summary>The actions (<c>Action</c>): the entity and what happened to it, in the past, as the examples of 06 (<c>RoleGranted</c>, <c>EmployeeUpdated</c>).</summary>
    public static class Actions
    {
        public const string EmployerCreated = nameof(EmployerCreated);
        public const string EmployerUpdated = nameof(EmployerUpdated);
        public const string EmployerDeactivated = nameof(EmployerDeactivated);
        public const string EmployerRegistrationCreated = nameof(EmployerRegistrationCreated);
        public const string EmployerRegistrationDeactivated = nameof(EmployerRegistrationDeactivated);
        public const string WorkSiteCreated = nameof(WorkSiteCreated);
        public const string WorkSiteUpdated = nameof(WorkSiteUpdated);
        public const string WorkSiteDeactivated = nameof(WorkSiteDeactivated);
        public const string DepartmentCreated = nameof(DepartmentCreated);
        public const string DepartmentUpdated = nameof(DepartmentUpdated);
        public const string DepartmentMoved = nameof(DepartmentMoved);
        public const string DepartmentDeactivated = nameof(DepartmentDeactivated);
        public const string TeamCreated = nameof(TeamCreated);
        public const string TeamUpdated = nameof(TeamUpdated);
        public const string RoleGranted = nameof(RoleGranted);
        public const string RoleRevoked = nameof(RoleRevoked);
    }

    /// <summary>The columns every audited row of <c>org</c> keeps out of the audit log: the key, the tenant, the stamps and the version (06 §1.4 <c>[C]</c>).</summary>
    private static readonly string[] Common =
    [
        "Id", "TenantId", "CreatedAtUtc", "CreatedByUserId", "UpdatedAtUtc", "UpdatedByUserId", "RowVersion",
    ];

    /// <summary>
    /// An employer (06 ENT-Employer): its name, RFC and fiscal address are personal when it is a natural person, before or after the change; the name of
    /// its legal representative always is.
    /// </summary>
    public static AuditedFields<Employer> Employer { get; } = new AuditedFields<Employer>()
        .PersonalWhen(nameof(Persistence.Employer.LegalName), NaturalPerson)
        .PersonalWhen(nameof(Persistence.Employer.Rfc), NaturalPerson)
        .Plain(nameof(Persistence.Employer.PersonType))
        .Plain(nameof(Persistence.Employer.TaxRegime))
        .PersonalWhen(nameof(Persistence.Employer.FiscalAddressJson), NaturalPerson, json: true)
        .Personal(nameof(Persistence.Employer.LegalRepresentativeName))
        .Plain(nameof(Persistence.Employer.LogoBlobPath))
        .Plain(nameof(Persistence.Employer.CompanySizeBand))
        .Plain(nameof(Persistence.Employer.ScianCode))
        .Plain(nameof(Persistence.Employer.Jurisdiction))
        .Plain(nameof(Persistence.Employer.Status))
        .Unaudited([.. Common, nameof(Persistence.Employer.RegistrationMandatoryFrom)]);

    /// <summary>A registration with the IMSS (06 ENT-EmployerRegistration): nothing personal.</summary>
    public static AuditedFields<EmployerRegistration> EmployerRegistration { get; } = new AuditedFields<EmployerRegistration>()
        .Plain(nameof(Persistence.EmployerRegistration.EmployerId))
        .Plain(nameof(Persistence.EmployerRegistration.RegistrationNumber))
        .Plain(nameof(Persistence.EmployerRegistration.WorkSiteId))
        .Plain(nameof(Persistence.EmployerRegistration.Status))
        .Unaudited(Common);

    /// <summary>A work site (06 ENT-WorkSite): the address of the company, never personal. Its employers go as <c>employerIds</c> (<see cref="EmployerIds"/>).</summary>
    public static AuditedFields<WorkSite> WorkSite { get; } = new AuditedFields<WorkSite>()
        .Plain(nameof(Persistence.WorkSite.Code))
        .Plain(nameof(Persistence.WorkSite.Name))
        .Plain(nameof(Persistence.WorkSite.Kind))
        .Plain(nameof(Persistence.WorkSite.AddressJson), json: true)
        .Plain(nameof(Persistence.WorkSite.MunicipalityCode))
        .Plain(nameof(Persistence.WorkSite.Latitude))
        .Plain(nameof(Persistence.WorkSite.Longitude))
        .Plain(nameof(Persistence.WorkSite.TimeZone))
        .Plain(nameof(Persistence.WorkSite.ResponsibleEmployeeId))
        .Plain(nameof(Persistence.WorkSite.HolidayCalendarId))
        .Plain(nameof(Persistence.WorkSite.Status))
        .Unaudited(Common);

    /// <summary>A department (06 ENT-Department).</summary>
    public static AuditedFields<Department> Department { get; } = new AuditedFields<Department>()
        .Plain(nameof(Persistence.Department.ParentId))
        .Plain(nameof(Persistence.Department.Code))
        .Plain(nameof(Persistence.Department.Name))
        .Plain(nameof(Persistence.Department.Status))
        .Unaudited(Common);

    /// <summary>A team (06 ENT-Team): its leader is the pseudonymous id of an employee.</summary>
    public static AuditedFields<Team> Team { get; } = new AuditedFields<Team>()
        .Plain(nameof(Persistence.Team.Name))
        .Plain(nameof(Persistence.Team.LeaderEmployeeId))
        .Plain(nameof(Persistence.Team.Status))
        .Unaudited(Common);

    /// <summary>
    /// An assignment of a role (06 ENT-RoleAssignment): the person is their global pseudonymous id. Who granted and revoked it is the actor of each entry,
    /// so it is not repeated as a field.
    /// </summary>
    public static AuditedFields<RoleAssignment> RoleAssignment { get; } = new AuditedFields<RoleAssignment>()
        .Plain(nameof(Persistence.RoleAssignment.UserId))
        .Plain(nameof(Persistence.RoleAssignment.Role))
        .Plain(nameof(Persistence.RoleAssignment.ScopeType))
        .Plain(nameof(Persistence.RoleAssignment.ScopeId))
        .Plain(nameof(Persistence.RoleAssignment.ValidFrom))
        .Plain(nameof(Persistence.RoleAssignment.ValidTo))
        .Plain(nameof(Persistence.RoleAssignment.RevokedAtUtc))
        .Unaudited([.. Common, nameof(Persistence.RoleAssignment.GrantedByUserId), nameof(Persistence.RoleAssignment.RevokedByUserId)]);

    /// <summary>The employers that operate at a work site, before and after the command (ordered, so the same set is the same value).</summary>
    public static AuditChange? EmployerIds(IEnumerable<Guid> before, IEnumerable<Guid> after)
    {
        var was = new JsonArray([.. before.Order().Select(static id => JsonValue.Create(id.ToString("D")))]);
        var now = new JsonArray([.. after.Order().Select(static id => JsonValue.Create(id.ToString("D")))]);
        return JsonNode.DeepEquals(was, now) ? null : AuditChange.Plain("employerIds", was, now);
    }

    /// <summary>
    /// Records what the command did to one entity, last in the command and after it saved; nothing when <paramref name="changes"/> is empty (the command
    /// changed nothing, so there is nothing to audit).
    /// </summary>
    public static async Task RecordAsync(
        this IAuditTrail trail, string action, string entityType, Guid entityId, IReadOnlyList<AuditChange> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trail);
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0)
        {
            return;
        }

        await trail.RecordAsync(new AuditRecord(action, entityType, entityId.ToString("D")) { Changes = changes }, cancellationToken).ConfigureAwait(false);
    }

    private static bool NaturalPerson(EntityEntry<Employer> entry)
    {
        var personType = entry.Property(static employer => employer.PersonType);
        return personType.CurrentValue == Physical || (entry.State != Microsoft.EntityFrameworkCore.EntityState.Added && personType.OriginalValue == Physical);
    }
}
