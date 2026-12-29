using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The context of the <c>att</c> schema (06 §3.7), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: the calculated
/// workdays, the queue of their recalculation and the missing punches (BLK-F1-017 part 17b), three projections (06 §5.1) that the recalculation rebuilds
/// from the punches in force, the schedule and the values of each date (RN-223); and the weekly summary with its answers and its cases of objection
/// (BLK-F1-028 part 28b), which are not rebuilt: they are the evidence of what the worker was shown and answered; and the append-only events of the
/// transitions of its subjects with their suppressible notes (part 28f-1b-1; 06 §3.7, 03 §10); and the operations and the links of a case of objection
/// (part 28f-2a-2; ADR-IMP-014).
/// </summary>
internal sealed class AttendanceDbContext(DbContextOptions<AttendanceDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>The minutes of a workday: none is negative.</summary>
    private static readonly string[] MinuteColumns =
    [
        nameof(WorkdayRecord.ScheduledMinutes), nameof(WorkdayRecord.GrossMinutes), nameof(WorkdayRecord.ComputableBreakMinutes),
        nameof(WorkdayRecord.NonComputableBreakMinutes), nameof(WorkdayRecord.EarlyArrivalExcludedMinutes), nameof(WorkdayRecord.EffectiveMinutes),
        nameof(WorkdayRecord.ProvisionalMinutes), nameof(WorkdayRecord.DisputedMinutes), nameof(WorkdayRecord.LateMinutes),
        nameof(WorkdayRecord.EarlyDepartureMinutes), nameof(WorkdayRecord.PermissionMinutes), nameof(WorkdayRecord.AbsenceMinutes),
        nameof(WorkdayRecord.OrdinaryMinutes), nameof(WorkdayRecord.ExcessOverAgreedMinutes), nameof(WorkdayRecord.ExcessOverLegalMinutes),
        nameof(WorkdayRecord.EmergencyMinutes), nameof(WorkdayRecord.RestDayWorkMinutes), nameof(WorkdayRecord.HolidayWorkMinutes),
    ];

    /// <summary>
    /// The minutes the engine of BLK-F1-016 does not calculate yet, zero until their blocks, and those of a rest day and a holiday (RN-049), which it
    /// calculates since BLK-F2-003 part 3j: their default of zero stays, so that the model and the schema do not change (no migration).
    /// </summary>
    private static readonly string[] LaterMinuteColumns =
    [
        nameof(WorkdayRecord.LateMinutes), nameof(WorkdayRecord.EarlyDepartureMinutes), nameof(WorkdayRecord.PermissionMinutes),
        nameof(WorkdayRecord.AbsenceMinutes), nameof(WorkdayRecord.OrdinaryMinutes), nameof(WorkdayRecord.ExcessOverAgreedMinutes),
        nameof(WorkdayRecord.ExcessOverLegalMinutes), nameof(WorkdayRecord.EmergencyMinutes), nameof(WorkdayRecord.RestDayWorkMinutes),
        nameof(WorkdayRecord.HolidayWorkMinutes),
    ];

    internal DbSet<WorkdayRecord> WorkdayRecords => Set<WorkdayRecord>();

    internal DbSet<RecalcQueueEntry> RecalcQueue => Set<RecalcQueueEntry>();

    internal DbSet<MissingPunchRecord> MissingPunches => Set<MissingPunchRecord>();

    internal DbSet<TimesheetRecord> Timesheets => Set<TimesheetRecord>();

    internal DbSet<TimesheetAcknowledgementRecord> TimesheetAcknowledgements => Set<TimesheetAcknowledgementRecord>();

    internal DbSet<TimesheetObjectionCaseRecord> ObjectionCases => Set<TimesheetObjectionCaseRecord>();

    internal DbSet<AttendanceEventRecord> AttendanceEvents => Set<AttendanceEventRecord>();

    internal DbSet<AttendanceNoteRecord> AttendanceNotes => Set<AttendanceNoteRecord>();

    internal DbSet<TimesheetObjectionCaseOperationRecord> ObjectionCaseOperations => Set<TimesheetObjectionCaseOperationRecord>();

    internal DbSet<TimesheetObjectionCaseLinkRecord> ObjectionCaseLinks => Set<TimesheetObjectionCaseLinkRecord>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(AttendanceModule.Schema);
        ConfigureWorkdayRecord(modelBuilder);
        ConfigureRecalcQueue(modelBuilder);
        ConfigureMissingPunch(modelBuilder);
        ConfigureTimesheet(modelBuilder);
        ConfigureTimesheetAcknowledgement(modelBuilder);
        ConfigureTimesheetObjectionCase(modelBuilder);
        ConfigureAttendanceEvent(modelBuilder);
        ConfigureAttendanceNote(modelBuilder);
        ConfigureObjectionCaseOperation(modelBuilder);
        ConfigureObjectionCaseLink(modelBuilder);
    }

    // 06 ENT-WorkdayRecord: clustered by worker and date (the history of a worker and the recalculation read it so); the index is the board of the day
    // (RF-REP-001).
    private static void ConfigureWorkdayRecord(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<WorkdayRecord>(entity =>
        {
            entity.ToTable("WorkdayRecord", static table =>
            {
                table.HasCheckConstraint("CK_WorkdayRecord_Ordinal", "[Ordinal] >= 1");
                table.HasCheckConstraint("CK_WorkdayRecord_WorkMode", $"[WorkMode] IN ({Quoted(AttendanceVocabulary.WorkModes)})");
                table.HasCheckConstraint("CK_WorkdayRecord_DayKind", $"[DayKind] IN ({Quoted(AttendanceVocabulary.DayKinds)})");
                table.HasCheckConstraint("CK_WorkdayRecord_WorkdayType", $"[WorkdayType] IN ({Quoted(AttendanceVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_WorkdayRecord_ActualWorkdayType", $"[ActualWorkdayType] IN ({Quoted(AttendanceVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_WorkdayRecord_Minutes", string.Join(" AND ", MinuteColumns.Select(static column => $"[{column}] >= 0")));

                // RN-026: W_d never exceeds what was worked, and what is provisional or disputed is part of W_d (RN-030, RN-162).
                table.HasCheckConstraint("CK_WorkdayRecord_EffectiveMinutes", "[EffectiveMinutes] <= [GrossMinutes]");
                table.HasCheckConstraint("CK_WorkdayRecord_ProvisionalMinutes", "[ProvisionalMinutes] <= [EffectiveMinutes] AND [DisputedMinutes] <= [EffectiveMinutes]");

                // RN-005: an open workday has an entry and no exit after its last one; a day designated to work is a holiday (art. 75, RN-041).
                table.HasCheckConstraint("CK_WorkdayRecord_Open", "[IsOpen] = 0 OR [FirstClockInUtc] IS NOT NULL");
                table.HasCheckConstraint("CK_WorkdayRecord_DesignatedToWork", "[IsDesignatedToWork] = 0 OR [IsHoliday] = 1");
                table.HasCheckConstraint("CK_WorkdayRecord_SegmentsJson", "ISJSON([SegmentsJson]) = 1");
                table.HasCheckConstraint("CK_WorkdayRecord_CalendarSplitJson", "ISJSON([CalendarSplitJson]) = 1");
                table.HasCheckConstraint("CK_WorkdayRecord_PolicyVersionsJson", "ISJSON([PolicyVersionsJson]) = 1");
                table.HasCheckConstraint("CK_WorkdayRecord_CalculationVersion", "[CalculationVersion] >= 1");
                table.HasCheckConstraint("CK_WorkdayRecord_Revision", "[Revision] >= 1");
            });

            entity.HasKey(static record => new { record.TenantId, record.EmployeeId, record.WorkdayDate, record.Ordinal }).IsClustered();
            entity.HasIndex(static record => new { record.TenantId, record.WorkdayDate })
                .IncludeProperties(static record => new { record.EmployeeId, record.WorkSiteId, record.IsOpen, record.IsIncomplete, record.LateMinutes });

            // The open workdays by deadline (BLK-F1-017 part 17d-2): every 5 minutes MissingPunchDetectionJob reads those whose deadline passed and those
            // without one (written before the column or by the code of the previous version while both run). Only open workdays are in it, so the index
            // stays the size of the workdays in progress. No CHECK ties the deadline to IsOpen: the code of the previous version, which does not know the
            // column, still writes open workdays without it (expand, 06 §9.2).
            entity.HasIndex(static record => new { record.TenantId, record.OpenUntilUtc })
                .HasDatabaseName("IX_WorkdayRecord_OpenUntil")
                .HasFilter("[IsOpen] = 1");

            entity.Property(static record => record.ReferenceTimeZone).HasMaxLength(AttendanceVocabulary.TimeZoneMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.WorkMode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.DayKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.WorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.ActualWorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.SegmentsJson).IsRequired();
            entity.Property(static record => record.CalendarSplitJson).IsRequired();
            entity.Property(static record => record.PolicyVersionsJson).IsRequired();
            entity.Property(static record => record.RuleSetVersion).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static record => record.LastRecalcReason).HasMaxLength(AttendanceVocabulary.RecalcReasonMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            foreach (var column in LaterMinuteColumns)
            {
                entity.Property(column).HasDefaultValue(0);
            }

            entity.Property(static record => record.RowVersion).IsRowVersion();
        });

    // 06 ENT-RecalcQueue: one row per worker and date (the coalescence of 05 §11.2); the index takes the batches of a tenant by age.
    private static void ConfigureRecalcQueue(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RecalcQueueEntry>(entity =>
        {
            entity.ToTable("RecalcQueue", static table => table.HasCheckConstraint("CK_RecalcQueue_Attempts", "[Attempts] >= 0"));
            entity.HasKey(static entry => new { entry.TenantId, entry.EmployeeId, entry.WorkdayDate }).IsClustered();
            entity.HasIndex(static entry => new { entry.TenantId, entry.EnqueuedAtUtc }).IncludeProperties(static entry => new { entry.LockedUntilUtc });
            entity.Property(static entry => entry.Reason).HasMaxLength(AttendanceVocabulary.RecalcReasonMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.Attempts).HasDefaultValue((short)0);
        });

    // 06 ENT-MissingPunch: the first filtered index is the list of the ones that stand, by age (the escalation of BLK-F1-017 part 17d); the second, the
    // pages of the reconciliation of RN-025 over (EscalatedAtUtc, OccurrenceId) (D59, part 17d-3a); the third only serves the backfill of OccurrenceId.
    private static void ConfigureMissingPunch(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<MissingPunchRecord>(entity =>
        {
            entity.ToTable("MissingPunch", static table =>
            {
                table.HasCheckConstraint("CK_MissingPunch_MissingType", $"[MissingType] IN ({Quoted(AttendanceVocabulary.MissingTypes)})");
                table.HasCheckConstraint("CK_MissingPunch_Status", $"[Status] IN ({Quoted(AttendanceVocabulary.MissingPunchStatuses)})");
            });

            entity.HasKey(static missing => missing.Id);
            entity.Property(static missing => missing.Id).ValueGeneratedNever();
            entity.HasIndex(static missing => new { missing.TenantId, missing.Status, missing.DetectedAtUtc })
                .HasDatabaseName("IX_MissingPunch_Open")
                .HasFilter($"[Status] = '{AttendanceVocabulary.Open}'");
            entity.HasIndex(static missing => new { missing.TenantId, missing.EscalatedAtUtc, missing.OccurrenceId })
                .HasDatabaseName("IX_MissingPunch_Escalated")
                .HasFilter($"[Status] = '{AttendanceVocabulary.Open}' AND [EscalatedAtUtc] IS NOT NULL");

            // SUPUESTO (part 17d-3a): the backfill runs on every run of the migrator, once per tenant (row-level security exempts no one), so each run seeks
            // the rows still without an occurrence instead of reading the whole table once per tenant. Only those rows are in it: empty once the code of the
            // previous version is gone. It goes with the NOT NULL of the contract.
            entity.HasIndex(static missing => missing.TenantId)
                .HasDatabaseName("IX_MissingPunch_WithoutOccurrence")
                .HasFilter("[OccurrenceId] IS NULL");
            entity.Property(static missing => missing.MissingType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static missing => missing.Status).HasMaxLength(AttendanceVocabulary.MissingPunchStatusMaxLength).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(AttendanceVocabulary.Open);
            entity.Property(static missing => missing.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static missing => missing.RowVersion).IsRowVersion();
        });

    // 06 ENT-Timesheet (BLK-F1-028 part 28b): one version of the weekly summary, content-immutable (SUPUESTO of the note, §2): only its status, the
    // version that superseded it and the columns of the update change. The database keeps by itself what the core of part 28a says (TimesheetChecks): the
    // status, the number from 1, the content kept as the bytes hashed, the times in order and the version that superseded it. Clustered by its unique key
    // of 06, the tenant first (06 §1.4): the versions of a worker by week and number, which the issuing reads for the next one (TimesheetVersions). Its
    // answers and its case refer to it with their tenant through UQ_Timesheet_TenantId_Id. The filtered index is the one of 06 for TimesheetDeadlineJob.
    private static void ConfigureTimesheet(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimesheetRecord>(entity =>
        {
            entity.ToTable("Timesheet", static table =>
            {
                table.HasCheckConstraint("CK_Timesheet_Status", TimesheetChecks.StatusCheck);
                table.HasCheckConstraint("CK_Timesheet_Version", TimesheetChecks.VersionCheck);
                table.HasCheckConstraint("CK_Timesheet_ContentJson", TimesheetChecks.ContentCheck);
                table.HasCheckConstraint("CK_Timesheet_ChainHeadsJson", TimesheetChecks.ChainHeadsJsonCheck);
                table.HasCheckConstraint("CK_Timesheet_Times", TimesheetChecks.TimesCheck);
                table.HasCheckConstraint("CK_Timesheet_Superseded", TimesheetChecks.SupersededCheck);

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it changes the status.
                table.HasTrigger("TR_Timesheet_ContentImmutable");
            });

            entity.HasKey(static timesheet => timesheet.Id).IsClustered(false);
            entity.Property(static timesheet => timesheet.Id).ValueGeneratedNever();
            entity.HasAlternateKey(static timesheet => new { timesheet.TenantId, timesheet.Id }).HasName("UQ_Timesheet_TenantId_Id");
            entity.HasIndex(static timesheet => new { timesheet.TenantId, timesheet.EmployeeId, timesheet.WeekStart, timesheet.Version })
                .HasDatabaseName("UQ_Timesheet_TenantId_EmployeeId_WeekStart_Version")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static timesheet => new { timesheet.TenantId, timesheet.ResponseDueAtUtc })
                .HasDatabaseName("IX_Timesheet_TenantId_ResponseDueAtUtc")
                .IncludeProperties(static timesheet => timesheet.EmployeeId)
                .HasFilter($"[Status] = '{TimesheetStatus.Pending}'");

            entity.Property(static timesheet => timesheet.ContentJson).IsRequired();
            entity.Property(static timesheet => timesheet.ContentSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static timesheet => timesheet.ChainHeadsJson).IsRequired();
            entity.Property(static timesheet => timesheet.Status).HasMaxLength(AttendanceVocabulary.TimesheetStatusMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static timesheet => timesheet.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static timesheet => timesheet.RowVersion).IsRowVersion();
        });

    // 06 ENT-TimesheetAcknowledgement (part 28b): append-only (06 §5.1), with the block [E]. One answer per version (RN-188: the worker answers a version
    // once, and the system expires only a version still pending), so its clustered key is unique by version, the tenant first, and serves its foreign key to
    // the version, which carries the tenant. The database keeps that the system only writes NoResponse (D14) and that only an objection has dates.
    private static void ConfigureTimesheetAcknowledgement(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimesheetAcknowledgementRecord>(entity =>
        {
            entity.ToTable("TimesheetAcknowledgement", static table =>
            {
                table.HasCheckConstraint("CK_TimesheetAcknowledgement_Response", TimesheetChecks.ResponseCheck);
                table.HasCheckConstraint("CK_TimesheetAcknowledgement_ActorKind", TimesheetChecks.ActorKindCheck);
                table.HasCheckConstraint("CK_TimesheetAcknowledgement_Actor", TimesheetChecks.ActorCheck);
                table.HasCheckConstraint("CK_TimesheetAcknowledgement_Objection", TimesheetChecks.ObjectionCheck);
                table.HasCheckConstraint("CK_TimesheetAcknowledgement_ObjectedDatesJson", TimesheetChecks.AnswerObjectedDatesJsonCheck);
                table.HasCheckConstraint("CK_TimesheetAcknowledgement_LedgerSeq", TimesheetChecks.LedgerSeqCheck);

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_TimesheetAcknowledgement_AppendOnly");
            });

            entity.HasKey(static answer => answer.Id).IsClustered(false);
            entity.Property(static answer => answer.Id).ValueGeneratedNever();
            entity.HasIndex(static answer => new { answer.TenantId, answer.TimesheetId })
                .HasDatabaseName("UQ_TimesheetAcknowledgement_TenantId_TimesheetId")
                .IsUnique()
                .IsClustered();
            entity.HasOne<TimesheetRecord>()
                .WithMany()
                .HasForeignKey(static answer => new { answer.TenantId, answer.TimesheetId })
                .HasPrincipalKey(static timesheet => new { timesheet.TenantId, timesheet.Id })
                .HasConstraintName("FK_TimesheetAcknowledgement_Timesheet")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static answer => answer.Response).HasMaxLength(AttendanceVocabulary.TimesheetStatusMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static answer => answer.ContentSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static answer => answer.IpCommitment).HasMaxLength(32).IsFixedLength();
            entity.Property(static answer => answer.ActorKind).HasMaxLength(AttendanceVocabulary.ActorKindMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-TimesheetObjectionCase (part 28b): the one case of an objection (D29), content-immutable (SUPUESTO of the note, §2): it never gains dates after
    // it opens, so only its status, who took it, how it closed and the columns of the update change. One case per version objected (06: Timesheet ||--o|
    // TimesheetObjectionCase), so its clustered key is unique by version, the tenant first, and serves its foreign key, which carries the tenant. The database
    // keeps the life of TimesheetObjectionCases: nobody until HR takes it, and a resolution with its time and its code.
    private static void ConfigureTimesheetObjectionCase(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimesheetObjectionCaseRecord>(entity =>
        {
            entity.ToTable("TimesheetObjectionCase", static table =>
            {
                table.HasCheckConstraint("CK_TimesheetObjectionCase_Status", TimesheetChecks.CaseStatusCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCase_ResolutionCode", TimesheetChecks.ResolutionCodeCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCase_Resolution", TimesheetChecks.ResolutionCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCase_Assigned", TimesheetChecks.AssignedCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCase_ObjectedDatesJson", TimesheetChecks.CaseObjectedDatesJsonCheck);

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it changes the status.
                table.HasTrigger("TR_TimesheetObjectionCase_ContentImmutable");
            });

            entity.HasKey(static objectionCase => objectionCase.Id).IsClustered(false);
            entity.Property(static objectionCase => objectionCase.Id).ValueGeneratedNever();

            // The target of the foreign keys of its operations and links (part 28f-2a-2): a row names a case of its own tenant and worker.
            entity.HasAlternateKey(static objectionCase => new { objectionCase.TenantId, objectionCase.EmployeeId, objectionCase.Id })
                .HasName(CaseWorkerKey);
            entity.HasIndex(static objectionCase => new { objectionCase.TenantId, objectionCase.TimesheetId })
                .HasDatabaseName("UQ_TimesheetObjectionCase_TenantId_TimesheetId")
                .IsUnique()
                .IsClustered();
            entity.HasOne<TimesheetRecord>()
                .WithMany()
                .HasForeignKey(static objectionCase => new { objectionCase.TenantId, objectionCase.TimesheetId })
                .HasPrincipalKey(static timesheet => new { timesheet.TenantId, timesheet.Id })
                .HasConstraintName("FK_TimesheetObjectionCase_Timesheet")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static objectionCase => objectionCase.ObjectedDatesJson).IsRequired();
            entity.Property(static objectionCase => objectionCase.Status).HasMaxLength(AttendanceVocabulary.TimesheetStatusMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static objectionCase => objectionCase.ResolutionCode).HasMaxLength(AttendanceVocabulary.TimesheetResolutionCodeMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static objectionCase => objectionCase.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static objectionCase => objectionCase.RowVersion).IsRowVersion();
        });

    // 06 ENT-AttendanceEvent (part 28f-1b-1; 03 §10, PA-028-40): append-only (06 §5.1), one row per transition of a subject of att, with the block [E]. The
    // database keeps the transitions of a case of objection written from 28a (AttendanceEventChecks.CaseRows), that only a person of HR makes them, in its
    // own name, and that the close as NoChangeNeeded carries its explanation (PA-028-15). Clustered by its subject and its time: the history of a case.
    // SUPUESTO (note, §9): no foreign key, neither to the subject (06 gives SubjectType and SubjectId: several tables) nor to the note (a suppressible row,
    // as RequestEvent.NoteId); the writer checks both, and row-level security keeps each row in its tenant.
    private static void ConfigureAttendanceEvent(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AttendanceEventRecord>(entity =>
        {
            entity.ToTable("AttendanceEvent", static table =>
            {
                table.HasCheckConstraint("CK_AttendanceEvent_SubjectType", AttendanceEventChecks.SubjectTypeCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_EventType", AttendanceEventChecks.EventTypeCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_FromStatus", AttendanceEventChecks.FromStatusCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_ToStatus", AttendanceEventChecks.ToStatusCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_Transition", AttendanceEventChecks.TransitionCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_ActorKind", AttendanceEventChecks.ActorKindCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_Actor", AttendanceEventChecks.ActorCheck);
                table.HasCheckConstraint("CK_AttendanceEvent_Note", AttendanceEventChecks.NoteCheck);

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_AttendanceEvent_AppendOnly");
            });

            entity.HasKey(static attendanceEvent => attendanceEvent.Id).IsClustered(false);
            entity.Property(static attendanceEvent => attendanceEvent.Id).ValueGeneratedNever();
            entity.HasIndex(static row => new { row.TenantId, row.SubjectType, row.SubjectId, row.RecordedAtUtc, row.Id })
                .HasDatabaseName("CIX_AttendanceEvent")
                .IsUnique()
                .IsClustered();

            entity.Property(static attendanceEvent => attendanceEvent.SubjectType).HasMaxLength(AttendanceVocabulary.AttendanceEventCodeMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static attendanceEvent => attendanceEvent.EventType).HasMaxLength(AttendanceVocabulary.AttendanceEventCodeMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static attendanceEvent => attendanceEvent.FromStatus).HasMaxLength(AttendanceVocabulary.AttendanceEventStatusMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static attendanceEvent => attendanceEvent.ToStatus).HasMaxLength(AttendanceVocabulary.AttendanceEventStatusMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static attendanceEvent => attendanceEvent.ActorKind).HasMaxLength(AttendanceVocabulary.ActorKindMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
        });

    // 06 ENT-AttendanceNote, as 06 ENT-PunchNote and req.RequestNote (part 28f-1b-1; PA-028-15, PA-028-19): the free text, apart from its event. A note keeps
    // its text and its salt together until the retention suppresses both (then it says when), and its commitment always.
    private static void ConfigureAttendanceNote(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AttendanceNoteRecord>(entity =>
        {
            entity.ToTable("AttendanceNote", static table =>
            {
                table.HasCheckConstraint("CK_AttendanceNote_Kind", AttendanceEventChecks.NoteKindCheck);
                table.HasCheckConstraint("CK_AttendanceNote_Suppression", AttendanceEventChecks.NoteSuppressionCheck);
                table.HasCheckConstraint("CK_AttendanceNote_Text", AttendanceEventChecks.NoteTextCheck);
            });

            entity.HasKey(static note => note.Id).IsClustered(false);
            entity.HasIndex(static note => new { note.TenantId, note.SubjectId, note.CreatedAtUtc, note.Id })
                .HasDatabaseName("CIX_AttendanceNote")
                .IsUnique()
                .IsClustered();

            entity.Property(static note => note.Id).ValueGeneratedNever();
            entity.Property(static note => note.Kind).HasMaxLength(AttendanceVocabulary.AttendanceNoteKindMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static note => note.Text).HasMaxLength(AttendanceVocabulary.AttendanceNoteMaxLength);
            entity.Property(static note => note.Salt).HasMaxLength(32).IsFixedLength();
            entity.Property(static note => note.Commitment).HasMaxLength(32).IsFixedLength();
        });

    // 06 ENT-TimesheetObjectionCaseOperation (part 28f-2a-2; ADR-IMP-014 step 6): content-immutable (06 §5.1), one operation per case and key of
    // idempotency, clustered by it (a retry finds it). The two filtered indexes of 06 serve the close of the case and the reconciliation (Pending or
    // Uncertain) and the close of the later cases (Confirmed without propagation): a filtered index of SQL Server does not admit OR. Its case is of the same
    // tenant and worker, and its links name it with its case.
    private static void ConfigureObjectionCaseOperation(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimesheetObjectionCaseOperationRecord>(entity =>
        {
            entity.ToTable("TimesheetObjectionCaseOperation", static table =>
            {
                table.HasCheckConstraint("CK_TimesheetObjectionCaseOperation_Status", ObjectionCaseOperationChecks.StatusCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseOperation_Correction", ObjectionCaseOperationChecks.CorrectionCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseOperation_OutcomeCode", ObjectionCaseOperationChecks.OutcomeCodeCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseOperation_Propagated", ObjectionCaseOperationChecks.PropagatedCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseOperation_RequestJson", ObjectionCaseOperationChecks.RequestJsonCheck);

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it settles the operation.
                table.HasTrigger("TR_TimesheetObjectionCaseOperation_ContentImmutable");
            });

            entity.HasKey(static operation => operation.Id).IsClustered(false);
            entity.Property(static operation => operation.Id).ValueGeneratedNever();
            entity.HasAlternateKey(static operation => new { operation.TenantId, operation.CaseId, operation.Id })
                .HasName("UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_Id");
            entity.HasIndex(static operation => new { operation.TenantId, operation.CaseId, operation.IdempotencyKeySha256 })
                .HasDatabaseName("UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_IdempotencyKeySha256")
                .IsUnique()
                .IsClustered();
            // The target of FK_TimesheetObjectionCaseLink_Operation (review 8200156070): an Origin names a Confirmed operation of its case with its very
            // correction and workday. Unique by its id already; without the filter EF adds to a unique index on nullable columns, because a foreign key cannot
            // reference a filtered index.
            entity.HasIndex(static operation => new { operation.TenantId, operation.CaseId, operation.Id, operation.CorrectionId, operation.WorkdayDate })
                .HasDatabaseName(OperationOriginKey)
                .IsUnique()
                .HasFilter(null);
            entity.HasIndex(static operation => new { operation.TenantId, operation.CaseId }, "IX_TimesheetObjectionCaseOperation_Unsettled")
                .HasFilter(ObjectionCaseOperationChecks.UnsettledFilter);
            entity.HasIndex(static operation => new { operation.TenantId, operation.CaseId }, "IX_TimesheetObjectionCaseOperation_Unpropagated")
                .HasFilter(ObjectionCaseOperationChecks.UnpropagatedFilter);
            entity.HasOne<TimesheetObjectionCaseRecord>()
                .WithMany()
                .HasForeignKey(static operation => new { operation.TenantId, operation.EmployeeId, operation.CaseId })
                .HasPrincipalKey(static objectionCase => new { objectionCase.TenantId, objectionCase.EmployeeId, objectionCase.Id })
                .HasConstraintName("FK_TimesheetObjectionCaseOperation_Case")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static operation => operation.IdempotencyKeySha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static operation => operation.RequestSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static operation => operation.RequestJson).IsRequired();
            entity.Property(static operation => operation.Status).HasMaxLength(AttendanceVocabulary.OperationStatusMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static operation => operation.OutcomeCode).HasMaxLength(AttendanceVocabulary.OperationOutcomeCodeMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static operation => operation.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static operation => operation.RowVersion).IsRowVersion();
        });

    // 06 ENT-TimesheetObjectionCaseLink (part 28f-2a-2; ADR-IMP-014 point 7): append-only (06 §5.1), with the block [E], clustered by its case and its time.
    // The database keeps the shape of each kind, one link or review per case and correction, one per case and earlier case, and one originating case per
    // correction (the three filtered unique indexes of 06). SUPUESTO (note, §18): the case, the earlier case and the source case are of the same tenant and
    // worker, and the operation of an Origin is a Confirmed one of the same case with the same correction and workday (review 8200156070), by composite
    // foreign keys (SQL Server does not check one with a null column); the correction is of another schema, so it has none (05 §13.1).
    private static void ConfigureObjectionCaseLink(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimesheetObjectionCaseLinkRecord>(entity =>
        {
            entity.ToTable("TimesheetObjectionCaseLink", static table =>
            {
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_LinkKind", ObjectionCaseOperationChecks.LinkKindCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_Role", ObjectionCaseOperationChecks.RoleCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_Provenance", ObjectionCaseOperationChecks.ProvenanceCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_ReviewReasonCode", ObjectionCaseOperationChecks.ReviewReasonCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_Shape", ObjectionCaseOperationChecks.LinkShapeCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_PriorCase", ObjectionCaseOperationChecks.PriorCaseCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_SourceCase", ObjectionCaseOperationChecks.SourceCaseCheck);
                table.HasCheckConstraint("CK_TimesheetObjectionCaseLink_Actor", ObjectionCaseOperationChecks.LinkActorCheck);

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_TimesheetObjectionCaseLink_AppendOnly");
            });

            entity.HasKey(static link => link.Id).IsClustered(false);
            entity.Property(static link => link.Id).ValueGeneratedNever();
            entity.HasIndex(static link => new { link.TenantId, link.CaseId, link.RecordedAtUtc, link.Id })
                .HasDatabaseName("CIX_TimesheetObjectionCaseLink")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static link => new { link.TenantId, link.CaseId, link.CorrectionId })
                .HasDatabaseName("UQ_TimesheetObjectionCaseLink_TenantId_CaseId_CorrectionId")
                .IsUnique()
                .HasFilter("[CorrectionId] IS NOT NULL");
            entity.HasIndex(static link => new { link.TenantId, link.CaseId, link.PriorCaseId })
                .HasDatabaseName("UQ_TimesheetObjectionCaseLink_TenantId_CaseId_PriorCaseId")
                .IsUnique()
                .HasFilter("[PriorCaseId] IS NOT NULL");
            entity.HasIndex(static link => new { link.TenantId, link.CorrectionId })
                .HasDatabaseName("UQ_TimesheetObjectionCaseLink_Origin")
                .IsUnique()
                .HasFilter(ObjectionCaseOperationChecks.OriginFilter);

            entity.HasOne<TimesheetObjectionCaseRecord>()
                .WithMany()
                .HasForeignKey(static link => new { link.TenantId, link.EmployeeId, link.CaseId })
                .HasPrincipalKey(static objectionCase => new { objectionCase.TenantId, objectionCase.EmployeeId, objectionCase.Id })
                .HasConstraintName("FK_TimesheetObjectionCaseLink_Case")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<TimesheetObjectionCaseRecord>()
                .WithMany()
                .HasForeignKey(static link => new { link.TenantId, link.EmployeeId, link.PriorCaseId })
                .HasPrincipalKey(static objectionCase => new { objectionCase.TenantId, objectionCase.EmployeeId, objectionCase.Id })
                .HasConstraintName("FK_TimesheetObjectionCaseLink_PriorCase")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<TimesheetObjectionCaseRecord>()
                .WithMany()
                .HasForeignKey(static link => new { link.TenantId, link.EmployeeId, link.SourceCaseId })
                .HasPrincipalKey(static objectionCase => new { objectionCase.TenantId, objectionCase.EmployeeId, objectionCase.Id })
                .HasConstraintName("FK_TimesheetObjectionCaseLink_SourceCase")
                .OnDelete(DeleteBehavior.NoAction);

            // FK_TimesheetObjectionCaseLink_Operation is composite, (TenantId, CaseId, OperationId, CorrectionId, WorkdayDate) to the five columns of
            // OperationOriginKey, and its migration writes it (review 8200156070, as FK_PunchCorrectionOperationOutcome_Correction of #590): EF makes every
            // column of a principal key required, and CorrectionId of an operation is null until it is confirmed. With
            // CK_TimesheetObjectionCaseOperation_Correction, an Origin can only name a Confirmed operation of its case with its correction and workday; SQL
            // Server does not check a foreign key with a null column, so the other kinds (no operation) are free.

            entity.Property(static link => link.LinkKind).HasMaxLength(AttendanceVocabulary.LinkCodeMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static link => link.Role).HasMaxLength(AttendanceVocabulary.LinkCodeMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static link => link.Provenance).HasMaxLength(AttendanceVocabulary.LinkProvenanceMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static link => link.ReviewReasonCode).HasMaxLength(AttendanceVocabulary.LinkReviewReasonMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static link => link.ActorKind).HasMaxLength(AttendanceVocabulary.ActorKindMaxLength).IsUnicode(false)
                .UseCollation(BinaryCollation);
        });

    /// <summary>The unique index of <c>att.TimesheetObjectionCaseOperation</c> that the composite foreign key of an <c>Origin</c> link references.</summary>
    internal const string OperationOriginKey = "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_Id_CorrectionId_WorkdayDate";

    /// <summary>The alternate key of <c>att.TimesheetObjectionCase</c> that the foreign keys of its operations and links reference.</summary>
    internal const string CaseWorkerKey = "UQ_TimesheetObjectionCase_TenantId_EmployeeId_Id";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
