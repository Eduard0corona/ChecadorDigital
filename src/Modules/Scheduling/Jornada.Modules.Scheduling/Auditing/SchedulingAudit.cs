using System.Globalization;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Auditing;
using Jornada.Modules.Scheduling.Persistence;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Jornada.Modules.Scheduling.Auditing;

/// <summary>
/// The audited actions of <c>sched</c> (06 ENT-AuditEntry, RF-ADM-017, 05 §5.2): the name of each action and of each kind of entity, and the columns of
/// each row that reach the audit log. A command records its entry as its last step, after it saves, in its own transaction (ADR-IMP-004). Nothing of a
/// template, a calendar of holidays, an assignment of schedule, a work mode or a hybrid calendar is personal: they name their worker, team, work site or
/// employer by id only, and the reference of an agreement of remote work is not personal data in 06.
/// </summary>
internal static class SchedulingAudit
{
    /// <summary>The kinds of entity (<c>EntityType</c>): the name of the row.</summary>
    public static class Entities
    {
        /// <summary>A template: its versions are rows of its history (<c>version.{n}</c>), as the relations of a worker are of the worker.</summary>
        public const string WorkSchedule = nameof(Persistence.WorkSchedule);

        /// <summary>A calendar of holidays: its days are rows of it (<c>entry.{yyyyMMdd}</c>).</summary>
        public const string HolidayCalendar = nameof(Persistence.HolidayCalendar);

        /// <summary>An assignment of schedule (RF-TUR-010).</summary>
        public const string ScheduleAssignment = nameof(Persistence.ScheduleAssignment);

        /// <summary>A base work mode of a worker (RF-MOD-001); the mode it closed is a row of it (<c>previous.{yyyyMMdd}</c>).</summary>
        public const string WorkModeAssignment = nameof(Persistence.WorkModeAssignment);

        /// <summary>A hybrid calendar of a worker or a team (RF-MOD-002).</summary>
        public const string HybridPattern = nameof(Persistence.HybridPattern);
    }

    /// <summary>The actions (<c>Action</c>): the entity and what happened to it, in the past.</summary>
    public static class Actions
    {
        /// <summary>A template with its first version.</summary>
        public const string WorkScheduleCreated = nameof(WorkScheduleCreated);

        /// <summary>A new version of a template, which closes the one before (RF-TUR-001 CA2).</summary>
        public const string WorkScheduleVersionAdded = nameof(WorkScheduleVersionAdded);

        /// <summary>A calendar of holidays with its days (RF-TUR-009).</summary>
        public const string HolidayCalendarCreated = nameof(HolidayCalendarCreated);

        /// <summary>The name, the scope, the state of the elections or the status of a calendar.</summary>
        public const string HolidayCalendarUpdated = nameof(HolidayCalendarUpdated);

        /// <summary>The days of a calendar: the ones added, changed and removed.</summary>
        public const string HolidayCalendarEntriesReplaced = nameof(HolidayCalendarEntriesReplaced);

        /// <summary>A template assigned to a level of the organization from a date.</summary>
        public const string ScheduleAssignmentCreated = nameof(ScheduleAssignmentCreated);

        /// <summary>The end of an assignment, set or brought forward.</summary>
        public const string ScheduleAssignmentEnded = nameof(ScheduleAssignmentEnded);

        /// <summary>A base work mode of a worker from a date, which closes the one before (RF-MOD-001 CA2).</summary>
        public const string WorkModeAssigned = nameof(WorkModeAssigned);

        /// <summary>A hybrid calendar.</summary>
        public const string HybridPatternCreated = nameof(HybridPatternCreated);

        /// <summary>The pattern or the period of a hybrid calendar.</summary>
        public const string HybridPatternUpdated = nameof(HybridPatternUpdated);
    }

    /// <summary>The columns every audited row of <c>sched</c> keeps out of the audit log: the key, the tenant, the stamps and the version (06 §1.4 <c>[C]</c>).</summary>
    private static readonly string[] Common =
    [
        "Id", "TenantId", "CreatedAtUtc", "CreatedByUserId", "UpdatedAtUtc", "UpdatedByUserId", "RowVersion",
    ];

    /// <summary>A template (06 ENT-WorkSchedule).</summary>
    public static AuditedFields<WorkSchedule> WorkSchedule { get; } = new AuditedFields<WorkSchedule>()
        .Plain(nameof(Persistence.WorkSchedule.Code))
        .Plain(nameof(Persistence.WorkSchedule.Name))
        .Plain(nameof(Persistence.WorkSchedule.Kind))
        .Plain(nameof(Persistence.WorkSchedule.Status))
        .Unaudited(Common);

    /// <summary>
    /// A version (06 ENT-WorkScheduleVersion), with its definition as an object and what was computed from it; the template it belongs to is the entity of
    /// the entry.
    /// </summary>
    public static AuditedFields<WorkScheduleVersion> WorkScheduleVersion { get; } = new AuditedFields<WorkScheduleVersion>()
        .Plain(nameof(Persistence.WorkScheduleVersion.VersionNumber))
        .Plain(nameof(Persistence.WorkScheduleVersion.ValidFrom))
        .Plain(nameof(Persistence.WorkScheduleVersion.ValidTo))
        .Plain(nameof(Persistence.WorkScheduleVersion.DefinitionJson), json: true)
        .Plain(nameof(Persistence.WorkScheduleVersion.ScheduledWorkdayType))
        .Plain(nameof(Persistence.WorkScheduleVersion.WeeklyScheduledMinutes))
        .Plain(nameof(Persistence.WorkScheduleVersion.ValidationResultJson), json: true)
        .Plain(nameof(Persistence.WorkScheduleVersion.AcceptedWarningsByUserId))
        .Unaudited("Id", "TenantId", nameof(Persistence.WorkScheduleVersion.WorkScheduleId));

    /// <summary>A calendar of holidays (06 ENT-HolidayCalendar).</summary>
    public static AuditedFields<HolidayCalendar> HolidayCalendar { get; } = new AuditedFields<HolidayCalendar>()
        .Plain(nameof(Persistence.HolidayCalendar.Name))
        .Plain(nameof(Persistence.HolidayCalendar.ScopeType))
        .Plain(nameof(Persistence.HolidayCalendar.ScopeId))
        .Plain(nameof(Persistence.HolidayCalendar.IncludeStateElectionsFor))
        .Plain(nameof(Persistence.HolidayCalendar.Status))
        .Unaudited(Common);

    /// <summary>A day of a calendar; its date names the field and the calendar is the entity of the entry.</summary>
    public static AuditedFields<HolidayCalendarEntry> HolidayCalendarEntry { get; } = new AuditedFields<HolidayCalendarEntry>()
        .Plain(nameof(Persistence.HolidayCalendarEntry.HolidayDate))
        .Plain(nameof(Persistence.HolidayCalendarEntry.Kind))
        .Plain(nameof(Persistence.HolidayCalendarEntry.Name))
        .Plain(nameof(Persistence.HolidayCalendarEntry.LegalBasis))
        .Unaudited("Id", "TenantId", nameof(Persistence.HolidayCalendarEntry.HolidayCalendarId));

    /// <summary>An assignment of schedule (06 ENT-ScheduleAssignment): its level and target, what it assigns and its period.</summary>
    public static AuditedFields<ScheduleAssignment> ScheduleAssignment { get; } = new AuditedFields<ScheduleAssignment>()
        .Plain(nameof(Persistence.ScheduleAssignment.TargetType))
        .Plain(nameof(Persistence.ScheduleAssignment.TargetId))
        .Plain(nameof(Persistence.ScheduleAssignment.WorkScheduleId))
        .Plain(nameof(Persistence.ScheduleAssignment.ShiftRotationId))
        .Plain(nameof(Persistence.ScheduleAssignment.CrewCode))
        .Plain(nameof(Persistence.ScheduleAssignment.WorkWeekDistributionId))
        .Plain(nameof(Persistence.ScheduleAssignment.ValidFrom))
        .Plain(nameof(Persistence.ScheduleAssignment.ValidTo))
        .Unaudited(Common);

    /// <summary>A base work mode (06 ENT-WorkModeAssignment): its worker, the mode, its calendar and agreement, and its period.</summary>
    public static AuditedFields<WorkModeAssignment> WorkModeAssignment { get; } = new AuditedFields<WorkModeAssignment>()
        .Plain(nameof(Persistence.WorkModeAssignment.EmployeeId))
        .Plain(nameof(Persistence.WorkModeAssignment.WorkMode))
        .Plain(nameof(Persistence.WorkModeAssignment.HybridPatternId))
        .Plain(nameof(Persistence.WorkModeAssignment.TeleworkAgreementRef))
        .Plain(nameof(Persistence.WorkModeAssignment.ValidFrom))
        .Plain(nameof(Persistence.WorkModeAssignment.ValidTo))
        .Unaudited(Common);

    /// <summary>A hybrid calendar (06 ENT-HybridPattern), with its pattern as an object.</summary>
    public static AuditedFields<HybridPattern> HybridPattern { get; } = new AuditedFields<HybridPattern>()
        .Plain(nameof(Persistence.HybridPattern.OwnerType))
        .Plain(nameof(Persistence.HybridPattern.OwnerId))
        .Plain(nameof(Persistence.HybridPattern.WeekPatternJson), json: true)
        .Plain(nameof(Persistence.HybridPattern.ValidFrom))
        .Plain(nameof(Persistence.HybridPattern.ValidTo))
        .Unaudited(Common);

    /// <summary>
    /// What the command did to a day of a calendar, as the field <c>entry.{yyyyMMdd}</c> of the entry of the calendar: the basic form of ISO 8601, because
    /// the name of a field of the audit log takes letters, digits, <c>_</c> and <c>.</c> only.
    /// </summary>
    public static List<AuditChange> Entry(EntityEntry<HolidayCalendarEntry> entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return HolidayCalendarEntry.Row(entry, "entry." + entry.Entity.HolidayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
    }

    /// <summary>What the command did to a version, as the field <c>version.{n}</c> of the entry of its template.</summary>
    public static List<AuditChange> Version(EntityEntry<WorkScheduleVersion> entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return WorkScheduleVersion.Row(entry, "version." + entry.Entity.VersionNumber.ToString(CultureInfo.InvariantCulture));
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
}
