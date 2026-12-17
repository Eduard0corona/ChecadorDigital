using System.Globalization;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Scheduling.Assignments;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Holidays;
using Jornada.Modules.Scheduling.Rotations;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.Modules.Scheduling.WorkModes;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// The context of the <c>sched</c> schema (06 §3.5), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the schedule
/// templates and their versions (BLK-F1-004 part 4b), the calendars of holidays (part 4c), the assignments of schedule (part 4d-1), the work modes with
/// their hybrid calendars (part 4e-1), and the rotations with their crews, the overrides by date and the agreements of weekly distribution (BLK-F2-003
/// part 3d, schema only).
/// </summary>
internal sealed class SchedulingDbContext(DbContextOptions<SchedulingDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    internal DbSet<WorkSchedule> WorkSchedules => Set<WorkSchedule>();

    internal DbSet<WorkScheduleVersion> WorkScheduleVersions => Set<WorkScheduleVersion>();

    internal DbSet<HolidayCalendar> HolidayCalendars => Set<HolidayCalendar>();

    internal DbSet<HolidayCalendarEntry> HolidayCalendarEntries => Set<HolidayCalendarEntry>();

    internal DbSet<ScheduleAssignment> ScheduleAssignments => Set<ScheduleAssignment>();

    internal DbSet<WorkModeAssignment> WorkModeAssignments => Set<WorkModeAssignment>();

    internal DbSet<HybridPattern> HybridPatterns => Set<HybridPattern>();

    internal DbSet<ShiftRotation> ShiftRotations => Set<ShiftRotation>();

    internal DbSet<ShiftRotationCrew> ShiftRotationCrews => Set<ShiftRotationCrew>();

    internal DbSet<ShiftOverride> ShiftOverrides => Set<ShiftOverride>();

    internal DbSet<WorkWeekDistribution> WorkWeekDistributions => Set<WorkWeekDistribution>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(SchedulingModule.Schema);

        modelBuilder.Entity<WorkSchedule>(entity =>
        {
            entity.ToTable("WorkSchedule", static table =>
            {
                table.HasCheckConstraint("CK_WorkSchedule_Kind", $"[Kind] IN ({Quoted(ScheduleVocabulary.Kinds)})");
                table.HasCheckConstraint("CK_WorkSchedule_Status", $"[Status] IN ({Quoted(ScheduleVocabulary.Statuses)})");
            });
            entity.HasKey(static schedule => schedule.Id);

            // Binary collation: the codes are compared exactly, as the code does.
            entity.Property(static schedule => schedule.Code).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static schedule => schedule.Name).HasMaxLength(200);
            entity.Property(static schedule => schedule.Kind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static schedule => schedule.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(ScheduleVocabulary.Active);
            entity.Property(static schedule => schedule.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static schedule => schedule.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static schedule => schedule.RowVersion).IsRowVersion();
            entity.HasIndex(static schedule => new { schedule.TenantId, schedule.Code }).IsUnique().HasDatabaseName("UQ_WorkSchedule_TenantId_Code");
            entity.HasIndex(static schedule => new { schedule.TenantId, schedule.Name, schedule.Id });
        });

        modelBuilder.Entity<WorkScheduleVersion>(entity =>
        {
            entity.ToTable("WorkScheduleVersion", static table =>
            {
                table.HasCheckConstraint("CK_WorkScheduleVersion_VersionNumber", "[VersionNumber] >= 1");
                table.HasCheckConstraint("CK_WorkScheduleVersion_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                table.HasCheckConstraint("CK_WorkScheduleVersion_DefinitionJson", "ISJSON([DefinitionJson]) = 1");
                table.HasCheckConstraint("CK_WorkScheduleVersion_ScheduledWorkdayType", $"[ScheduledWorkdayType] IN ({Quoted(ScheduleVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_WorkScheduleVersion_WeeklyScheduledMinutes", "[WeeklyScheduledMinutes] BETWEEN 0 AND 10080");
                table.HasCheckConstraint("CK_WorkScheduleVersion_ValidationResultJson", "[ValidationResultJson] IS NULL OR ISJSON([ValidationResultJson]) = 1");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_WorkScheduleVersion_ContentImmutable");
            });
            entity.HasKey(static version => version.Id);
            entity.Property(static version => version.DefinitionJson).IsRequired();
            entity.Property(static version => version.ScheduledWorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.HasOne<WorkSchedule>().WithMany().HasForeignKey(static version => version.WorkScheduleId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_WorkScheduleVersion_WorkSchedule");
            entity.HasIndex(static version => new { version.TenantId, version.WorkScheduleId, version.VersionNumber }).IsUnique()
                .HasDatabaseName("UQ_WorkScheduleVersion_TenantId_WorkScheduleId_VersionNumber");

            // RN-040 reads the version in force on a date: by template and first day.
            entity.HasIndex(static version => new { version.TenantId, version.WorkScheduleId, version.ValidFrom })
                .IncludeProperties(static version => new { version.ValidTo });
        });

        ConfigureHolidays(modelBuilder);
        ConfigureRotations(modelBuilder);
        ConfigureDistributions(modelBuilder);
        ConfigureAssignments(modelBuilder);
        ConfigureWorkModes(modelBuilder);
        ConfigureOverrides(modelBuilder);
    }

    private static void ConfigureHolidays(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HolidayCalendar>(entity =>
        {
            entity.ToTable("HolidayCalendar", static table =>
            {
                table.HasCheckConstraint("CK_HolidayCalendar_ScopeType", $"[ScopeType] IN ({Quoted(HolidayVocabulary.ScopeTypes)})");
                table.HasCheckConstraint(
                    "CK_HolidayCalendar_ScopeId",
                    $"([ScopeType] = '{HolidayVocabulary.TenantScope}' AND [ScopeId] IS NULL) OR ([ScopeType] <> '{HolidayVocabulary.TenantScope}' AND [ScopeId] IS NOT NULL)");
                table.HasCheckConstraint("CK_HolidayCalendar_IncludeStateElectionsFor", "[IncludeStateElectionsFor] IS NULL OR ([IncludeStateElectionsFor] LIKE '[0-3][0-9]' AND [IncludeStateElectionsFor] BETWEEN '01' AND '32')");
                table.HasCheckConstraint("CK_HolidayCalendar_Status", $"[Status] IN ({Quoted(HolidayVocabulary.Statuses)})");
            });
            entity.HasKey(static calendar => calendar.Id);
            entity.Property(static calendar => calendar.Name).HasMaxLength(200);
            entity.Property(static calendar => calendar.ScopeType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static calendar => calendar.IncludeStateElectionsFor).HasMaxLength(2).IsFixedLength().IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static calendar => calendar.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(HolidayVocabulary.Active);
            entity.Property(static calendar => calendar.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static calendar => calendar.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static calendar => calendar.RowVersion).IsRowVersion();
            entity.HasIndex(static calendar => new { calendar.TenantId, calendar.Name, calendar.Id });

            // RN-048 reads the calendars of a work site, of its employers and of the tenant.
            entity.HasIndex(static calendar => new { calendar.TenantId, calendar.ScopeType, calendar.ScopeId });
        });

        modelBuilder.Entity<HolidayCalendarEntry>(entity =>
        {
            entity.ToTable("HolidayCalendarEntry", static table =>
                table.HasCheckConstraint("CK_HolidayCalendarEntry_Kind", $"[Kind] IN ({Quoted(HolidayVocabulary.EntryKinds)})"));
            entity.HasKey(static entry => entry.Id);
            entity.Property(static entry => entry.Kind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.Name).HasMaxLength(100);
            entity.Property(static entry => entry.LegalBasis).HasMaxLength(200);
            entity.HasOne<HolidayCalendar>().WithMany().HasForeignKey(static entry => entry.HolidayCalendarId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_HolidayCalendarEntry_HolidayCalendar");
            entity.HasIndex(static entry => new { entry.TenantId, entry.HolidayCalendarId, entry.HolidayDate }).IsUnique()
                .HasDatabaseName("UQ_HolidayCalendarEntry_TenantId_HolidayCalendarId_HolidayDate");
        });
    }

    private static void ConfigureAssignments(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ScheduleAssignment>(entity =>
        {
            entity.ToTable("ScheduleAssignment", static table =>
            {
                table.HasCheckConstraint("CK_ScheduleAssignment_TargetType", $"[TargetType] IN ({Quoted(AssignmentVocabulary.TargetTypes)})");
                table.HasCheckConstraint(
                    "CK_ScheduleAssignment_TargetId",
                    $"([TargetType] = '{AssignmentVocabulary.Tenant}' AND [TargetId] IS NULL) OR ([TargetType] <> '{AssignmentVocabulary.Tenant}' AND [TargetId] IS NOT NULL)");
                table.HasCheckConstraint(
                    "CK_ScheduleAssignment_Schedule",
                    "([WorkScheduleId] IS NOT NULL AND [ShiftRotationId] IS NULL) OR ([WorkScheduleId] IS NULL AND [ShiftRotationId] IS NOT NULL)");
                table.HasCheckConstraint("CK_ScheduleAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_ScheduleAssignment_ContentImmutable");
            });
            entity.HasKey(static assignment => assignment.Id);
            entity.Property(static assignment => assignment.TargetType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.CrewCode).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static assignment => assignment.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static assignment => assignment.RowVersion).IsRowVersion();
            entity.HasOne<WorkSchedule>().WithMany().HasForeignKey(static assignment => assignment.WorkScheduleId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_ScheduleAssignment_WorkSchedule");

            // BLK-F2-003 part 3d (SUPUESTO 33 of the block): the rotation and the agreement of distribution live in this schema now, so their columns get
            // their keys (06 §1.2), as the migration that creates each table adds its own (BLK-F1-019). No assignment names either yet (4d-1 refuses them),
            // so no row breaks them. With the tenant in the key, as the crews: a foreign key is checked without row-level security, so an assignment never
            // names a rotation or a distribution of another tenant. A null id is not checked (the key of the template, of 4d-1, stays by id alone).
            entity.HasOne<ShiftRotation>()
                .WithMany()
                .HasForeignKey(static assignment => new { assignment.TenantId, assignment.ShiftRotationId })
                .HasPrincipalKey(static rotation => new { rotation.TenantId, rotation.Id })
                .HasConstraintName("FK_ScheduleAssignment_ShiftRotation")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<WorkWeekDistribution>()
                .WithMany()
                .HasForeignKey(static assignment => new { assignment.TenantId, assignment.WorkWeekDistributionId })
                .HasPrincipalKey(static distribution => new { distribution.TenantId, distribution.Id })
                .HasConstraintName("FK_ScheduleAssignment_WorkWeekDistribution")
                .OnDelete(DeleteBehavior.NoAction);

            // RN-040 reads the assignments of a level in force on a date, and a new one looks for those it would overlap.
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.TargetType, assignment.TargetId, assignment.ValidFrom })
                .IncludeProperties(static assignment => new { assignment.ValidTo });
        });

    private static void ConfigureWorkModes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HybridPattern>(entity =>
        {
            entity.ToTable("HybridPattern", static table =>
            {
                table.HasCheckConstraint("CK_HybridPattern_OwnerType", $"[OwnerType] IN ({Quoted(WorkModeVocabulary.OwnerTypes)})");
                table.HasCheckConstraint("CK_HybridPattern_WeekPatternJson", "ISJSON([WeekPatternJson]) = 1");
                table.HasCheckConstraint("CK_HybridPattern_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
            });
            entity.HasKey(static pattern => pattern.Id);
            entity.Property(static pattern => pattern.OwnerType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static pattern => pattern.WeekPatternJson).IsRequired();
            entity.Property(static pattern => pattern.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static pattern => pattern.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static pattern => pattern.RowVersion).IsRowVersion();

            // RN-140 reads the calendars of a worker and of their teams in force on a date, and a change looks for those it would overlap.
            entity.HasIndex(static pattern => new { pattern.TenantId, pattern.OwnerType, pattern.OwnerId, pattern.ValidFrom })
                .IncludeProperties(static pattern => new { pattern.ValidTo });
        });

        modelBuilder.Entity<WorkModeAssignment>(entity =>
        {
            entity.ToTable("WorkModeAssignment", static table =>
            {
                table.HasCheckConstraint("CK_WorkModeAssignment_WorkMode", $"[WorkMode] IN ({Quoted(WorkModeVocabulary.WorkModes)})");
                table.HasCheckConstraint(
                    "CK_WorkModeAssignment_HybridPatternId",
                    $"([WorkMode] = '{WorkModeVocabulary.Hybrid}' AND [HybridPatternId] IS NOT NULL) OR ([WorkMode] <> '{WorkModeVocabulary.Hybrid}' AND [HybridPatternId] IS NULL)");
                table.HasCheckConstraint("CK_WorkModeAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_WorkModeAssignment_ContentImmutable");
            });
            entity.HasKey(static assignment => assignment.Id);
            entity.Property(static assignment => assignment.WorkMode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static assignment => assignment.TeleworkAgreementRef).HasMaxLength(200);
            entity.Property(static assignment => assignment.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static assignment => assignment.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static assignment => assignment.RowVersion).IsRowVersion();
            entity.HasOne<HybridPattern>().WithMany().HasForeignKey(static assignment => assignment.HybridPatternId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_WorkModeAssignment_HybridPattern");

            // RN-140 reads the assignment of a worker in force on a date (06: IX (TenantId, EmployeeId, ValidFrom)). Unique: the assignments of a worker
            // follow one another, each from a later day than the one before (RF-MOD-001 CA2).
            entity.HasIndex(static assignment => new { assignment.TenantId, assignment.EmployeeId, assignment.ValidFrom }).IsUnique()
                .IncludeProperties(static assignment => new { assignment.ValidTo })
                .HasDatabaseName("UQ_WorkModeAssignment_TenantId_EmployeeId_ValidFrom");
        });
    }

    // 06 ENT-ShiftRotation (BLK-F2-003 part 3d). The rotation is content-immutable (SUPUESTO 9 and 28 of the block, db/security): its name and status
    // change, its cycle never. Its key with the tenant is what its crews and its assignments hang from, so neither hangs from a rotation of another tenant
    // (a foreign key is checked without row-level security; SUPUESTO 33).
    private static void ConfigureRotations(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShiftRotation>(entity =>
        {
            entity.ToTable("ShiftRotation", static table =>
            {
                // SUPUESTO 2 and 31 of the block: the range of ShiftRotationCycle (3a).
                table.HasCheckConstraint(
                    "CK_ShiftRotation_CycleLengthDays",
                    string.Create(CultureInfo.InvariantCulture, $"[CycleLengthDays] BETWEEN {ShiftRotationCycle.MinLength} AND {ShiftRotationCycle.MaxLength}"));

                // SUPUESTO 1 and 32 of the block: the canonical form of ShiftRotationJson (3a) is an array, one entry per position.
                table.HasCheckConstraint("CK_ShiftRotation_PositionsJson", "ISJSON([PositionsJson], ARRAY) = 1");
                table.HasCheckConstraint("CK_ShiftRotation_Status", $"[Status] IN ({Quoted(RotationVocabulary.Statuses)})");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_ShiftRotation_ContentImmutable");
            });
            entity.HasKey(static rotation => rotation.Id);
            entity.HasAlternateKey(static rotation => new { rotation.TenantId, rotation.Id }).HasName("UQ_ShiftRotation_TenantId_Id");
            entity.Property(static rotation => rotation.Name).HasMaxLength(200);
            entity.Property(static rotation => rotation.PositionsJson).IsRequired();
            entity.Property(static rotation => rotation.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation).HasDefaultValue(RotationVocabulary.Active);
            entity.Property(static rotation => rotation.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static rotation => rotation.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static rotation => rotation.RowVersion).IsRowVersion();

            // The list of 07 GET /shift-rotations (part 3e), by name, as the templates and the calendars.
            entity.HasIndex(static rotation => new { rotation.TenantId, rotation.Name, rotation.Id });
        });

        // Mutable (SUPUESTO 29 of the block): a crew has no column that may change, so it cannot be content-immutable, and 06 §5.1 keeps append-only for
        // evidence. Part 3e only inserts crews (SUPUESTO 9).
        modelBuilder.Entity<ShiftRotationCrew>(entity =>
        {
            entity.ToTable("ShiftRotationCrew", static table =>
                // SUPUESTO 4 and 31 of the block: from 0 to N − 1. The N of the rotation is in another row, so the schema keeps 0 to the longest cycle − 1,
                // and part 3e checks it against the rotation when it adds the crew.
                table.HasCheckConstraint(
                    "CK_ShiftRotationCrew_OffsetDays",
                    string.Create(CultureInfo.InvariantCulture, $"[OffsetDays] BETWEEN 0 AND {ShiftRotationCycle.MaxLength - 1}")));

            // 06: PK (TenantId, ShiftRotationId, CrewCode).
            entity.HasKey(static crew => new { crew.TenantId, crew.ShiftRotationId, crew.CrewCode }).HasName("PK_ShiftRotationCrew");
            entity.Property(static crew => crew.CrewCode).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.HasOne<ShiftRotation>()
                .WithMany()
                .HasForeignKey(static crew => new { crew.TenantId, crew.ShiftRotationId })
                .HasPrincipalKey(static rotation => new { rotation.TenantId, rotation.Id })
                .HasConstraintName("FK_ShiftRotationCrew_ShiftRotation")
                .OnDelete(DeleteBehavior.NoAction);
        });
    }

    // 06 ENT-WorkWeekDistribution (BLK-F2-003 part 3d): mutable, as its PUT with If-Match in 07 (SUPUESTO 30 of the block). The document is an id of
    // compl.Attachment without a foreign key: that table is of another schema (06 §1.2) and arrives with BLK-F2-010 (PA-F2-003-7).
    private static void ConfigureDistributions(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<WorkWeekDistribution>(entity =>
        {
            entity.ToTable("WorkWeekDistribution", static table =>
            {
                // 06 §1.3 as written: an object or an array (SUPUESTO 32 of the block). The form of the minutes of each day is part 3h's.
                table.HasCheckConstraint("CK_WorkWeekDistribution_DailyMinutesJson", "ISJSON([DailyMinutesJson]) = 1");
                table.HasCheckConstraint("CK_WorkWeekDistribution_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
            });
            entity.HasKey(static distribution => distribution.Id);

            // The key with the tenant that the assignments refer to (SUPUESTO 33 of the block).
            entity.HasAlternateKey(static distribution => new { distribution.TenantId, distribution.Id }).HasName("UQ_WorkWeekDistribution_TenantId_Id");
            entity.Property(static distribution => distribution.Name).HasMaxLength(200);
            entity.Property(static distribution => distribution.DailyMinutesJson).IsRequired();
            entity.Property(static distribution => distribution.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static distribution => distribution.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static distribution => distribution.RowVersion).IsRowVersion();

            // The list of 07 GET /work-week-distributions (part 3h), by name, as the templates and the calendars.
            entity.HasIndex(static distribution => new { distribution.TenantId, distribution.Name, distribution.Id });
        });

    // 06 ENT-ShiftOverride (BLK-F2-003 part 3d): one per worker and day (06's UQ), which RN-040 step 1 looks up. Mutable as 06 §5.1 classifies configuration
    // (SUPUESTO 30 of the block); how one is undone or replaced is PA-F2-003-5, and 07 has only GET/POST.
    private static void ConfigureOverrides(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ShiftOverride>(entity =>
        {
            entity.ToTable("ShiftOverride", static table =>
                // VALUE, not the objects and arrays of a plain ISJSON (SUPUESTO 32 of the block): 06 says "tramos y pausas del día o Rest", and the rest of a
                // rotation is the JSON string "Rest" (ShiftRotationJson, 3a). The form of the day is part 3f's.
                table.HasCheckConstraint("CK_ShiftOverride_DefinitionJson", "ISJSON([DefinitionJson], VALUE) = 1"));
            entity.HasKey(static change => change.Id);
            entity.Property(static change => change.DefinitionJson).IsRequired();
            entity.Property(static change => change.Reason).HasMaxLength(200);
            entity.Property(static change => change.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static change => change.UpdatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static change => change.RowVersion).IsRowVersion();
            entity.HasIndex(static change => new { change.TenantId, change.EmployeeId, change.WorkdayDate }).IsUnique()
                .HasDatabaseName("UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate");
        });

    private const string BinaryCollation = "Latin1_General_100_BIN2";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
