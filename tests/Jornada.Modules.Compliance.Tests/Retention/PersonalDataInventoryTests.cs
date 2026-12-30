using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The inventory of categories by store as data (BLK-F1-033 §2, item 5; D56). Whether it matches the tables and the handlers of the hosts is the gate's
/// (<c>Jornada.Api.Tests</c>, <c>PersonalDataInventoryGateTests</c>); here, its own shape.
/// </summary>
public sealed class PersonalDataInventoryTests
{
    private static readonly string[] OrganizationTimeRecord =
    [
        "org.Employee", "org.Employment", "org.EmployeeAssignment", "org.ManagerAssignment", "org.ManagerClosure", "org.TeamMembership", "org.Team", "org.WorkSite",
        "org.RoleAssignment", "org.PolicyGroupMembership", "org.PolicyValue",
    ];

    private static readonly string[] SchedulingTimeRecord = ["sched.ScheduleAssignment", "sched.HybridPattern", "sched.WorkModeAssignment", "sched.ShiftOverride"];

    private static readonly string[] DerivedTimeRecord = ["att.WorkdayRecord", "att.MissingPunch", "rep.DailyEmployeeFact"];

    private static readonly string[] WeeklySummaryTimeRecord =
    [
        "att.Timesheet", "att.TimesheetAcknowledgement", "att.TimesheetObjectionCase", "att.TimesheetObjectionCaseOperation", "att.TimesheetObjectionCaseLink",
    ];

    private static readonly string[] PunchTimeRecord =
        ["time.Punch", "time.PunchAttempt", "time.PunchAnnotation", "time.PunchStatusChange", "time.EmployeePunchState", "time.PunchView"];

    private static readonly string[] CorrectionTimeRecord =
        ["time.PunchCorrection", "time.PunchCorrectionEvent", "time.PunchCorrectionOperationOutcome", "time.PunchNote"];

    private static readonly string[] ComplianceTimeRecord = ["compl.AgreementAcceptance", "compl.ConsentEvent", "compl.EmployeeAgreementStatus"];

    private static readonly string[] ArcoRequests = ["compl.ArcoRequest", "compl.ArcoRequestEvent", "compl.ArcoResolution", "compl.ArcoCommandRun"];

    private static readonly string[] ComplianceAudit = ["compl.AuditEntry", "compl.LegalHold", "compl.PurgeLogEntry"];

    [Fact]
    public void D56_every_category_has_its_stores_each_pair_once_and_nothing_is_handled_before_a_module_registers_a_handler()
    {
        Enum.GetValues<DataCategory>().ShouldAllBe(category => PersonalDataInventory.Of(category).Any(), "each of the ten categories names its stores, existing or pending");
        PersonalDataInventory.Entries.GroupBy(entry => (entry.Category, entry.Store)).ShouldAllBe(group => group.Count() == 1);
        PersonalDataInventory.Entries.Where(entry => entry.Status == PersonalDataStoreStatus.Handled).Select(entry => entry.ToString()).ShouldBe(
            [
                "Notifications Sql:notif.Notification Handled",
                "Notifications Sql:notif.NotificationDelivery Handled",
                .. OrganizationTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                .. SchedulingTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                .. DerivedTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                .. WeeklySummaryTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                "TimeRecord Sql:att.AttendanceEvent Handled",
                "TimeRecord Sql:att.AttendanceNote Handled",
                .. PunchTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                .. CorrectionTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                "RiskSignals Sql:time.RiskSignal Handled",
                .. ComplianceTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                .. ArcoRequests.Select(static table => $"Requests Sql:{table} Handled"),
                "Account Sql:org.Invitation Handled",
                "Account Sql:org.Employee Handled",
                "Account Sql:compl.DpaAcceptance Handled",
                "Network Sql:compl.AuditEntryNetwork Handled",
                "Location Sql:time.PunchLocation Handled",
                "Network Sql:time.PunchNetwork Handled",
                "Network Sql:time.RejectedSubmission Handled",
                .. ComplianceAudit.Select(static table => $"Audit Sql:{table} Handled"),
                "Requests Sql:notif.MissingPunchEscalationNotice Handled",
                "Requests Sql:req.ApprovalStep Handled",
                "Requests Sql:req.RequestNote Handled",
                "Requests Sql:req.ApprovalDelegation Handled",
                "Requests Sql:req.ApprovalEscalation Handled",
                "Requests Sql:req.Request Handled",
                "Requests Sql:req.RequestEvent Handled",
                "Requests Sql:req.ApprovalRouteSnapshot Handled",
            ],
            ignoreOrder: true,
            "only Notifications (BLK-F1-021 part 21e-1), Organization (part 33i-1c-1), Scheduling (part 33i-1c-2), Attendance and Reporting (part 33i-1d-1; the weekly summary of Attendance, BLK-F1-028 part 28c, and its events and notes, part 28f-1b-1), TimeTracking (parts 33i-1b-1, 33i-1b-2 and 33g-1e), Compliance (parts 33i-1e-1 and 33i-1e-2a), the notice of an escalated missing punch (part 33i-1d-2a) and Requests (parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4) register their handlers yet; the rest in 33i-1 and 33g-1");
        PersonalDataInventory.Entries.Where(entry => entry.Store.Name.StartsWith("compl.", StringComparison.Ordinal) && entry.Status == PersonalDataStoreStatus.HandlerPending)
            .ShouldBeEmpty("every store of compl with a person has its handler (parts 33i-1e-1 and 33i-1e-2a)");
        PersonalDataInventory.Entries.Where(entry => entry.Store.Name.StartsWith("req.", StringComparison.Ordinal) && entry.Status == PersonalDataStoreStatus.HandlerPending)
            .ShouldBeEmpty(
            "the steps and notes of req have their handlers (part 33i-1e-2b), the delegations and escalations of BLK-F2-004 part 4b theirs (part 33i-1e-3), and the requests and their events of part 4e-1 theirs (part 33i-1e-4), before the first subtype; the rest come with phase 2");
        PersonalDataInventory.Entries.Where(entry => entry.Store.Name.StartsWith("att.Timesheet", StringComparison.Ordinal)).Select(entry => entry.ToString()).ShouldBe(
            [.. WeeklySummaryTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled")],
            ignoreOrder: true,
            "the weekly summary, its answers and its cases (BLK-F1-028 part 28b) with their operations and links (part 28f-2a-2), each once and only in TimeRecord (08 §4.10), with their handlers since part 28c, before any part writes them");
        PersonalDataInventory.Entries.Where(entry => entry.Store.Name.StartsWith("att.Attendance", StringComparison.Ordinal)).Select(entry => entry.ToString()).ShouldBe(
            ["TimeRecord Sql:att.AttendanceEvent Handled", "TimeRecord Sql:att.AttendanceNote Handled"],
            ignoreOrder: true,
            "the events of a case of objection and the note with its explanation (BLK-F1-028 part 28f-1b-1), each once and only in TimeRecord, with their handlers before /assign and /resolve write them (D56, PA-028-19)");
        PersonalDataInventory.Entries.Where(entry => entry.Store.Name.StartsWith("sched.", StringComparison.Ordinal)).Select(entry => entry.ToString()).ShouldBe(
            [.. SchedulingTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled")],
            ignoreOrder: true,
            "the four stores of Scheduling with a person, each once and only in TimeRecord (part 33i-1c-2)");
        PersonalDataInventory.Entries.Where(entry => DerivedTimeRecord.Contains(entry.Store.Name)).Select(entry => entry.ToString()).ShouldBe(
            [.. DerivedTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled")],
            ignoreOrder: true,
            "what derives from the record, each once and only in TimeRecord, the category of its origin (part 33i-1d-1)");
        PersonalDataInventory.Entries.Where(entry => entry.Store.Name.StartsWith("time.", StringComparison.Ordinal)).Select(entry => entry.ToString()).ShouldBe(
            [
                .. PunchTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                .. CorrectionTimeRecord.Select(static table => $"TimeRecord Sql:{table} Handled"),
                "Location Sql:time.PunchLocation Handled",
                "Selfie Sql:time.PunchEvidence StorePending BLK-F1-023",
                "Network Sql:time.PunchNetwork Handled",
                "Network Sql:time.RejectedSubmission Handled",
                "RiskSignals Sql:time.RiskSignal Handled",
            ],
            ignoreOrder: true,
            "the punch and what surrounds it (part 33i-1b-1), the corrections, the notes and the signals (part 33i-1b-2) handled, and the location and the network with their signed suppression (part 33g-1e)");
        PersonalDataInventory.Of(DataCategory.RiskSignals).Select(entry => entry.ToString())
            .ShouldBe(["RiskSignals Sql:time.RiskSignal Handled"], "the one store of the category, handled by TimeTracking (part 33i-1b-2)");

        // Only the identification and the contact of a person live in one table under two categories (§2).
        PersonalDataInventory.Entries.GroupBy(entry => entry.Store).Where(group => group.Count() > 1).Select(group => group.Key.Name)
            .ShouldBe(["org.Employee"]);
        PersonalDataInventory.Of(DataCategory.Location).Single().ToString().ShouldBe("Location Sql:time.PunchLocation Handled");
        PersonalDataInventory.Of(DataCategory.Selfie).Select(entry => entry.ToString())
            .ShouldBe(["Selfie Sql:time.PunchEvidence StorePending BLK-F1-023", "Selfie Blob:selfies StorePending BLK-F1-023"], ignoreOrder: true);
    }

    [Fact]
    public void D56_a_store_is_personal_operational_or_reviewed_without_data_of_a_titular_never_two_of_those()
    {
        var personal = PersonalDataInventory.Entries.Select(entry => entry.Store).ToHashSet();
        var reviewed = PersonalDataInventory.WithoutTitularData.Select(store => store.Store).ToList();

        PersonalDataInventory.Operational.Select(store => store.ToString()).ShouldBe(
        [
            "Sql:api.IdempotencyRecord", "Sql:att.RecalcQueue", "Sql:hangfire.AggregatedCounter", "Sql:hangfire.Counter", "Sql:hangfire.Hash",
            "Sql:hangfire.Job", "Sql:hangfire.JobParameter", "Sql:hangfire.JobQueue", "Sql:hangfire.List", "Sql:hangfire.Schema", "Sql:hangfire.Server",
            "Sql:hangfire.Set", "Sql:hangfire.State", "Sql:notif.MissingPunchReconciliation", "Sql:org.ImportJob", "Sql:org.ImportJobRow",
            "Sql:org.ImportUpload", "Sql:outbox.InboxMessage", "Sql:outbox.OutboxMessage", "Sql:rep.ExportEmployee", "Sql:rep.ExportFile", "Sql:rep.ExportJob",
            "Blob:exports", "Blob:imports",
        ]);
        PersonalDataInventory.Operational.ShouldNotContain(store => personal.Contains(store));
        reviewed.ShouldBeUnique();
        reviewed.ShouldNotContain(store => personal.Contains(store) || PersonalDataInventory.Operational.Contains(store));
        reviewed.ShouldAllBe(store => store.Medium == PersonalDataMedium.Sql);
    }

    [Fact]
    public void D56_a_pending_pair_names_its_block_or_its_part_and_a_handled_one_names_none()
    {
        var store = PersonalDataStore.Table("time.PunchLocation");

        PersonalDataInventoryEntry.HandlerPending(DataCategory.Location, store, "33g-1").PendingIn.ShouldBe("33g-1");
        PersonalDataInventoryEntry.StorePending(DataCategory.Selfie, store, "BLK-F1-023").PendingIn.ShouldBe("BLK-F1-023");
        PersonalDataInventoryEntry.Handled(DataCategory.Location, store).PendingIn.ShouldBeNull();
        PersonalDataInventory.Entries.Where(entry => entry.Status != PersonalDataStoreStatus.Handled).ShouldAllBe(entry => entry.PendingIn != null);

        foreach (var name in new[] { "", "later", "BLK-F9-001", "BLK-F1-23", "33", "33G-1", "33g-12", " 33g-1" })
        {
            Should.Throw<ArgumentException>(() => PersonalDataInventoryEntry.HandlerPending(DataCategory.Location, store, name), name);
        }

        Should.Throw<ArgumentException>(() => PersonalDataInventoryEntry.HandlerPending(DataCategory.Location, store, null!));
        Should.Throw<ArgumentOutOfRangeException>(() => PersonalDataInventoryEntry.Handled((DataCategory)99, store));
    }

    [Fact]
    public void D56_the_notice_of_an_escalated_missing_punch_is_kept_as_a_request_or_incident_and_not_as_a_notification()
    {
        // BLK-F1-021 part 21g-1 (06 §8: R-LAB with dissociation): the handlers of 90 days of the notifications never reach it; its own is of
        // BLK-F1-033 part 33i-1d-2a, in Requests.
        PersonalDataInventory.Entries.Where(static entry => entry.Store.Name == "notif.MissingPunchEscalationNotice").Select(static entry => entry.ToString())
            .ShouldBe(["Requests Sql:notif.MissingPunchEscalationNotice Handled"]);
        PersonalDataInventory.Of(DataCategory.Notifications).Select(static entry => entry.Store.Name)
            .ShouldBe(["notif.Notification", "notif.NotificationDelivery"], ignoreOrder: true);
        PersonalDataInventory.WithoutHandler(DataCategory.Requests).ShouldNotContain(static entry => entry.Store.Name == "notif.MissingPunchEscalationNotice");
    }

    [Fact]
    public void D56_the_stores_without_handler_of_a_category_are_the_existing_ones_still_pending_never_the_future_ones()
    {
        // What PREGUNTA ABIERTA 25 would wire into the pipeline (a category with stores that hold data and no handler); the pipeline does not use it yet.
        PersonalDataInventory.WithoutHandler(DataCategory.Network)
            .ShouldBeEmpty("the network of the audit log has its handler (part 33i-1e-2a), and that of the punches and the rejected submissions theirs (part 33g-1e)");
        PersonalDataInventory.WithoutHandler(DataCategory.Location).ShouldBeEmpty("the location of the punches has its handler (part 33g-1e)");
        PersonalDataInventory.WithoutHandler(DataCategory.Audit).Select(entry => entry.Store.Name).ShouldNotContain(static name => name.StartsWith("compl.", StringComparison.Ordinal));
        PersonalDataInventory.WithoutHandler(DataCategory.Selfie).ShouldBeEmpty("its stores do not exist yet (BLK-F1-023)");
        PersonalDataInventory.WithoutHandler(DataCategory.HealthDocuments).ShouldBeEmpty("its stores do not exist yet (BLK-F2-010)");
        PersonalDataInventory.WithoutHandler(DataCategory.TimeRecord).ShouldNotContain(entry => entry.Status == PersonalDataStoreStatus.StorePending);
    }
}
