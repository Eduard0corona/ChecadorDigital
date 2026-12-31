using System.Text.RegularExpressions;
using Jornada.Modules.Compliance.Contracts.Retention;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>Where a pair category–store of the inventory stands (BLK-F1-033 §2, item 5; D56: partial delivery with the pending named).</summary>
internal enum PersonalDataStoreStatus
{
    /// <summary>The store exists and a registered <see cref="IPersonalDataHandler"/> covers the pair.</summary>
    Handled,

    /// <summary>The store exists and holds personal data of the category, and its handler is still to be written by the block or part named.</summary>
    HandlerPending,

    /// <summary>The store does not exist yet: the block named creates it, and with it its handler (D56).</summary>
    StorePending,
}

/// <summary>
/// One pair category–store of the inventory (BLK-F1-033 §2): the category of personal data, the store that holds it and where the pair stands.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33c-2b): a pending pair names who closes it, a block of 10 (<c>BLK-F1-023</c>) or a part of this block (<c>33i-1</c>), never free
/// text; a handled pair names none.
/// </remarks>
internal sealed partial record PersonalDataInventoryEntry
{
    private PersonalDataInventoryEntry(DataCategory category, PersonalDataStore store, PersonalDataStoreStatus status, string? pendingIn)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "A category of 06 ENT-RetentionPolicy.");
        }

        if (status is PersonalDataStoreStatus.Handled != pendingIn is null || (pendingIn is not null && !PendingName().IsMatch(pendingIn)))
        {
            throw new ArgumentException("A pending pair names its block (BLK-Fx-nnn) or its part (33x or 33x-n); a handled pair names none.", nameof(pendingIn));
        }

        Category = category;
        Store = store;
        Status = status;
        PendingIn = pendingIn;
    }

    /// <summary>The category of the data.</summary>
    public DataCategory Category { get; }

    /// <summary>The store that holds it.</summary>
    public PersonalDataStore Store { get; }

    /// <summary>Where the pair stands.</summary>
    public PersonalDataStoreStatus Status { get; }

    /// <summary>The block or part that closes a pending pair; null when handled.</summary>
    public string? PendingIn { get; }

    /// <summary>A pair that a registered handler covers.</summary>
    public static PersonalDataInventoryEntry Handled(DataCategory category, PersonalDataStore store) => new(category, store, PersonalDataStoreStatus.Handled, null);

    /// <summary>A store that exists, holds data of the category and waits for its handler in <paramref name="pendingIn"/>.</summary>
    public static PersonalDataInventoryEntry HandlerPending(DataCategory category, PersonalDataStore store, string pendingIn) =>
        new(category, store, PersonalDataStoreStatus.HandlerPending, pendingIn);

    /// <summary>A store that the block <paramref name="block"/> creates, with its handler.</summary>
    public static PersonalDataInventoryEntry StorePending(DataCategory category, PersonalDataStore store, string block) =>
        new(category, store, PersonalDataStoreStatus.StorePending, block);

    /// <summary>The pair and where it stands, as <c>Location Sql:time.PunchLocation HandlerPending 33g-1</c>.</summary>
    public override string ToString() => $"{Category} {Store} {Status}{(PendingIn is null ? string.Empty : " " + PendingIn)}";

    [GeneratedRegex("^(BLK-F[0-4]-[0-9]{3}|33[a-z](-[0-9])?)$", RegexOptions.CultureInvariant)]
    private static partial Regex PendingName();
}

/// <summary>Why a table that names a person holds no personal data of a titular for the inventory (BLK-F1-033 §2).</summary>
internal enum NoTitularDataReason
{
    /// <summary>Configuration of the tenant, its employers or its work sites; a person appears at most as whoever wrote it (an attribution column, which is <see cref="DataCategory.Audit"/> through the audit log).</summary>
    Configuration,

    /// <summary>Data of the employer or its representative, not of a worker: the purposes of Jornada as controller (§2, <c>PREGUNTA ABIERTA</c> of §5).</summary>
    Employer,

    /// <summary>The integrity of the chains, roots and anchors, or the keys of the tenant: digests and ids that name no one.</summary>
    Integrity,

    /// <summary>The bookkeeping of retention (runs and the categories of a hold): counts and categories, never a person.</summary>
    Bookkeeping,

    /// <summary>A catalog shared by every tenant (municipalities, regulatory parameters, roles).</summary>
    Catalog,
}

/// <summary>A table reviewed as holding no personal data of a titular, with the reason (BLK-F1-033 §2).</summary>
/// <param name="Store">The table.</param>
/// <param name="Reason">Why.</param>
internal sealed record NoTitularDataStore(PersonalDataStore Store, NoTitularDataReason Reason);

/// <summary>
/// The inventory of categories by store of BLK-F1-033 §2 (D56), as data of Compliance: every pair category–store with personal data, handled or pending
/// with its block; the operational stores of 06 §8, which keep their own cleanup and no handler claims; and the tables reviewed as holding no personal
/// data of a titular. The gate of D56 (<c>Jornada.Api.Tests</c>, <c>PersonalDataInventoryGateTests</c>) compares it with the handlers the hosts register,
/// with <c>db/security/table-classes.json</c> and with the snapshots of the models.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 33c-2b), from the <c>SUPUESTO</c>s of §2: the assignments of Scheduling to a person and the pseudonymous relations of
/// <c>org</c> are <see cref="DataCategory.TimeRecord"/>; the attribution columns (<c>CreatedByUserId</c> and the like) are
/// <see cref="DataCategory.Audit"/> through the audit log, so a table that names a person only that way is <see cref="NoTitularDataReason.Configuration"/>;
/// <c>compl.DpaAcceptance</c> is <see cref="DataCategory.Account"/>. New here: <c>sched.ShiftOverride</c> and <c>org.PolicyValue</c> (a value can be set
/// for one employee) are <see cref="DataCategory.TimeRecord"/>; the ARCO request with its events, its resolution and its runs is
/// <see cref="DataCategory.Requests"/> (06 ENT-ArcoRequest: "R-LAB del titular", and the notes are deleted on dissociation as in the requests); the legal
/// hold and the purge log are <see cref="DataCategory.Audit"/> (<c>PREGUNTA ABIERTA</c> 26).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a store pending lists the tables of 06 that §2 names as pending (each block of 10 creates them). The other future tables of 06 that
/// name a person are not listed: the gate makes the block that creates each one classify it here before it merges.
/// </para>
/// </remarks>
internal static class PersonalDataInventory
{
    /// <summary>The part that writes the handlers of the stores that exist, where no other block or part does (access of every handler, §2 item 2).</summary>
    private const string AccessPart = "33i-1";

    /// <summary>Every pair category–store with personal data, in the order of <see cref="DataCategory"/>.</summary>
    public static IReadOnlyList<PersonalDataInventoryEntry> Entries { get; } = BuildEntries();

    /// <summary>
    /// The operational stores of 06 §8 (<c>OutboxMessage</c>/<c>InboxMessage</c> 7 days, <c>IdempotencyRecord</c> 24 h, the files of the exports 7 days),
    /// the queue of the recalculation and the storage of the jobs of the Worker (<c>hangfire</c>): they keep their own cleanup, never enter an ARCO
    /// resolution by category and no handler claims them.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (MINOR of #407, part 33d): the tables of <c>hangfire</c> are those the install script of Hangfire.SqlServer leaves (the migrator runs
    /// it, <c>HangfireSchemaMigration</c>). They are operational, not reviewed as holding no personal data: the arguments of a job carry ids of the tenant
    /// and of what it processes, never the data of a titular (ADR-012). Hangfire expires by itself only the jobs that end in a final state (succeeded or
    /// deleted) and their state. A job that exhausts its retries ends <c>Failed</c>, which is not final and has no expiry, so it stays in
    /// <c>hangfire.Job</c>, <c>hangfire.State</c> (with the type, message and stack of its exception) and <c>hangfire.JobParameter</c> until someone
    /// deletes it or sends it again (review of #410, thread 4913051438). That is the case of the global filter of the Worker
    /// (<c>JobsServiceCollectionExtensions</c>: <c>AutomaticRetry</c> with 10 attempts and the default <c>OnAttemptsExceeded = Fail</c>, and none for
    /// <c>JobWithoutTenantException</c>) and of the jobs that keep it (<c>RecalculateWorkdaysJob</c>, <c>GenerateExportJob</c> and the jobs of
    /// Integrity); the ones that say <c>Delete</c> (the missing punches, the expired exports, the reconciliation of the daily facts) leave nothing.
    /// <c>PREGUNTA ABIERTA</c> 30 of the note of BLK-F1-033: a filter of state that gives a failed job an expiry (the 7 days of the outbox, 06 §8) or
    /// <c>Delete</c> where a failure needs no human review; until it is answered, the retries of the jobs do not change.
    /// <para>
    /// <c>SUPUESTO</c> (BLK-F1-032 part 32i-1): <c>rep.ExportEmployee</c>, the ids of the workers in the file of an export of a report (which its download
    /// checks against the scope of today, D54), lives as long as that file: the cleanup of the exports deletes its rows when the files expire (7 days).
    /// </para>
    /// <para>
    /// <c>SUPUESTO</c> (BLK-F1-009 part 9f-2a): the imports are operational stores of 06 §8 (R-OPS) with their own cleanup, <c>ImportMaintenanceJob</c>
    /// (06 ENT-ImportJob): the CSV of the container <c>imports</c> and its reservation (<c>org.ImportUpload</c>) until its deletion is verified, and the job
    /// with its rows (<c>org.ImportJob</c>, <c>org.ImportJobRow</c>, whose normalized values and errors are personal data) 30 days after it ends, each
    /// after asking the legal hold. That job arrives with a later part of the block (9f-2c), before any deployment that uploads files. The receipt and the
    /// counter of admissions hold no personal data (06).
    /// </para>
    /// <para>
    /// <c>notif.MissingPunchReconciliation</c> (BLK-F1-021 part 21g-2), the state of the reconciliation of the escalated notices of a tenant, holds no personal
    /// data and lives as long as the tenant (06 §8, «Operativas»): <c>retention.usp_PurgeTenant</c> deletes it. <c>PREGUNTA ABIERTA</c> (<c>PA-021-33</c> of
    /// the note of BLK-F1-021): that procedure does not exist yet (BLK-F1-033, the offboarding of a tenant), so until it does nothing deletes the row.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PersonalDataStore> Operational { get; } =
    [
        PersonalDataStore.Table("api.IdempotencyRecord"),
        PersonalDataStore.Table("att.RecalcQueue"),
        PersonalDataStore.Table("hangfire.AggregatedCounter"),
        PersonalDataStore.Table("hangfire.Counter"),
        PersonalDataStore.Table("hangfire.Hash"),
        PersonalDataStore.Table("hangfire.Job"),
        PersonalDataStore.Table("hangfire.JobParameter"),
        PersonalDataStore.Table("hangfire.JobQueue"),
        PersonalDataStore.Table("hangfire.List"),
        PersonalDataStore.Table("hangfire.Schema"),
        PersonalDataStore.Table("hangfire.Server"),
        PersonalDataStore.Table("hangfire.Set"),
        PersonalDataStore.Table("hangfire.State"),
        PersonalDataStore.Table("notif.MissingPunchReconciliation"),
        PersonalDataStore.Table("org.ImportJob"),
        PersonalDataStore.Table("org.ImportJobRow"),
        PersonalDataStore.Table("org.ImportUpload"),
        PersonalDataStore.Table("outbox.InboxMessage"),
        PersonalDataStore.Table("outbox.OutboxMessage"),
        PersonalDataStore.Table("rep.ExportEmployee"),
        PersonalDataStore.Table("rep.ExportFile"),
        PersonalDataStore.Table("rep.ExportJob"),
        PersonalDataStore.Container("exports"),
        PersonalDataStore.Container("imports"),
    ];

    /// <summary>The tables reviewed as holding no personal data of a titular, each with its reason.</summary>
    public static IReadOnlyList<NoTitularDataStore> WithoutTitularData { get; } = BuildWithoutTitularData();

    /// <summary>The pairs of <paramref name="category"/>.</summary>
    /// <param name="category">The category.</param>
    public static IEnumerable<PersonalDataInventoryEntry> Of(DataCategory category) => Entries.Where(entry => entry.Category == category);

    /// <summary>
    /// The stores of <paramref name="category"/> that exist and hold its data without a handler: what an operation of the pipeline on that category would
    /// not touch. Not used by the pipeline yet (<c>PREGUNTA ABIERTA</c> 25 of the note of BLK-F1-033 stays open).
    /// </summary>
    /// <param name="category">The category.</param>
    public static IEnumerable<PersonalDataInventoryEntry> WithoutHandler(DataCategory category) =>
        Of(category).Where(entry => entry.Status == PersonalDataStoreStatus.HandlerPending);

    private static List<PersonalDataInventoryEntry> BuildEntries()
    {
        var entries = new List<PersonalDataInventoryEntry>();

        void Pending(DataCategory category, string pendingIn, params string[] tables) =>
            entries.AddRange(tables.Select(table => PersonalDataInventoryEntry.HandlerPending(category, PersonalDataStore.Table(table), pendingIn)));

        void Future(DataCategory category, string block, params string[] tables) =>
            entries.AddRange(tables.Select(table => PersonalDataInventoryEntry.StorePending(category, PersonalDataStore.Table(table), block)));

        void Handled(DataCategory category, params string[] tables) =>
            entries.AddRange(tables.Select(table => PersonalDataInventoryEntry.Handled(category, PersonalDataStore.Table(table))));

        // TimeRecord: the record of the workday and what makes it (§2), the relations of org and the assignments of Scheduling (SUPUESTO of §2).
        Pending(
            DataCategory.TimeRecord,
            AccessPart,
            "integ.LedgerEntry",
            "integ.ChainHead");

        // The weekly summary, its answers and its cases of objection (BLK-F1-028 part 28b creates them, with no writer yet), with their handlers (part 28c of
        // the same block; 08 §4.10 names "resúmenes semanales y objeciones" in the row of the record), registered by Attendance before part 28d-1 issues a
        // summary or part 28e writes an answer or a case of real data (D56); and the operations and the links of a case (06 R-LAB Timesheet*; part 28f-2a-2),
        // before the port and the scan of references write them.
        Handled(
            DataCategory.TimeRecord,
            "att.Timesheet",
            "att.TimesheetAcknowledgement",
            "att.TimesheetObjectionCase",
            "att.TimesheetObjectionCaseOperation",
            "att.TimesheetObjectionCaseLink");

        // The events of the transitions of the subjects of att and their suppressible notes (06 §3.7; BLK-F1-028 part 28f-1b-1 creates them with their
        // handlers, before /assign and /resolve of part 28f-1b-2 write the first one: D56, PA-028-19). Today their subject is a case of objection, part of the
        // record (08 §4.10, "resúmenes semanales y objeciones"); the notices and absences of phase 2 add their pair with their blocks.
        Handled(DataCategory.TimeRecord, "att.AttendanceEvent", "att.AttendanceNote");

        // The identification of the worker and the relations of org, with their handlers (part 33i-1c-1), registered by the module.
        Handled(
            DataCategory.TimeRecord,
            "org.Employee",
            "org.Employment",
            "org.EmployeeAssignment",
            "org.ManagerAssignment",
            "org.ManagerClosure",
            "org.TeamMembership",
            "org.Team",
            "org.WorkSite",
            "org.RoleAssignment",
            "org.PolicyGroupMembership",
            "org.PolicyValue");

        // The assignments of schedule and of work mode of a person and their changes of shift, with their handlers (part 33i-1c-2), registered by the module.
        Handled(DataCategory.TimeRecord, "sched.ScheduleAssignment", "sched.HybridPattern", "sched.WorkModeAssignment", "sched.ShiftOverride");

        // The punch and what surrounds it: the punches, the attempts, the annotations and the changes of status of the chain, the state of the sequence and
        // the status in force of each punch, with their handlers (part 33i-1b-1), registered by the module.
        Handled(
            DataCategory.TimeRecord,
            "time.Punch",
            "time.PunchAttempt",
            "time.PunchAnnotation",
            "time.PunchStatusChange",
            "time.EmployeePunchState",
            "time.PunchView");

        // The corrections of the record with the events of their life and the notes about the punches and the corrections, with their handlers (part
        // 33i-1b-2), and the outcome of each operation of the port of the objection (06 R-LAB PunchCorrection*; BLK-F1-028 part 28f-2a-3), registered by
        // the module.
        Handled(DataCategory.TimeRecord, "time.PunchCorrection", "time.PunchCorrectionEvent", "time.PunchCorrectionOperationOutcome", "time.PunchNote");

        // What derives from the record (06 §5.1: projections; 08 §4.10, the aggregates "como parte del acceso"): the calculated workdays and the missing
        // punches of att and the daily facts of rep, with their handlers (part 33i-1d-1), registered by their modules.
        Handled(DataCategory.TimeRecord, "att.WorkdayRecord", "att.MissingPunch", "rep.DailyEmployeeFact");

        // The acts of the worker before the agreements, their standing and their consents, with their handlers (part 33i-1e-1), registered by Compliance.
        Handled(DataCategory.TimeRecord, "compl.AgreementAcceptance", "compl.ConsentEvent", "compl.EmployeeAgreementStatus");

        // Requests: the steps of the approvals and their notes, with their handlers (part 33i-1e-2b), registered by Requests; the ARCO requests (SUPUESTO
        // above); and the requests and incidents of phase 2 (06 §8: req.*, att.Incident, att.*Notice, Justification).
        Handled(DataCategory.Requests, "req.ApprovalStep", "req.RequestNote");

        // The delegations of the approvals and the escalations of their steps (BLK-F2-004 part 4b creates them, with no writer yet), with their handlers
        // (part 33i-1e-3), registered by Requests before part 4c writes a delegation or part 4j an escalation of real data (D56).
        Handled(DataCategory.Requests, "req.ApprovalDelegation", "req.ApprovalEscalation");

        // The requests and their events (BLK-F2-004 part 4e-1 creates their base, with no writer yet), with their handlers (part 33i-1e-4), registered by
        // Requests before the first subtype (BLK-F2-005) writes a request of real data (D56; SUPUESTO 72 of the note of BLK-F2-004).
        Handled(DataCategory.Requests, "req.Request", "req.RequestEvent");

        // The frozen routes of the subjects of the port (BLK-F2-004 part 4i-1; 06 ENT-ApprovalRouteSnapshot, «Solicitudes e incidencias»), with their handler,
        // registered by Requests in the same part that creates the table, before any environment turns on the freezing (D56).
        Handled(DataCategory.Requests, "req.ApprovalRouteSnapshot");

        // The ARCO requests about the worker, with their events, their resolutions and their runs, with their handlers (part 33i-1e-1).
        Handled(DataCategory.Requests, "compl.ArcoRequest", "compl.ArcoRequestEvent", "compl.ArcoResolution", "compl.ArcoCommandRun");

        // The notice of an escalated missing punch (BLK-F1-021 part 21g-1; 06 §8: «Solicitudes e incidencias», R-LAB with dissociation, not the 90 days of
        // the notifications, or the reconciliation would give the notice again). Since BLK-F1-033 part 33i-1d-2a its handler delivers it to its worker and
        // keeps it: the dissociation keeps the pseudonymous row (it has no note), and nothing deletes it (PA-021-30 of the note of BLK-F1-021).
        Handled(DataCategory.Requests, "notif.MissingPunchEscalationNotice");
        Future(DataCategory.Requests, "BLK-F2-005", "att.Incident", "att.LateArrivalNotice", "att.EarlyDepartureNotice", "att.Justification");
        Future(DataCategory.Requests, "BLK-F2-008", "req.VacationEntitlementPeriod", "req.VacationLedgerEntry", "req.VacationBalance", "req.VacationStatement");
        Future(DataCategory.Requests, "BLK-F2-010", "req.Absence", "att.AbsenceNotice", "att.UnjustifiedAbsence");

        // Location and Network of TimeTracking, with their handlers (part 33g-1e), registered by TimeTracking: they deliver through the context. Handled
        // names the registered handler, not a finished suppression: the ARCO suppression of the punches erases through the signed procedures, which evaluate
        // the legal holds themselves (part 33g-1e2), but their retention by term fails closed until the retention policy is in the database (BLK-F2-001).
        // The ARCO suppression of Network finishes in the pipeline since part 33g-1f-1: the network of the punches that is free is erased, the network of
        // the audit log and the rejected submissions are kept for their retention of security (not applicable), so a finished execution is no total
        // suppression (what is disputed, under review or held is kept too).
        Handled(DataCategory.Location, "time.PunchLocation");

        Future(DataCategory.Selfie, "BLK-F1-023", "time.PunchEvidence");
        entries.Add(PersonalDataInventoryEntry.StorePending(DataCategory.Selfie, PersonalDataStore.Container("selfies"), "BLK-F1-023"));

        Handled(DataCategory.Network, "time.PunchNetwork", "time.RejectedSubmission");

        // The network of the entries of the audit log where the titular acted, with its handler (part 33i-1e-2a), registered by Compliance: it delivers;
        // its early ARCO cancellation does not apply during the retention of security of the log (08 §4.10; open question 115), and its signed boundary,
        // retention.usp_SuppressAuditEntryNetworks, refuses every call (part 33g-1f-1); its retention by term fails closed until BLK-F2-001.
        Handled(DataCategory.Network, "compl.AuditEntryNetwork");

        // The risk signals of the punches, with their handler (part 33i-1b-2), registered by TimeTracking.
        Handled(DataCategory.RiskSignals, "time.RiskSignal");

        Future(DataCategory.HealthDocuments, "BLK-F2-010", "req.MedicalLeave", "compl.Attachment");
        entries.Add(PersonalDataInventoryEntry.StorePending(DataCategory.HealthDocuments, PersonalDataStore.Container("attachments"), "BLK-F2-010"));

        // The audit log, the legal holds and the purge log, with their handlers (part 33i-1e-2a), registered by Compliance (PREGUNTA ABIERTA 26 for the
        // last two).
        Handled(DataCategory.Audit, "compl.AuditEntry", "compl.LegalHold", "compl.PurgeLogEntry");

        // Account: the whole identity schema with a person (§2), the invitation, the contact of the employee and the DPA (SUPUESTO of §2).
        Pending(
            DataCategory.Account,
            AccessPart,
            "identity.User",
            "identity.TenantMembership",
            "identity.ActivationCode",
            "identity.UserClaim",
            "identity.UserLogin",
            "identity.UserPasskey",
            "identity.UserToken",
            "identity.OpenIddictAuthorizations",
            "identity.OpenIddictTokens");
        Handled(DataCategory.Account, "org.Invitation", "org.Employee");

        // The DPA the user of the worker accepted for the tenant, with its handler (part 33i-1e-1).
        Handled(DataCategory.Account, "compl.DpaAcceptance");
        Future(DataCategory.Account, "BLK-F1-021", "notif.DeviceToken");
        Future(DataCategory.Account, "BLK-F2-002", "org.KioskCredential");

        // Notifications: the tables of BLK-F1-021 and their handlers (part 21e-1), registered by the module before real data (D56).
        Handled(DataCategory.Notifications, "notif.Notification", "notif.NotificationDelivery");

        return entries;
    }

    private static List<NoTitularDataStore> BuildWithoutTitularData()
    {
        var reviewed = new List<NoTitularDataStore>();

        void Add(NoTitularDataReason reason, params string[] tables) =>
            reviewed.AddRange(tables.Select(table => new NoTitularDataStore(PersonalDataStore.Table(table), reason)));

        Add(
            NoTitularDataReason.Configuration,
            "compl.PrivacyNotice",
            "compl.PrivacyNoticeVersion",
            "compl.TimeRecordingAgreement",
            "compl.TimeRecordingAgreementVersion",
            "identity.OpenIddictApplications",
            "identity.OpenIddictScopes",
            "org.AllowedIpRange",
            "org.Department",
            "org.DepartmentClosure",
            "org.EmployerRegistration",
            "org.Geofence",
            "org.GeofenceVersion",
            "org.Kiosk",
            "org.KioskPairingCode",
            "org.KioskStatus",
            "org.PolicyGroup",
            "org.VerificationRule",
            "org.WorkSiteEmployer",
            "plat.AuthorityExportTemplate",

            // BLK-F2-004 part 4i-3b-1: the flags of the platform by plan, tenant or ring (a key, a scope and a JSON value, never a person).
            "plat.FeatureFlag",
            "plat.Tenant",

            // SUPUESTO (BLK-F2-004 part 4h-1): the routes of approval are configuration by kind and scope (06 ENT-ApprovalRoute); a SpecificUser level
            // names who decides, as the assignment of a role would, never data of the titular of a request.
            "req.ApprovalRoute",
            "sched.HolidayCalendar",
            "sched.HolidayCalendarEntry",
            "sched.ShiftRotation",
            "sched.ShiftRotationCrew",
            "sched.WorkSchedule",
            "sched.WorkScheduleVersion",
            "sched.WorkWeekDistribution");
        Add(NoTitularDataReason.Employer, "org.Employer", "plat.PublicVerificationRecord");
        Add(NoTitularDataReason.Integrity, "compl.TenantDataKey", "integ.AuditChainHead", "integ.DailyAnchor", "integ.DailyMerkleRoot");
        Add(
            NoTitularDataReason.Bookkeeping,
            "compl.LegalHoldCategory",
            "compl.RetentionRun",
            "org.ImportAdmissionCounter",
            "org.ImportReceipt",

            // BLK-F2-004 part 4h-2b-3a: the state of the provisioning of a tenant (its id and two instants).
            "plat.TenantProvisioning");
        Add(
            NoTitularDataReason.Catalog,
            "plat.AnonymizerNetwork",
            "plat.Municipality",
            "plat.RegulatoryParameter",
            "plat.RegulatoryParameterSet",
            "plat.Role",
            "plat.RolePermission",
            "plat.StatutoryHoliday");

        return reviewed;
    }
}
