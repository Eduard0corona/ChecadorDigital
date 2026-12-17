using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Reporting.Domain.Exports;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// The context of the <c>rep</c> schema (06 §3.11), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: the daily fact of
/// each worker (BLK-F1-017 part 17f-1, BLK-F1-032 part 32b-3) and the exports with their files (BLK-F1-029 part 29d). The facts are projections
/// (06 §5.1): the attendance of each date rebuilds them (04 §2.7); an export and its files are its log (R-AUD), not a projection.
/// </summary>
internal sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>The length of a SHA-256 (<c>b32</c> in 06).</summary>
    private const int HashLength = 32;

    /// <summary>The statuses of an export before a worker takes it, or that never reached one (<see cref="Domain.Exports.ExportJobs"/>).</summary>
    private static readonly string[] NotStartedStatuses = [nameof(ExportJobStatus.Queued), nameof(ExportJobStatus.Cancelled)];

    /// <summary>The statuses of an export whose files were written.</summary>
    private static readonly string[] WrittenStatuses = [nameof(ExportJobStatus.Completed), nameof(ExportJobStatus.Expired)];

    /// <summary>The minutes of a day: none is negative.</summary>
    private static readonly string[] MinuteColumns =
    [
        nameof(DailyEmployeeFact.ScheduledMinutes), nameof(DailyEmployeeFact.GrossMinutes), nameof(DailyEmployeeFact.ComputableBreakMinutes),
        nameof(DailyEmployeeFact.NonComputableBreakMinutes), nameof(DailyEmployeeFact.EarlyArrivalExcludedMinutes), nameof(DailyEmployeeFact.EffectiveMinutes),
        nameof(DailyEmployeeFact.ProvisionalMinutes), nameof(DailyEmployeeFact.DisputedMinutes),
    ];

    /// <summary>The punches of a date by their status (BLK-F1-032 part 32b-3): all of them null on a row written before, or none.</summary>
    private static readonly string[] PunchCountColumns =
    [
        nameof(DailyEmployeeFact.PunchCount), nameof(DailyEmployeeFact.PunchValidCount), nameof(DailyEmployeeFact.PunchUnderReviewCount),
        nameof(DailyEmployeeFact.PunchInitialUnderReviewCount), nameof(DailyEmployeeFact.PunchInvalidatedCount), nameof(DailyEmployeeFact.PunchByCorrectionCount),
    ];

    internal DbSet<DailyEmployeeFact> DailyEmployeeFacts => Set<DailyEmployeeFact>();

    internal DbSet<ExportJob> ExportJobs => Set<ExportJob>();

    internal DbSet<ExportFile> ExportFiles => Set<ExportFile>();

    internal DbSet<ExportEmployee> ExportEmployees => Set<ExportEmployee>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(ReportingModule.Schema);
        ConfigureDailyEmployeeFact(modelBuilder);
        ConfigureExportJob(modelBuilder);
        ConfigureExportFile(modelBuilder);
        ConfigureExportEmployee(modelBuilder);
    }

    // 06 ENT-DailyEmployeeFact: clustered by date (the reports read a period of the tenant), unique by worker and date (the upsert of each date reads it
    // so). The columnstore index comes with the other columns (BLK-F3-003).
    private static void ConfigureDailyEmployeeFact(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<DailyEmployeeFact>(entity =>
        {
            entity.ToTable("DailyEmployeeFact", static table =>
            {
                table.HasCheckConstraint("CK_DailyEmployeeFact_FactVersion", "[FactVersion] >= 1");
                table.HasCheckConstraint("CK_DailyEmployeeFact_DayKind", $"[DayKind] IN ({Quoted(ReportingVocabulary.DayKinds)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_EffectiveWorkMode", $"[EffectiveWorkMode] IN ({Quoted(ReportingVocabulary.WorkModes)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_WorkdayType", $"[WorkdayType] IN ({Quoted(ReportingVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_ActualWorkdayType", $"[ActualWorkdayType] IN ({Quoted(ReportingVocabulary.WorkdayTypes)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_Minutes", string.Join(" AND ", MinuteColumns.Select(static column => $"[{column}] >= 0")));

                // RN-026: W_d never exceeds what was worked, and what is provisional or disputed is part of W_d (RN-030, RN-162), as in att.WorkdayRecord.
                table.HasCheckConstraint("CK_DailyEmployeeFact_EffectiveMinutes", "[EffectiveMinutes] <= [GrossMinutes]");
                table.HasCheckConstraint("CK_DailyEmployeeFact_ProvisionalMinutes", "[ProvisionalMinutes] <= [EffectiveMinutes] AND [DisputedMinutes] <= [EffectiveMinutes]");
                table.HasCheckConstraint("CK_DailyEmployeeFact_DesignatedToWork", "[DesignatedToWork] = 0 OR [IsHoliday] = 1");
                table.HasCheckConstraint("CK_DailyEmployeeFact_Counts", "[WorkdayCount] >= 0 AND [MissingPunchOpenCount] >= 0");
                table.HasCheckConstraint("CK_DailyEmployeeFact_CalculationVersion", "[CalculationVersion] >= 1");

                // A date with workdays says what calculated them and how they classify; a date without them has none of that, nothing worked and nothing
                // open, provisional or missing (a rest day, a holiday or an absence: the dense row of 04 S-01). IsCorrected, IsDisputed and IsPostClose stay
                // free: a correction can leave a date without workdays (RN-162, RN-224).
                table.HasCheckConstraint(
                    "CK_DailyEmployeeFact_Workdays",
                    "([WorkdayCount] >= 1 AND [CalculationVersion] IS NOT NULL AND [RuleSetVersion] IS NOT NULL AND [WorkdayType] IS NOT NULL AND [ActualWorkdayType] IS NOT NULL)"
                    + " OR ([WorkdayCount] = 0 AND [CalculationVersion] IS NULL AND [RuleSetVersion] IS NULL AND [WorkdayType] IS NULL AND [ActualWorkdayType] IS NULL"
                    + " AND [GrossMinutes] = 0 AND [IsOpen] = 0 AND [IsIncomplete] = 0 AND [IsProvisional] = 0 AND [MissingPunchOpenCount] = 0)");

                // BLK-F1-032 part 32b-3: nullable, so that a row written before (or by the code of the previous version while the migration runs) passes;
                // a CHECK constraint passes when its condition is unknown, so each one holds only for the values present.
                table.HasCheckConstraint("CK_DailyEmployeeFact_ScheduleKind", $"[ScheduleKind] IN ({Quoted(ReportingVocabulary.ScheduleKinds)})");
                table.HasCheckConstraint("CK_DailyEmployeeFact_AgreementStatus", $"[AgreementStatus] IN ({Quoted(ReportingVocabulary.AgreementStatuses)})");
                table.HasCheckConstraint(
                    "CK_DailyEmployeeFact_LocalMinutes", "[ShiftStartLocalMinute] BETWEEN 0 AND 1439 AND [ExpectedStartLocalMinute] BETWEEN 0 AND 1439");
                table.HasCheckConstraint(
                    "CK_DailyEmployeeFact_ExpectedStart",
                    "([ExpectedStartUtc] IS NULL AND [ExpectedStartLocalMinute] IS NULL) OR ([ExpectedStartUtc] IS NOT NULL AND [ExpectedStartLocalMinute] IS NOT NULL)");
                table.HasCheckConstraint("CK_DailyEmployeeFact_RegistrationGraceMinutes", "[RegistrationGraceMinutes] >= 0");
                table.HasCheckConstraint(
                    "CK_DailyEmployeeFact_AgreementVersion", "[AgreementVersion] IS NULL OR ([AgreementVersion] >= 1 AND [AgreementStatus] IS NOT NULL)");

                // The punches of a date (04 §2.2, MET-041): every count or none (each IS NOT NULL, so that a row with only some of them is false and not
                // unknown); never negative; the three statuses in force are apart (RN-180), and the initial status and the correction that added a punch
                // pick some of them.
                table.HasCheckConstraint(
                    "CK_DailyEmployeeFact_PunchCounts",
                    $"({string.Join(" AND ", PunchCountColumns.Select(static column => $"[{column}] IS NULL"))})"
                    + $" OR ({string.Join(" AND ", PunchCountColumns.Select(static column => $"[{column}] IS NOT NULL AND [{column}] >= 0"))}"
                    + " AND [PunchValidCount] + [PunchUnderReviewCount] + [PunchInvalidatedCount] <= [PunchCount]"
                    + " AND [PunchInitialUnderReviewCount] <= [PunchCount] AND [PunchByCorrectionCount] <= [PunchCount])");
            });

            entity.HasKey(static fact => new { fact.TenantId, fact.WorkdayDate, fact.EmployeeId }).IsClustered();
            entity.HasIndex(static fact => new { fact.TenantId, fact.EmployeeId, fact.WorkdayDate }).IsUnique();

            entity.Property(static fact => fact.FactVersion).IsConcurrencyToken();
            entity.Property(static fact => fact.RuleSetVersion).HasMaxLength(ReportingVocabulary.RuleSetVersionMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.DayKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.WorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.ActualWorkdayType).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.ReferenceTimeZone).HasMaxLength(ReportingVocabulary.TimeZoneMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.EffectiveWorkMode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.ScheduleKind).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static fact => fact.AgreementStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-ExportJob (BLK-F1-029 part 29d): clustered by tenant and request, newest first (06's index, the list of 07 GET /exports in a stable order).
    // Content-immutable (db/security): its request never changes; its status and what the generation writes do, as ExportJobs moves them. Its key with
    // the tenant is what its files refer to: a foreign key is checked without row-level security (MINOR of #120).
    private static void ConfigureExportJob(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ExportJob>(entity =>
        {
            entity.ToTable("ExportJob", static table =>
            {
                table.HasCheckConstraint("CK_ExportJob_Kind", $"[Kind] IN ({Quoted(Enum.GetNames<ExportKind>())})");
                table.HasCheckConstraint("CK_ExportJob_Status", $"[Status] IN ({Quoted(Enum.GetNames<ExportJobStatus>())})");
                table.HasCheckConstraint("CK_ExportJob_ReasonCode", $"[ReasonCode] IS NULL OR [ReasonCode] IN ({Quoted(Enum.GetNames<ExportReasonCode>())})");
                table.HasCheckConstraint(
                    "CK_ExportJob_ReportCode",
                    $"([Kind] = '{ExportKind.Report}' AND [ReportCode] IS NOT NULL AND [ReportCode] LIKE 'REP-[0-9][0-9][0-9]')"
                    + $" OR ([Kind] <> '{ExportKind.Report}' AND [ReportCode] IS NULL)");

                // RN-242 and RF-AUT-005 CA1: an authority export always has its template, its reason and its reference.
                table.HasCheckConstraint(
                    "CK_ExportJob_Authority",
                    $"[Kind] <> '{ExportKind.Authority}' OR ([TemplateId] IS NOT NULL AND [ReasonCode] IS NOT NULL AND [Reference] IS NOT NULL AND LEN([Reference]) > 0)");

                // PRV-035 and RF-AUT-002 CA2: what is minimised by default goes in only with its justification, and a justification only with it.
                table.HasCheckConstraint(
                    "CK_ExportJob_Sensitive",
                    "([IncludeSensitive] = 1 AND [SensitiveJustification] IS NOT NULL AND LEN([SensitiveJustification]) > 0)"
                    + " OR ([IncludeSensitive] = 0 AND [SensitiveJustification] IS NULL)");
                table.HasCheckConstraint("CK_ExportJob_FiltersJson", "ISJSON([FiltersJson], OBJECT) = 1");
                table.HasCheckConstraint("CK_ExportJob_CutoffJson", "ISJSON([CutoffJson], OBJECT) = 1");
                table.HasCheckConstraint("CK_ExportJob_ExpiresAtUtc", "[ExpiresAtUtc] > [RequestedAtUtc]");

                // The statuses of ExportJobs: started unless it waits or was cancelled waiting; written, with its rows, exactly when completed or expired;
                // its error exactly when failed. Each comparison goes with IS NOT NULL: a CHECK constraint passes when its condition is unknown.
                table.HasCheckConstraint(
                    "CK_ExportJob_Started",
                    $"([Status] IN ({Quoted(NotStartedStatuses)}) AND [StartedAtUtc] IS NULL)"
                    + $" OR ([Status] NOT IN ({Quoted(NotStartedStatuses)}) AND [StartedAtUtc] IS NOT NULL AND [StartedAtUtc] >= [RequestedAtUtc])");
                table.HasCheckConstraint(
                    "CK_ExportJob_Completed",
                    $"([Status] IN ({Quoted(WrittenStatuses)}) AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [StartedAtUtc]"
                    + " AND [RowCount] IS NOT NULL AND [RowCount] >= 0)"
                    + $" OR ([Status] NOT IN ({Quoted(WrittenStatuses)}) AND [CompletedAtUtc] IS NULL AND [RowCount] IS NULL)");
                table.HasCheckConstraint(
                    "CK_ExportJob_ErrorCode",
                    $"([Status] = '{ExportJobStatus.Failed}' AND [ErrorCode] IS NOT NULL AND LEN([ErrorCode]) > 0)"
                    + $" OR ([Status] <> '{ExportJobStatus.Failed}' AND [ErrorCode] IS NULL)");

                // The protection of a content-immutable table (db/security, 06 §5.1).
                table.HasTrigger("TR_ExportJob_ContentImmutable");
            });

            entity.HasKey(static job => job.Id).IsClustered(false);
            entity.HasIndex(static job => new { job.TenantId, job.RequestedAtUtc, job.Id })
                .HasDatabaseName("CIX_ExportJob")
                .IsUnique()
                .IsClustered()
                .IsDescending(false, true, true);
            entity.HasAlternateKey(static job => new { job.TenantId, job.Id }).HasName("UQ_ExportJob_TenantId_Id");

            entity.Property(static job => job.Id).ValueGeneratedNever();
            entity.Property(static job => job.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.ReportCode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.ReasonCode).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.Reference).HasMaxLength(AuthorityExportRequests.MaxReferenceLength);
            entity.Property(static job => job.SensitiveJustification).HasMaxLength(AuthorityExportRequests.MaxJustificationLength);
            entity.Property(static job => job.ManifestSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static job => job.ManifestKid).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.VerificationCode).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.ErrorCode).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static job => job.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static job => job.RowVersion).IsRowVersion();
        });

    // 06 ENT-ExportFile (BLK-F1-029 part 29d): clustered by its key, the files of an export together. Append-only (db/security). Its blob is under its
    // tenant and its export (05 §4.5 (6), §11.4), in lower case as the API writes identifiers (05 §14); its name is safe in a header and a path.
    private static void ConfigureExportFile(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ExportFile>(entity =>
        {
            entity.ToTable("ExportFile", static table =>
            {
                table.HasCheckConstraint("CK_ExportFile_FileName", "LEN([FileName]) > 0 AND [FileName] NOT LIKE '%[^a-z0-9._-]%' AND [FileName] NOT LIKE '.%'");
                // The prefix of its tenant and export and then exactly one UUID in lower case: no further segment, no "..", no trailing blank (DATALENGTH,
                // since LIKE on varchar ignores trailing blanks), so a check of the prefix as a string is enough when reading (05 §4.5 (6), TST-052).
                table.HasCheckConstraint(
                    "CK_ExportFile_BlobPath",
                    "DATALENGTH([BlobPath]) = 110 AND [BlobPath] LIKE LOWER(CONVERT(char(36), [TenantId])) + '/' + LOWER(CONVERT(char(36), [ExportJobId])) + '/' + "
                    + "REPLICATE('[0-9a-f]', 8) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + "
                    + "REPLICATE('[0-9a-f]', 12)");
                table.HasCheckConstraint("CK_ExportFile_SizeBytes", "[SizeBytes] >= 0");
                table.HasCheckConstraint("CK_ExportFile_ContentType", "LEN([ContentType]) > 0");

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_ExportFile_AppendOnly");
            });

            entity.HasKey(static file => new { file.TenantId, file.ExportJobId, file.FileName }).IsClustered();
            entity.HasOne<ExportJob>()
                .WithMany()
                .HasForeignKey(static file => new { file.TenantId, file.ExportJobId })
                .HasPrincipalKey(static job => new { job.TenantId, job.Id })
                .HasConstraintName("FK_ExportFile_ExportJob")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static file => file.FileName).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static file => file.BlobPath).HasMaxLength(200).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static file => file.Sha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static file => file.ContentType).HasMaxLength(100).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // The workers of the file of an export of a report (BLK-F1-032 part 32i-1): clustered by its key, those of an export together, which its download reads
    // and its expiry deletes. Mutable (db/security): deleted with the files.
    private static void ConfigureExportEmployee(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ExportEmployee>(entity =>
        {
            entity.ToTable("ExportEmployee");
            entity.HasKey(static employee => new { employee.TenantId, employee.ExportJobId, employee.EmployeeId }).IsClustered();
            entity.HasOne<ExportJob>()
                .WithMany()
                .HasForeignKey(static employee => new { employee.TenantId, employee.ExportJobId })
                .HasPrincipalKey(static job => new { job.TenantId, job.Id })
                .HasConstraintName("FK_ExportEmployee_ExportJob")
                .OnDelete(DeleteBehavior.NoAction);
        });

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
