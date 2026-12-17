using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The context of the <c>att</c> schema (06 §3.7), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the calculated
/// workdays, the queue of their recalculation and the missing punches (BLK-F1-017 part 17b). The three are projections (06 §5.1): the recalculation
/// rebuilds them from the punches in force, the schedule and the values of each date (RN-223).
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

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(AttendanceModule.Schema);
        ConfigureWorkdayRecord(modelBuilder);
        ConfigureRecalcQueue(modelBuilder);
        ConfigureMissingPunch(modelBuilder);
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

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
