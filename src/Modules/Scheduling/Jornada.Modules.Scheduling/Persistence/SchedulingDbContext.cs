using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Scheduling.Assignments;
using Jornada.Modules.Scheduling.Holidays;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.Modules.Scheduling.WorkModes;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// The context of the <c>sched</c> schema (06 §3.5), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: today the schedule
/// templates and their versions (BLK-F1-004 part 4b), the calendars of holidays (part 4c), the assignments of schedule (part 4d-1) and the work modes with
/// their hybrid calendars (part 4e-1).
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
        ConfigureAssignments(modelBuilder);
        ConfigureWorkModes(modelBuilder);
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

    private const string BinaryCollation = "Latin1_General_100_BIN2";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
