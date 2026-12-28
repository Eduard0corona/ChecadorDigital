using System.Text.Json.Nodes;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Auditing;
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
        public const string VerificationRule = nameof(Persistence.VerificationRule);
        public const string PolicyGroup = nameof(Persistence.PolicyGroup);
        public const string PolicyValue = nameof(Persistence.PolicyValue);
        public const string AllowedIpRange = nameof(Persistence.AllowedIpRange);
        public const string Invitation = nameof(Persistence.Invitation);
        public const string Geofence = nameof(Persistence.Geofence);

        /// <summary>An import of a CSV file (06 ENT-ImportJob): its kind and the SHA-256 of its file, never its rows nor the name of the file.</summary>
        public const string ImportJob = nameof(Persistence.ImportJob);

        /// <summary>The reservation of an upload (06 ENT-ImportJob, Reserva de subida): its file, when it was never the file of a job.</summary>
        public const string ImportUpload = nameof(Persistence.ImportUpload);

        /// <summary>A worker: every change of their personal data and of their rows of history (relation, adscription, manager, teams, groups of policies) is theirs.</summary>
        public const string Employee = nameof(Persistence.Employee);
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
        public const string EmployeeCreated = nameof(EmployeeCreated);
        public const string EmployeeUpdated = nameof(EmployeeUpdated);
        public const string EmployeeReassigned = nameof(EmployeeReassigned);
        public const string EmployeeTerminated = nameof(EmployeeTerminated);
        public const string EmployeeRehired = nameof(EmployeeRehired);
        public const string EmployeeTransferred = nameof(EmployeeTransferred);
        public const string ManagerAssigned = nameof(ManagerAssigned);

        /// <summary>The direct manager of a report ended because the manager left (the termination of the manager, 06 ENT-ManagerAssignment).</summary>
        public const string ManagerAssignmentEnded = nameof(ManagerAssignmentEnded);
        public const string TeamMemberAdded = nameof(TeamMemberAdded);
        public const string TeamMemberEnded = nameof(TeamMemberEnded);
        public const string VerificationRuleCreated = nameof(VerificationRuleCreated);
        public const string VerificationRuleUpdated = nameof(VerificationRuleUpdated);
        public const string PolicyGroupCreated = nameof(PolicyGroupCreated);
        public const string PolicyGroupUpdated = nameof(PolicyGroupUpdated);
        public const string PolicyGroupMemberAdded = nameof(PolicyGroupMemberAdded);
        public const string PolicyGroupMemberEnded = nameof(PolicyGroupMemberEnded);

        /// <summary>A new value of a key of a policy at a level (06 lists it: <c>PolicyChanged</c>).</summary>
        public const string PolicyChanged = nameof(PolicyChanged);

        /// <summary>The value before it, closed on the first day of the new one.</summary>
        public const string PolicyValueEnded = nameof(PolicyValueEnded);
        public const string AllowedIpRangeCreated = nameof(AllowedIpRangeCreated);
        public const string AllowedIpRangeDeactivated = nameof(AllowedIpRangeDeactivated);

        /// <summary>An invitation sent or printed, the first time or again with a new code (RF-ADM-008).</summary>
        public const string InvitationSent = nameof(InvitationSent);

        /// <summary>
        /// Human resources asked to send the invitation of a worker by e-mail (BLK-F1-009 part 9e): an entry of the worker, with the channel as its scope. The
        /// worker host records <see cref="InvitationSent"/> when it sends.
        /// </summary>
        public const string InvitationRequested = nameof(InvitationRequested);

        /// <summary>The worker activated their account with the code of the invitation (<c>MembershipActivatedV1</c>, RF-ADM-008).</summary>
        public const string InvitationActivated = nameof(InvitationActivated);
        public const string GeofenceCreated = nameof(GeofenceCreated);

        /// <summary>A new version of a geofence, or its new name (08 F17 names it: <c>GeofenceChanged</c>, with the value before and after, SEC-045).</summary>
        public const string GeofenceChanged = nameof(GeofenceChanged);
        public const string GeofenceDeactivated = nameof(GeofenceDeactivated);

        /// <summary>A CSV file uploaded and its import created in <c>Uploaded</c> (D57; BLK-F1-009 part 9f-2a), with its kind and the SHA-256 of the file.</summary>
        public const string ImportUploaded = nameof(ImportUploaded);

        /// <summary>
        /// The file of an import verified gone (06 ENT-ImportJob, Archivo temporal, step 3): recorded with <c>FileDeletedAtUtc</c> in one transaction, of the job
        /// or, for an aborted upload, of its reservation; with the SHA-256 of the file only when it is known; never a personal datum.
        /// </summary>
        public const string ImportFileDeleted = nameof(ImportFileDeleted);

        /// <summary>
        /// The validation of an import ended in <c>Validated</c> (06 ENT-ImportJob; BLK-F1-009 part 9f-2b): by the system, with the counts of its rows; never
        /// a value of a row.
        /// </summary>
        public const string ImportValidated = nameof(ImportValidated);

        /// <summary>
        /// The validation of an import ended in <c>Failed</c> (06 ENT-ImportJob: a file that cannot be read, a version that is not the one uploaded, or the
        /// takes back exhausted; BLK-F1-009 part 9f-2b): by the system, with the code of the reason; never the content of the file.
        /// </summary>
        public const string ImportValidationFailed = nameof(ImportValidationFailed);

        /// <summary>
        /// An import that did not reach <c>Committing</c> within the term after its upload became <c>Expired</c> (06 ENT-ImportJob, Transiciones; BLK-F1-009
        /// part 9f-2c-1): by the system (<c>ImportMaintenanceJob</c>), with the state it left; never the content of the file. <c>SUPUESTO:</c> 06 and 07 do
        /// not name the action of this transition.
        /// </summary>
        public const string ImportExpired = nameof(ImportExpired);

        /// <summary>
        /// The admission of the confirmation of an import (07 <c>POST /imports/{id}/commit</c>; 06 ENT-ImportJob, Admisión; BLK-F1-009 part 9g-1): the job
        /// moved from <c>Validated</c> to <c>Committing</c>, with the mode and the <c>AdmissionSequence</c> it received; never the content of the file.
        /// <c>SUPUESTO:</c> 06 and 07 do not name the action of the admission.
        /// </summary>
        public const string ImportCommitRequested = nameof(ImportCommitRequested);

        /// <summary>
        /// The resumption of a confirmation halted in <c>Committing</c> (07 <c>POST /imports/{id}/commit</c>; 06 ENT-ImportJob, Detención en
        /// <c>Committing</c>; BLK-F1-009 part 9g-2): the actor is who resumes, and the scope keeps the mode, the <c>AdmissionSequence</c> the job keeps, the
        /// <c>HaltReason</c> the resumption cleared and the original requester (<c>requestedByUserId</c>), as 06 asks to record both; never the content of
        /// the file, and never a change to the <see cref="ImportCommitRequested"/> of the admission. <c>SUPUESTO:</c> 06 names the action but not its payload.
        /// </summary>
        public const string ImportCommitResumed = nameof(ImportCommitResumed);

        /// <summary>
        /// A confirmation halted in <c>Committing</c> (06 ENT-ImportJob, Detención en <c>Committing</c>: "con <c>ImportCommitHalted</c> en la bitácora";
        /// BLK-F1-009 part 9g-3a): by the system (<c>ImportCommitJob</c>), once per halt the compare-and-set confirms, with the reason of the closed list
        /// (<see cref="Importing.ImportHaltReasons"/>) and the rows applied when it stopped; never the content of the file. <c>SUPUESTO:</c> 06 names the
        /// action but not its payload.
        /// </summary>
        public const string ImportCommitHalted = nameof(ImportCommitHalted);

        /// <summary>
        /// A confirmation that reached <c>Committed</c> (06 ENT-ImportJob, Recibo de aplicación: "registra el mismo hecho que la bitácora
        /// (<c>ImportCommitted</c>)"; BLK-F1-009 part 9g-3b-1): by the system (<c>ImportCommitJob</c>), once, in the transaction of the transition and of the
        /// <c>ImportReceipt</c>, with the mode and the rows applied; never the content of the file, a row, a key or a personal value. <c>SUPUESTO:</c> 06
        /// names the action but not its payload.
        /// </summary>
        public const string ImportCommitted = nameof(ImportCommitted);

        /// <summary>
        /// A confirmation that went from <c>Committing</c> to <c>Failed</c> with the zero effects proven in the same transaction (06 ENT-ImportJob, Fallo de la
        /// confirmación; P-10, approved by the owner on 28-dic-2026; BLK-F1-009 part 9g-3b-2b-2): by the system (<c>ImportCommitJob</c>), once per transition
        /// the compare-and-set confirms, with the <c>reason</c> of the catalog (<c>RetriesExhausted</c>, <c>RowsNotValid</c>, <c>NoRowApplied</c>); never the
        /// content of the file, a row, a key or a personal value.
        /// </summary>
        public const string ImportCommitFailed = nameof(ImportCommitFailed);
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

    /// <summary>A rule of verification (06 ENT-VerificationRule): nothing personal. Its text goes as a JSON object, so each change shows the whole rule.</summary>
    public static AuditedFields<VerificationRule> VerificationRule { get; } = new AuditedFields<VerificationRule>()
        .Plain(nameof(Persistence.VerificationRule.Name))
        .Plain(nameof(Persistence.VerificationRule.Version))
        .Plain(nameof(Persistence.VerificationRule.ExpressionJson), json: true)
        .Plain(nameof(Persistence.VerificationRule.FailureAction))
        .Plain(nameof(Persistence.VerificationRule.Status))
        .Unaudited(Common);

    /// <summary>A group of policies (06 ENT-PolicyGroup): nothing personal; its members are audited as rows of each worker.</summary>
    public static AuditedFields<PolicyGroup> PolicyGroup { get; } = new AuditedFields<PolicyGroup>()
        .Plain(nameof(Persistence.PolicyGroup.Name))
        .Plain(nameof(Persistence.PolicyGroup.Priority))
        .Plain(nameof(Persistence.PolicyGroup.MembershipMode))
        .Plain(nameof(Persistence.PolicyGroup.Status))
        .Unaudited(Common);

    /// <summary>
    /// A geofence (06 ENT-Geofence): the zone of a work site, nothing personal. Its shape lives in its versions, which the commands add to the entry as the
    /// field <c>version</c> (<c>GeofenceRules.AuditVersion</c>).
    /// </summary>
    public static AuditedFields<Geofence> Geofence { get; } = new AuditedFields<Geofence>()
        .Plain(nameof(Persistence.Geofence.WorkSiteId))
        .Plain(nameof(Persistence.Geofence.Name))
        .Plain(nameof(Persistence.Geofence.Status))
        .Unaudited(Common);

    /// <summary>
    /// An allowed range of a web punch (06 ENT-AllowedIpRange): a network of the company and its label, nothing personal. Its two addresses repeat the
    /// network in bytes, so only the text goes.
    /// </summary>
    public static AuditedFields<AllowedIpRange> AllowedIpRange { get; } = new AuditedFields<AllowedIpRange>()
        .Plain(nameof(Persistence.AllowedIpRange.ScopeType))
        .Plain(nameof(Persistence.AllowedIpRange.ScopeId))
        .Plain(nameof(Persistence.AllowedIpRange.Cidr))
        .Plain(nameof(Persistence.AllowedIpRange.Label))
        .Plain(nameof(Persistence.AllowedIpRange.ValidFrom))
        .Plain(nameof(Persistence.AllowedIpRange.ValidTo))
        .Plain(nameof(Persistence.AllowedIpRange.Status))
        .Unaudited([.. Common, nameof(Persistence.AllowedIpRange.Family), nameof(Persistence.AllowedIpRange.RangeStart), nameof(Persistence.AllowedIpRange.RangeEnd)]);

    /// <summary>
    /// An invitation to activate an account (06 ENT-Invitation): its channel, state, code, dates and reminders, nothing personal. The code is the id of its
    /// row in <c>identity.ActivationCode</c>, never its value nor its hash.
    /// </summary>
    public static AuditedFields<Invitation> Invitation { get; } = new AuditedFields<Invitation>()
        .Plain(nameof(Persistence.Invitation.EmployeeId))
        .Plain(nameof(Persistence.Invitation.Channel))
        .Plain(nameof(Persistence.Invitation.ActivationCodeId))
        .Plain(nameof(Persistence.Invitation.Status))
        .Plain(nameof(Persistence.Invitation.SentAtUtc))
        .Plain(nameof(Persistence.Invitation.ExpiresAtUtc))
        .Plain(nameof(Persistence.Invitation.ActivatedAtUtc))
        .Plain(nameof(Persistence.Invitation.ReminderCount))
        .Unaudited(Common);

    /// <summary>
    /// A value of a policy (06 ENT-PolicyValue): the key, the level and the value are configuration; a worker of an <c>Employee</c> level is their
    /// pseudonymous id. The reason is free text an administrator writes and could name a person, so only whether it changed and its digest. Who accepted
    /// the legal warning is the actor of the entry, and the field keeps that same pseudonymous id, as the person of an assignment of a role.
    /// </summary>
    public static AuditedFields<PolicyValue> PolicyValue { get; } = new AuditedFields<PolicyValue>()
        .Plain(nameof(Persistence.PolicyValue.Policy))
        .Plain(nameof(Persistence.PolicyValue.Key))
        .Plain(nameof(Persistence.PolicyValue.ScopeType))
        .Plain(nameof(Persistence.PolicyValue.ScopeId))
        .Plain(nameof(Persistence.PolicyValue.ValueJson), json: true)
        .Plain(nameof(Persistence.PolicyValue.ValidFrom))
        .Plain(nameof(Persistence.PolicyValue.ValidTo))
        .Personal(nameof(Persistence.PolicyValue.ChangeReason))
        .Plain(nameof(Persistence.PolicyValue.LegalWarningAcceptedByUserId))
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

    /// <summary>
    /// A worker (06 ENT-Employee): their names, contact and the dates of a minor (D36) are personal. The restriction of overtime (DS, RN-086) is
    /// sensitive and a boolean: only whether it changed, never a digest. CURP, RFC and NSS are encrypted; their columns stay out and
    /// <see cref="WorkerChanges"/> records them from their values (<c>curp</c>, <c>rfc</c>, <c>nss</c>).
    /// </summary>
    public static AuditedFields<Employee> Employee { get; } = new AuditedFields<Employee>()
        .Personal(nameof(Persistence.Employee.GivenNames))
        .Personal(nameof(Persistence.Employee.FamilyName))
        .Personal(nameof(Persistence.Employee.SecondFamilyName))
        .Personal(nameof(Persistence.Employee.DisplayName))
        .Personal(nameof(Persistence.Employee.Email))
        .Personal(nameof(Persistence.Employee.Phone))
        .Personal(nameof(Persistence.Employee.Age16Date))
        .Personal(nameof(Persistence.Employee.MajorityDate))
        .Sensitive(nameof(Persistence.Employee.OvertimeRestricted))
        .Plain(nameof(Persistence.Employee.UsesKioskOnly))
        .Plain(nameof(Persistence.Employee.DataLifecycleState))
        .Plain(nameof(Persistence.Employee.BlockedAtUtc))
        .Plain(nameof(Persistence.Employee.DissociatedAtUtc))
        .Unaudited(
        [
            .. Common,
            nameof(Persistence.Employee.CurpCipher), nameof(Persistence.Employee.CurpBlindIndex),
            nameof(Persistence.Employee.RfcCipher), nameof(Persistence.Employee.RfcBlindIndex),
            nameof(Persistence.Employee.NssCipher), nameof(Persistence.Employee.NssBlindIndex),

            // The provenance of an imported registration (06 ENT-ImportJob, Procedencia de los efectos): set once in the insert and never changed
            // (a later trigger of db/security keeps it), a pseudonymised metadatum kept out of the entries; the import audits itself (ImportCommitted).
            nameof(Persistence.Employee.SourceImportJobId),
        ]);

    /// <summary>
    /// A labour relation (06 ENT-Employment): the number of the worker is personal (08 D01: identification, as 06 marks it in the dimension of lists),
    /// so it goes as a field of its own, outside the object of the row. The worker is the entity of the entry, so it is not repeated.
    /// </summary>
    public static AuditedFields<Employment> Employment { get; } = new AuditedFields<Employment>()
        .Plain(nameof(Persistence.Employment.EmployerId))
        .Personal(nameof(Persistence.Employment.EmployeeNumber))
        .Plain(nameof(Persistence.Employment.HireDate))
        .Plain(nameof(Persistence.Employment.SeniorityDate))
        .Plain(nameof(Persistence.Employment.TerminationDate))
        .Plain(nameof(Persistence.Employment.TerminationReasonCode))
        .Plain(nameof(Persistence.Employment.IsTrustedPosition))
        .Plain(nameof(Persistence.Employment.PayPeriodFrequency))
        .Unaudited([.. Common, nameof(Persistence.Employment.EmployeeId), nameof(Persistence.Employment.SourceImportJobId)]);

    /// <summary>An adscription (06 ENT-EmployeeAssignment): nothing personal.</summary>
    public static AuditedFields<EmployeeAssignment> EmployeeAssignment { get; } = new AuditedFields<EmployeeAssignment>()
        .Plain(nameof(Persistence.EmployeeAssignment.WorkSiteId))
        .Plain(nameof(Persistence.EmployeeAssignment.DepartmentId))
        .Plain(nameof(Persistence.EmployeeAssignment.Position))
        .Plain(nameof(Persistence.EmployeeAssignment.ValidFrom))
        .Plain(nameof(Persistence.EmployeeAssignment.ValidTo))
        .Unaudited([.. Common, nameof(Persistence.EmployeeAssignment.EmployeeId), nameof(Persistence.EmployeeAssignment.SourceImportJobId)]);

    /// <summary>A direct manager (06 ENT-ManagerAssignment): the manager is the pseudonymous id of another worker.</summary>
    public static AuditedFields<ManagerAssignment> ManagerAssignment { get; } = new AuditedFields<ManagerAssignment>()
        .Plain(nameof(Persistence.ManagerAssignment.ManagerEmployeeId))
        .Plain(nameof(Persistence.ManagerAssignment.ValidFrom))
        .Plain(nameof(Persistence.ManagerAssignment.ValidTo))
        .Unaudited([.. Common, nameof(Persistence.ManagerAssignment.EmployeeId)]);

    /// <summary>A membership of a team (06 ENT-Team, D38): its key is the team, the worker and the first day; it has no id of its own.</summary>
    public static AuditedFields<TeamMembership> TeamMembership { get; } = new AuditedFields<TeamMembership>()
        .Plain(nameof(Persistence.TeamMembership.TeamId))
        .Plain(nameof(Persistence.TeamMembership.ValidFrom))
        .Plain(nameof(Persistence.TeamMembership.ValidTo))
        .Unaudited([.. Common.Where(static column => column != "Id"), nameof(Persistence.TeamMembership.EmployeeId)]);

    /// <summary>A membership of a group of policies (06 ENT-PolicyGroup): like a membership of a team, its key is the group, the worker and the first day.</summary>
    public static AuditedFields<PolicyGroupMembership> PolicyGroupMembership { get; } = new AuditedFields<PolicyGroupMembership>()
        .Plain(nameof(Persistence.PolicyGroupMembership.PolicyGroupId))
        .Plain(nameof(Persistence.PolicyGroupMembership.ValidFrom))
        .Plain(nameof(Persistence.PolicyGroupMembership.ValidTo))
        .Plain(nameof(Persistence.PolicyGroupMembership.Source))
        .Unaudited([.. Common.Where(static column => column != "Id"), nameof(Persistence.PolicyGroupMembership.EmployeeId)]);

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
