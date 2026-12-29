using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Punches;
using Microsoft.EntityFrameworkCore;
using LocationRules = Jornada.Modules.TimeTracking.Punches.PunchLocations;
using NetworkRules = Jornada.Modules.TimeTracking.Punches.PunchNetworks;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// The context of the <c>time</c> schema (06 §3.6), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: <c>time.Punch</c> (with the
/// provisional rows of the walking skeleton, 10 BLK-F0-012, beside the canonical ones of BLK-F1-006), the attempts, the two projections of the punch path, the rejected submissions,
/// the notes of the workers about their punches with their text (D30), the changes of the status of a punch after its receipt (RN-180), and the signals of
/// risk of each punch (06 ENT-RiskSignal, D35), and the corrections of the punches with the events of their lifecycle (06 ENT-PunchCorrection,
/// ENT-PunchCorrectionEvent; RN-160..167, RN-187) and the outcome of each operation of the port of the objection (06 ENT-PunchCorrectionOperationOutcome,
/// ADR-IMP-014).
/// </summary>
internal sealed class TimeTrackingDbContext(DbContextOptions<TimeTrackingDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    internal DbSet<Punch> Punches => Set<Punch>();

    internal DbSet<PunchAttempt> PunchAttempts => Set<PunchAttempt>();

    internal DbSet<PunchView> PunchViews => Set<PunchView>();

    internal DbSet<RejectedSubmission> RejectedSubmissions => Set<RejectedSubmission>();

    internal DbSet<EmployeePunchState> EmployeePunchStates => Set<EmployeePunchState>();

    internal DbSet<PunchNote> PunchNotes => Set<PunchNote>();

    internal DbSet<PunchAnnotation> PunchAnnotations => Set<PunchAnnotation>();

    internal DbSet<PunchStatusChange> PunchStatusChanges => Set<PunchStatusChange>();

    internal DbSet<PunchNetwork> PunchNetworks => Set<PunchNetwork>();

    internal DbSet<PunchLocation> PunchLocations => Set<PunchLocation>();

    internal DbSet<PunchRiskSignal> RiskSignals => Set<PunchRiskSignal>();

    internal DbSet<PunchCorrection> PunchCorrections => Set<PunchCorrection>();

    internal DbSet<PunchCorrectionEvent> PunchCorrectionEvents => Set<PunchCorrectionEvent>();

    internal DbSet<PunchCorrectionOperationOutcome> PunchCorrectionOperationOutcomes => Set<PunchCorrectionOperationOutcome>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(TimeTrackingModule.Schema);
        ConfigurePunch(modelBuilder);
        ConfigurePunchAttempt(modelBuilder);
        ConfigurePunchView(modelBuilder);
        ConfigureEmployeePunchState(modelBuilder);
        ConfigureRejectedSubmission(modelBuilder);
        ConfigurePunchNote(modelBuilder);
        ConfigurePunchAnnotation(modelBuilder);
        ConfigurePunchStatusChange(modelBuilder);
        ConfigurePunchNetwork(modelBuilder);
        ConfigurePunchLocation(modelBuilder);
        ConfigureRiskSignal(modelBuilder);
        ConfigurePunchCorrection(modelBuilder);
        ConfigurePunchCorrectionEvent(modelBuilder);
        ConfigurePunchCorrectionOperationOutcome(modelBuilder);
    }

    // The columns of 06 ENT-Punch that the online punch path writes: all null on a provisional row, all set on a canonical one (the clock skew too, when
    // there is a clock to measure it by).
    private static readonly string[] CanonicalColumns =
    [
        nameof(Punch.Folio), nameof(Punch.SyncDelaySeconds), nameof(Punch.IsCaptureTimeZoneInferred), nameof(Punch.ReferenceTimeZone), nameof(Punch.WorkMode),
        nameof(Punch.VerificationOutcome), nameof(Punch.MethodResultsJson), nameof(Punch.InitialStatus), nameof(Punch.InitialRiskScore),
        nameof(Punch.JustificationRequired), nameof(Punch.LedgerSeq), nameof(Punch.EnvelopeSha256),
    ];

    private static void ConfigurePunch(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Punch>(entity =>
        {
            entity.ToTable("Punch", static table =>
            {
                table.HasCheckConstraint("CK_Punch_PunchType", $"[PunchType] IN ({Quoted(PunchVocabulary.PunchTypes)})");
                table.HasCheckConstraint(
                    "CK_Punch_BreakType",
                    $"[BreakType] IS NULL OR ([PunchType] = '{PunchVocabulary.BreakStart}' AND [BreakType] IN ({Quoted(PunchVocabulary.BreakTypes)}))");

                // Two channels and nothing else (BLK-F1-019 part 19e-2): an online web punch, whose time the server observed (RN-007), and the punch an
                // accepted correction AddPunch created, which names its correction and whose time was agreed, not observed: an estimate without an anchor,
                // never later than its receipt (06 CK_Punch_TrustedNotAfterReceived). BLK-F1-011 to BLK-F1-013 bring the app, the kiosk, the offline capture
                // and the anchored estimates.
                table.HasCheckConstraint("CK_Punch_Channel", $"[Channel] IN ({Quoted(PunchVocabulary.Channels)})");
                table.HasCheckConstraint("CK_Punch_Online", "[CapturedOffline] = 0");
                table.HasCheckConstraint("CK_Punch_TrustedTimeSource", $"[TrustedTimeSource] IN ({Quoted(PunchVocabulary.TrustedTimeSources)})");
                table.HasCheckConstraint("CK_Punch_TimeEvidenceStatus", $"[TimeEvidenceStatus] IN ({Quoted(PunchVocabulary.TimeEvidenceStatuses)})");
                table.HasCheckConstraint("CK_Punch_TrustedNotAfterReceived", "[TrustedOccurredAtUtc] <= [ReceivedAtUtc]");
                table.HasCheckConstraint(
                    "CK_Punch_TimeOfChannel",
                    $"([Channel] = '{PunchVocabulary.WebChannel}' AND [TrustedTimeSource] = '{PunchVocabulary.ServerReceipt}'"
                    + $" AND [TimeEvidenceStatus] = '{PunchVocabulary.ServerObserved}' AND [TrustedOccurredAtUtc] = [ReceivedAtUtc]) OR "
                    + $"([Channel] = '{PunchVocabulary.CorrectionChannel}' AND [TrustedTimeSource] = '{PunchVocabulary.Unverifiable}'"
                    + $" AND [TimeEvidenceStatus] = '{PunchVocabulary.UnanchoredEstimate}')");
                table.HasCheckConstraint(
                    "CK_Punch_ChannelSource",
                    $"([Channel] = '{PunchVocabulary.WebChannel}' AND [CorrectionId] IS NULL) OR "
                    + $"([Channel] = '{PunchVocabulary.CorrectionChannel}' AND [CorrectionId] IS NOT NULL AND [LedgerSeq] IS NOT NULL)");

                // BLK-F1-006, expand: a row is wholly provisional (the walking skeleton, which writes none of the canonical columns) or wholly canonical (the
                // punch path, which writes them all, whose worker has an employer and a work site in force, and which measures the skew of the clock of the
                // device whenever it has one: RN-001). Never half of each.
                table.HasCheckConstraint(
                    "CK_Punch_Canonical",
                    $"({string.Join(" AND ", CanonicalColumns.Append(nameof(Punch.ClockSkewSeconds)).Select(static column => $"[{column}] IS NULL"))}) OR "
                    + $"({string.Join(" AND ", CanonicalColumns.Append(nameof(Punch.EmployerId)).Append(nameof(Punch.WorkSiteId)).Select(static column => $"[{column}] IS NOT NULL"))}"
                    + $" AND ([{nameof(Punch.DeviceWallClock)}] IS NULL OR [{nameof(Punch.ClockSkewSeconds)}] IS NOT NULL))");
                table.HasCheckConstraint("CK_Punch_Folio", $"[Folio] IS NULL OR [Folio] LIKE '{FolioPattern}'");
                table.HasCheckConstraint("CK_Punch_ClockSkew", "[ClockSkewSeconds] IS NULL OR [DeviceWallClock] IS NOT NULL");
                table.HasCheckConstraint("CK_Punch_SyncDelay", "[SyncDelaySeconds] IS NULL OR [SyncDelaySeconds] >= 0");
                table.HasCheckConstraint("CK_Punch_WorkMode", $"[WorkMode] IS NULL OR [WorkMode] IN ({Quoted(PunchVocabulary.WorkModes)})");
                table.HasCheckConstraint(
                    "CK_Punch_VerificationOutcome", $"[VerificationOutcome] IS NULL OR [VerificationOutcome] IN ({Quoted(PunchVocabulary.VerificationOutcomes)})");
                table.HasCheckConstraint("CK_Punch_MethodResultsJson", "[MethodResultsJson] IS NULL OR ISJSON([MethodResultsJson]) = 1");
                table.HasCheckConstraint("CK_Punch_InitialStatus", $"[InitialStatus] IS NULL OR [InitialStatus] IN ({Quoted(PunchVocabulary.InitialStatuses)})");
                table.HasCheckConstraint("CK_Punch_InitialRiskScore", "[InitialRiskScore] IS NULL OR [InitialRiskScore] >= 0");
                table.HasCheckConstraint("CK_Punch_LedgerSeq", "[LedgerSeq] IS NULL OR [LedgerSeq] >= 1");

                // Part 6h-2: the comment is optional on a canonical punch, whose entry carries its commitment; a provisional row has no comment.
                table.HasCheckConstraint("CK_Punch_CommentCommitment", "[CommentCommitment] IS NULL OR [LedgerSeq] IS NOT NULL");

                // BLK-F1-007 part 7c-1: the range and the commitment of the address are of a canonical punch, whose entry carries them.
                table.HasCheckConstraint("CK_Punch_AllowedIpRangeId", "[AllowedIpRangeId] IS NULL OR [LedgerSeq] IS NOT NULL");
                table.HasCheckConstraint("CK_Punch_IpCommitment", "[IpCommitment] IS NULL OR [LedgerSeq] IS NOT NULL");

                // BLK-F1-010 part 10d-1: the commitment of the location is of a canonical punch, whose entry carries it; the municipality comes from that
                // reading, so there is none without it.
                table.HasCheckConstraint("CK_Punch_LocationCommitment", "[LocationCommitment] IS NULL OR [LedgerSeq] IS NOT NULL");
                table.HasCheckConstraint(
                    "CK_Punch_MunicipalityCode",
                    "[MunicipalityCode] IS NULL OR ([LocationCommitment] IS NOT NULL AND [MunicipalityCode] LIKE '[0-9][0-9][0-9][0-9][0-9]')");

                // BLK-F1-010 part 10d-2: the geofence of a canonical punch whose rule asked for it (06 CK_Punch_GeofenceResult and CK_Punch_GeofenceDistance,
                // D34), named with its version and its distance at 100 m, or Indeterminate without either (no reading, or no geofence in force); inside is 0.
                table.HasCheckConstraint("CK_Punch_GeofenceResult", $"[GeofenceResult] IS NULL OR [GeofenceResult] IN ({Quoted(GeofenceResults.All)})");
                table.HasCheckConstraint("CK_Punch_GeofenceDistance", "[GeofenceDistanceM] IS NULL OR ([GeofenceDistanceM] >= 0 AND [GeofenceDistanceM] % 100 = 0)");
                table.HasCheckConstraint(
                    "CK_Punch_Geofence",
                    "([GeofenceResult] IS NULL AND [GeofenceVersionId] IS NULL AND [GeofenceDistanceM] IS NULL) OR ([LedgerSeq] IS NOT NULL AND ("
                    + $"([GeofenceVersionId] IS NULL AND [GeofenceDistanceM] IS NULL AND [GeofenceResult] = '{GeofenceResults.Indeterminate}') OR "
                    + "([GeofenceResult] IS NOT NULL AND [GeofenceVersionId] IS NOT NULL AND [GeofenceDistanceM] IS NOT NULL AND "
                    + $"([GeofenceResult] <> '{GeofenceResults.Inside}' OR [GeofenceDistanceM] = 0))))");
            });

            // 06 ENT-Punch: the primary key is not clustered; the clustered index leads with the tenant and the worker, so the inserts of the peak spread
            // across workers and the history of a worker is one contiguous range.
            entity.HasKey(static punch => punch.Id).IsClustered(false);
            entity.HasIndex(static punch => new { punch.TenantId, punch.EmployeeId, punch.TrustedOccurredAtUtc, punch.Id })
                .HasDatabaseName("CIX_Punch")
                .IsUnique()
                .IsClustered()
                .HasFillFactor(90);

            // RN-023: the one source of the key of idempotency.
            entity.HasIndex(static punch => new { punch.TenantId, punch.ClientPunchId })
                .HasDatabaseName("UQ_Punch_TenantId_ClientPunchId")
                .IsUnique()
                .HasFillFactor(90);

            entity.Property(static punch => punch.Id).ValueGeneratedNever();
            entity.Property(static punch => punch.PunchType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.BreakType).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.Channel).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.TrustedTimeSource).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.TimeEvidenceStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.CaptureTimeZone).HasMaxLength(PunchVocabulary.TimeZoneMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.AppVersion).HasMaxLength(PunchVocabulary.AppVersionMaxLength).IsUnicode(false);
            entity.Property(static punch => punch.DeviceWallClock).HasPrecision(3);

            // 06 ENT-Punch: the search of a person by folio (RF-MAR-012); not unique (a collision of 50 bits is unlikely and the date tells them apart).
            entity.HasIndex(static punch => new { punch.TenantId, punch.Folio }).HasDatabaseName("IX_Punch_TenantId_Folio").HasFillFactor(90);
            entity.Property(static punch => punch.Folio).HasMaxLength(Folio.Length).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.ReferenceTimeZone).HasMaxLength(PunchVocabulary.TimeZoneMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.WorkMode).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.VerificationOutcome).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.MethodResultsJson).HasMaxLength(PunchVocabulary.MethodResultsMaxLength);
            entity.Property(static punch => punch.InitialStatus).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.EnvelopeSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static punch => punch.CommentCommitment).HasMaxLength(32).IsFixedLength();
            entity.Property(static punch => punch.IpCommitment).HasMaxLength(32).IsFixedLength();
            entity.Property(static punch => punch.LocationCommitment).HasMaxLength(32).IsFixedLength();
            entity.Property(static punch => punch.MunicipalityCode).HasMaxLength(5).IsFixedLength().IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static punch => punch.GeofenceResult).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-PunchAttempt: append-only like a punch, keyed like a punch (the clustered index by worker and time, the key of idempotency per tenant).
    private static void ConfigurePunchAttempt(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchAttempt>(entity =>
        {
            entity.ToTable("PunchAttempt", static table =>
            {
                table.HasCheckConstraint("CK_PunchAttempt_PunchType", $"[PunchType] IN ({Quoted(PunchVocabulary.PunchTypes)})");

                // The online web punch only, as time.Punch: the app (BLK-F1-011) and the kiosk widen it with their columns.
                table.HasCheckConstraint("CK_PunchAttempt_Channel", $"[Channel] = '{PunchVocabulary.WebChannel}'");
                table.HasCheckConstraint("CK_PunchAttempt_Reason", $"[Reason] IN ({Quoted(PunchVocabulary.AttemptReasons)})");
                table.HasCheckConstraint("CK_PunchAttempt_ActorKind", $"[ActorKind] IN ({Quoted(PunchVocabulary.ActorKinds)})");
                table.HasCheckConstraint("CK_PunchAttempt_User", "[ActorKind] <> 'User' OR [ActorUserId] IS NOT NULL");
                table.HasCheckConstraint("CK_PunchAttempt_LedgerSeq", "[LedgerSeq] >= 1");
            });

            entity.HasKey(static attempt => attempt.Id).IsClustered(false);
            entity.HasIndex(static attempt => new { attempt.TenantId, attempt.EmployeeId, attempt.TrustedOccurredAtUtc, attempt.Id })
                .HasDatabaseName("CIX_PunchAttempt")
                .IsUnique()
                .IsClustered()
                .HasFillFactor(90);
            entity.HasIndex(static attempt => new { attempt.TenantId, attempt.ClientPunchId })
                .HasDatabaseName("UQ_PunchAttempt_TenantId_ClientPunchId")
                .IsUnique()
                .HasFillFactor(90);

            entity.Property(static attempt => attempt.Id).ValueGeneratedNever();
            entity.Property(static attempt => attempt.PunchType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static attempt => attempt.Channel).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static attempt => attempt.Reason).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static attempt => attempt.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static attempt => attempt.EnvelopeSha256).HasMaxLength(32).IsFixedLength();
        });

    // 06 ENT-PunchView: clustered by worker and original time, which never changes (the history and "mi equipo hoy"); the filtered index is the review
    // inbox (RF-VER-014). IX_PunchView_Effective seeks the punches of some workers by their time in force, which a correction can move away from the
    // original one (RN-162): the presence of the day for thousands of workers (BLK-F1-032 part 32b-2, RNF-011) and the punches in force of the calculation.
    private static void ConfigurePunchView(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchView>(entity =>
        {
            entity.ToTable("PunchView", static table =>
            {
                table.HasCheckConstraint("CK_PunchView_EffectivePunchType", $"[EffectivePunchType] IN ({Quoted(PunchVocabulary.PunchTypes)})");
                table.HasCheckConstraint("CK_PunchView_CurrentStatus", $"[CurrentStatus] IN ({Quoted(PunchVocabulary.Statuses)})");
                table.HasCheckConstraint("CK_PunchView_MaxSeverity", $"[MaxSeverity] IS NULL OR [MaxSeverity] IN ({Quoted(PunchVocabulary.Severities)})");
                table.HasCheckConstraint("CK_PunchView_RiskScore", "[RiskScore] >= 0");
            });

            entity.HasKey(static view => view.PunchId).IsClustered(false);
            entity.HasIndex(static view => new { view.TenantId, view.EmployeeId, view.OriginalOccurredAtUtc, view.PunchId })
                .HasDatabaseName("CIX_PunchView")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static view => new { view.TenantId, view.EmployeeId, view.EffectiveOccurredAtUtc })
                .HasDatabaseName("IX_PunchView_Effective")
                .IncludeProperties(static view => new { view.EffectivePunchType, view.CurrentStatus });
            entity.HasIndex(static view => new { view.TenantId, view.CurrentStatus, view.EffectiveOccurredAtUtc })
                .HasDatabaseName("IX_PunchView_UnderReview")
                .IncludeProperties(static view => new { view.EmployeeId, view.MaxSeverity, view.RiskScore })
                .HasFilter($"[CurrentStatus] = '{nameof(PunchStatus.UnderReview)}'");

            entity.Property(static view => view.PunchId).ValueGeneratedNever();
            entity.Property(static view => view.EffectivePunchType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static view => view.CurrentStatus).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static view => view.StatusReasonCode).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static view => view.MaxSeverity).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static view => view.RowVersion).IsRowVersion();
        });

    // 06 ENT-EmployeePunchState: one row per worker, keyed by the tenant and the worker.
    private static void ConfigureEmployeePunchState(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<EmployeePunchState>(entity =>
        {
            entity.ToTable("EmployeePunchState", static table =>
            {
                table.HasCheckConstraint("CK_EmployeePunchState_LastPunchType", $"[LastPunchType] IN ({Quoted(PunchVocabulary.PunchTypes)})");
                table.HasCheckConstraint("CK_EmployeePunchState_WorkState", $"[WorkState] IN ({Quoted(PunchVocabulary.WorkStates)})");

                // RN-005: an open workday has the instant it closes without its exit; a worker out of any workday has none.
                table.HasCheckConstraint(
                    "CK_EmployeePunchState_OpenWorkday",
                    $"([WorkState] = '{nameof(WorkState.Off)}' AND [OpenWorkdayExpiresAtUtc] IS NULL) OR ([WorkState] <> '{nameof(WorkState.Off)}' AND [OpenWorkdayExpiresAtUtc] IS NOT NULL)");
            });

            entity.HasKey(static state => new { state.TenantId, state.EmployeeId }).IsClustered();
            entity.Property(static state => state.LastPunchType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static state => state.WorkState).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-RejectedSubmission: a log of security, clustered by the time it arrived (the alert for peaks, 05 §16, reads it by time); append-only, and
    // deleted by retention after a year (R-IP).
    private static void ConfigureRejectedSubmission(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RejectedSubmission>(entity =>
        {
            entity.ToTable(
                "RejectedSubmission",
                static table => table.HasCheckConstraint("CK_RejectedSubmission_Reason", $"[Reason] IN ({Quoted(PunchVocabulary.RejectionReasons)})"));

            entity.HasKey(static rejected => rejected.Id).IsClustered(false);
            entity.HasIndex(static rejected => new { rejected.TenantId, rejected.ReceivedAtUtc, rejected.Id })
                .HasDatabaseName("CIX_RejectedSubmission")
                .IsUnique()
                .IsClustered();

            entity.Property(static rejected => rejected.Id).ValueGeneratedNever();
            entity.Property(static rejected => rejected.Reason).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static rejected => rejected.EnvelopeSha256).HasMaxLength(32).IsFixedLength();
        });

    // 06 ENT-PunchNote: the free text, apart from its fact. A note keeps its text and its salt together until the retention suppresses both (then it says
    // when), and its commitment always.
    private static void ConfigurePunchNote(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchNote>(entity =>
        {
            entity.ToTable("PunchNote", static table =>
            {
                table.HasCheckConstraint("CK_PunchNote_Kind", $"[Kind] IN ({Quoted(PunchNoteKinds.All)})");
                table.HasCheckConstraint(
                    "CK_PunchNote_Suppression",
                    "([Text] IS NOT NULL AND [Salt] IS NOT NULL AND [SuppressedAtUtc] IS NULL) OR ([Text] IS NULL AND [Salt] IS NULL AND [SuppressedAtUtc] IS NOT NULL)");
                table.HasCheckConstraint("CK_PunchNote_Text", "[Text] IS NULL OR DATALENGTH([Text]) > 0");
            });

            entity.HasKey(static note => note.Id).IsClustered(false);
            entity.HasIndex(static note => new { note.TenantId, note.SubjectId, note.CreatedAtUtc, note.Id })
                .HasDatabaseName("CIX_PunchNote")
                .IsUnique()
                .IsClustered();

            entity.Property(static note => note.Id).ValueGeneratedNever();
            entity.Property(static note => note.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static note => note.Text).HasMaxLength(PunchNoteKinds.TextMaxLength);
            entity.Property(static note => note.Salt).HasMaxLength(32).IsFixedLength();
            entity.Property(static note => note.Commitment).HasMaxLength(32).IsFixedLength();
        });

    // 06 ENT-PunchAnnotation: append-only, read by its punch (the detail of the punch and of the day). Its punch and its note exist (foreign keys, as the
    // reference DDL of 06 §10 does for the tables beside the punch), and a note is the text of one annotation only.
    private static void ConfigurePunchAnnotation(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchAnnotation>(entity =>
        {
            entity.ToTable("PunchAnnotation", static table =>
            {
                table.HasCheckConstraint("CK_PunchAnnotation_ActorKind", $"[ActorKind] IN ({Quoted(PunchVocabulary.ActorKinds)})");
                table.HasCheckConstraint("CK_PunchAnnotation_User", "[ActorKind] <> 'User' OR [ActorUserId] IS NOT NULL");
                table.HasCheckConstraint("CK_PunchAnnotation_LedgerSeq", "[LedgerSeq] >= 1");
            });

            entity.HasKey(static annotation => annotation.Id).IsClustered(false);
            entity.HasIndex(static annotation => new { annotation.TenantId, annotation.PunchId, annotation.RecordedAtUtc, annotation.Id })
                .HasDatabaseName("CIX_PunchAnnotation")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static annotation => annotation.NoteId).HasDatabaseName("UQ_PunchAnnotation_NoteId").IsUnique();
            entity.HasOne<Punch>().WithMany().HasForeignKey(static annotation => annotation.PunchId)
                .HasConstraintName("FK_PunchAnnotation_Punch")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<PunchNote>().WithOne().HasForeignKey<PunchAnnotation>(static annotation => annotation.NoteId)
                .HasConstraintName("FK_PunchAnnotation_PunchNote")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static annotation => annotation.Id).ValueGeneratedNever();
            entity.Property(static annotation => annotation.Commitment).HasMaxLength(32).IsFixedLength();
            entity.Property(static annotation => annotation.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // Binary collation: the codes and the zones are compared exactly, as the code does ('clockin' is not 'ClockIn').
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    // J-XXXXX-XXXXX in the alphabet of Crockford (no I, L, O nor U). Under the binary collation of the column a range of LIKE is a range of code points,
    // so the class is exactly 0-9 and the 22 letters.
    private static readonly string FolioPattern = $"J-{string.Concat(Enumerable.Repeat(CrockfordClass, 5))}-{string.Concat(Enumerable.Repeat(CrockfordClass, 5))}";

    private const string CrockfordClass = "[0-9A-HJKMNP-TV-Z]";

    // 06 ENT-PunchStatusChange: append-only, read by its punch (its history, oldest first). The database keeps RN-180 as well as the domain: only its
    // transitions, each one by its kind of actor, with the reference and the note it needs. Whether the person is the worker (RN-170) needs the identity of
    // the worker, so only the domain checks it (06: "validación en dominio").
    private static void ConfigurePunchStatusChange(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchStatusChange>(entity =>
        {
            entity.ToTable("PunchStatusChange", static table =>
            {
                table.HasCheckConstraint("CK_PunchStatusChange_Transition", PunchStatusChangeVocabulary.TransitionCheck);
                table.HasCheckConstraint("CK_PunchStatusChange_ActorKind", PunchStatusChangeVocabulary.ActorKindCheck);
                table.HasCheckConstraint("CK_PunchStatusChange_User", "[ActorKind] <> 'User' OR [ActorUserId] IS NOT NULL");
                table.HasCheckConstraint("CK_PunchStatusChange_Reference", PunchStatusChangeVocabulary.ReferenceCheck);
                table.HasCheckConstraint("CK_PunchStatusChange_Note", PunchStatusChangeVocabulary.NoteCheck);
                table.HasCheckConstraint("CK_PunchStatusChange_LedgerSeq", "[LedgerSeq] >= 1");
            });

            entity.HasKey(static change => change.Id).IsClustered(false);
            entity.HasIndex(static change => new { change.TenantId, change.PunchId, change.RecordedAtUtc, change.Id })
                .HasDatabaseName("CIX_PunchStatusChange")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static change => change.NoteId).HasDatabaseName("UQ_PunchStatusChange_NoteId").IsUnique().HasFilter("[NoteId] IS NOT NULL");
            entity.HasOne<Punch>().WithMany().HasForeignKey(static change => change.PunchId)
                .HasConstraintName("FK_PunchStatusChange_Punch")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<PunchNote>().WithOne().HasForeignKey<PunchStatusChange>(static change => change.NoteId)
                .HasConstraintName("FK_PunchStatusChange_PunchNote")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static change => change.Id).ValueGeneratedNever();
            entity.Property(static change => change.FromStatus).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.ToStatus).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.Reason).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-RiskSignal: append-only, clustered by worker and time as 06 writes it, and read by its punch. The database keeps the catalogue of 06 §3.6.1
    // (D35, TST-082), the four severities, the two detectors, the entry of the chain each one has, and the system as its only actor. SUPUESTO: a punch
    // carries each signal once (the entry PunchRecorded names them without repeating, and the score adds each one once), so the index by punch of 06 is
    // unique with the name; it also makes an asynchronous detector that runs twice for one punch add its signal once.
    private static void ConfigureRiskSignal(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchRiskSignal>(entity =>
        {
            entity.ToTable("RiskSignal", static table =>
            {
                table.HasCheckConstraint("CK_RiskSignal_SignalCode", RiskSignalVocabulary.CodeCheck);
                table.HasCheckConstraint("CK_RiskSignal_Severity", RiskSignalVocabulary.SeverityCheck);
                table.HasCheckConstraint("CK_RiskSignal_Weight", "[Weight] >= 0");
                table.HasCheckConstraint("CK_RiskSignal_DetectedBy", RiskSignalVocabulary.DetectionCheck);
                table.HasCheckConstraint("CK_RiskSignal_LedgerSeq", RiskSignalVocabulary.LedgerCheck);
                table.HasCheckConstraint("CK_RiskSignal_DetailJson", "[DetailJson] IS NULL OR ISJSON([DetailJson]) = 1");
                table.HasCheckConstraint("CK_RiskSignal_Actor", RiskSignalVocabulary.ActorCheck);
            });

            entity.HasKey(static signal => signal.Id).IsClustered(false);
            entity.HasIndex(static signal => new { signal.TenantId, signal.EmployeeId, signal.RecordedAtUtc, signal.Id })
                .HasDatabaseName("CIX_RiskSignal")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static signal => new { signal.TenantId, signal.PunchId, signal.SignalCode })
                .HasDatabaseName("UQ_RiskSignal_PunchId_SignalCode")
                .IsUnique();
            entity.HasOne<Punch>().WithMany().HasForeignKey(static signal => signal.PunchId)
                .HasConstraintName("FK_RiskSignal_Punch")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static signal => signal.Id).ValueGeneratedNever();
            entity.Property(static signal => signal.SignalCode).HasMaxLength(40).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static signal => signal.Severity).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static signal => signal.DetectedBy).HasMaxLength(8).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static signal => signal.DetailJson).HasMaxLength(500);
            entity.Property(static signal => signal.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-PunchNetwork: one row per punch (the key leads with the tenant, as 06 writes it), clustered by the time of capture, which is the order the
    // retention deletes it in (R-IP). The address is IPv4 or IPv6 exactly; the punch exists (a foreign key, as for the other tables beside the punch), and
    // has one network at most.
    private static void ConfigurePunchNetwork(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchNetwork>(entity =>
        {
            entity.ToTable("PunchNetwork", static table =>
            {
                table.HasCheckConstraint("CK_PunchNetwork_IpAddress", "DATALENGTH([IpAddress]) IN (4, 16)");
                table.HasCheckConstraint("CK_PunchNetwork_Retention", "[RetainUntilUtc] > [CapturedAtUtc]");
            });

            entity.HasKey(static network => new { network.TenantId, network.PunchId }).HasName("PK_PunchNetwork").IsClustered(false);
            entity.HasIndex(static network => new { network.TenantId, network.CapturedAtUtc, network.PunchId })
                .HasDatabaseName("CIX_PunchNetwork")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static network => network.PunchId).HasDatabaseName("UQ_PunchNetwork_PunchId").IsUnique();
            entity.HasOne<Punch>().WithOne().HasForeignKey<PunchNetwork>(static network => network.PunchId)
                .HasConstraintName("FK_PunchNetwork_Punch")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static network => network.IpAddress).HasMaxLength(16);
            entity.Property(static network => network.IpSalt).HasMaxLength(NetworkRules.SaltLength).IsFixedLength();
            entity.Property(static network => network.UserAgent).HasMaxLength(NetworkRules.UserAgentMaxLength);
        });

    private static void ConfigurePunchLocation(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchLocation>(entity =>
        {
            entity.ToTable("PunchLocation", static table =>
            {
                // 06 ENT-PunchLocation: a cipher always with the salt of its commitment and the version of its key.
                table.HasCheckConstraint("CK_PunchLocation_Salt", "[CoordinatesCipher] IS NULL OR ([Salt] IS NOT NULL AND [KeyVersion] IS NOT NULL)");
                table.HasCheckConstraint("CK_PunchLocation_Accuracy", "[AccuracyM] IS NULL OR [AccuracyM] >= 0");
                table.HasCheckConstraint("CK_PunchLocation_DistanceToGeofence", "[DistanceToGeofenceM] IS NULL OR [DistanceToGeofenceM] >= 0");
                table.HasCheckConstraint("CK_PunchLocation_Retention", "[RetainUntilUtc] > [CapturedAtUtc]");
            });

            // 06 ENT-PunchLocation: clustered by the tenant and the time (an insert almost in order, and the retention deletes a range of dates).
            entity.HasKey(static location => new { location.TenantId, location.PunchId }).HasName("PK_PunchLocation").IsClustered(false);
            entity.HasIndex(static location => new { location.TenantId, location.CapturedAtUtc, location.PunchId })
                .HasDatabaseName("CIX_PunchLocation")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static location => location.PunchId).HasDatabaseName("UQ_PunchLocation_PunchId").IsUnique();
            entity.HasIndex(static location => new { location.TenantId, location.RetainUntilUtc })
                .HasDatabaseName("IX_PunchLocation_TenantId_RetainUntilUtc")
                .HasFilter("[CoordinatesCipher] IS NOT NULL");
            entity.HasOne<Punch>().WithOne().HasForeignKey<PunchLocation>(static location => location.PunchId)
                .HasConstraintName("FK_PunchLocation_Punch")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static location => location.CoordinatesCipher).HasMaxLength(LocationRules.CipherMaxLength);
            entity.Property(static location => location.Salt).HasMaxLength(Domain.LocationReading.SaltLength).IsFixedLength();
        });

    // 06 ENT-PunchCorrection: the content is written once and only the projected status changes (ContentImmutable, the trigger of the migrator), clustered
    // by worker and workday as 06 writes it. The database keeps RN-160 and RN-187 as well as the domain (CorrectionVocabulary): the values of each kind,
    // only the statuses its origin reaches, and one open correction per punch.
    private static void ConfigurePunchCorrection(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchCorrection>(entity =>
        {
            entity.ToTable("PunchCorrection", static table =>
            {
                table.HasCheckConstraint("CK_PunchCorrection_Kind", $"[Kind] IN ({Quoted(CorrectionVocabulary.Kinds)})");
                table.HasCheckConstraint("CK_PunchCorrection_Shape", CorrectionVocabulary.ShapeCheck);
                table.HasCheckConstraint("CK_PunchCorrection_ProposedPunchType", CorrectionVocabulary.ProposedTypeCheck);
                table.HasCheckConstraint("CK_PunchCorrection_ProposedNotFuture", "[ProposedOccurredAtUtc] IS NULL OR [ProposedOccurredAtUtc] <= [ProposedAtUtc]");
                table.HasCheckConstraint("CK_PunchCorrection_Origin", $"[Origin] IN ({Quoted(CorrectionVocabulary.Origins)})");
                table.HasCheckConstraint("CK_PunchCorrection_Status", $"[Status] IN ({Quoted(CorrectionVocabulary.Statuses)})");
                table.HasCheckConstraint("CK_PunchCorrection_Applied", CorrectionVocabulary.AppliedCheck);
                table.HasCheckConstraint("CK_PunchCorrection_OriginStatus", CorrectionVocabulary.OriginStatusCheck);
                table.HasCheckConstraint("CK_PunchCorrection_Objection", CorrectionVocabulary.ObjectionCheck);
                table.HasCheckConstraint("CK_PunchCorrection_ObjectionOperation", CorrectionVocabulary.ObjectionOperationCheck);
                table.HasCheckConstraint("CK_PunchCorrection_CreatedPunch", CorrectionVocabulary.CreatedPunchCheck);
                table.HasCheckConstraint("CK_PunchCorrection_StatusChangedAtUtc", "[StatusChangedAtUtc] >= [ProposedAtUtc]");
                table.HasCheckConstraint("CK_PunchCorrection_ReasonCode", "DATALENGTH([ReasonCode]) > 0");
                table.HasCheckConstraint("CK_PunchCorrection_Parent", "[ParentCorrectionId] IS NULL OR [ParentCorrectionId] <> [Id]");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it changes the status.
                table.HasTrigger("TR_PunchCorrection_ContentImmutable");
            });

            entity.HasKey(static correction => correction.Id).IsClustered(false);
            entity.HasIndex(static correction => new { correction.TenantId, correction.EmployeeId, correction.WorkdayDate, correction.Id })
                .HasDatabaseName("CIX_PunchCorrection")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static correction => new { correction.TenantId, correction.TargetPunchId })
                .HasDatabaseName("UQ_PunchCorrection_OpenPerPunch")
                .IsUnique()
                .HasFilter($"[Status] IN ({Quoted(CorrectionVocabulary.OpenStatuses)}) AND [TargetPunchId] IS NOT NULL");
            entity.HasIndex(static correction => new { correction.TenantId, correction.ResponseDueAtUtc })
                .HasDatabaseName("IX_PunchCorrection_PendingEmployeeDue")
                .IncludeProperties(static correction => correction.EmployeeId)
                .HasFilter($"[Status] = '{CorrectionStatus.PendingEmployee}'");
            entity.HasIndex(static correction => correction.ReasonNoteId).HasDatabaseName("UQ_PunchCorrection_ReasonNoteId").IsUnique();

            // ADR-IMP-014: one correction per operation of the port of the objection; a retry with the same id finds it and never creates another.
            entity.HasIndex(static correction => new { correction.TenantId, correction.ObjectionOperationId })
                .HasDatabaseName("UQ_PunchCorrection_ObjectionOperation")
                .IsUnique()
                .HasFilter("[ObjectionOperationId] IS NOT NULL");

            // The target of FK_PunchCorrectionOperationOutcome_Correction (ADR-IMP-014 step 6.2): a created outcome names a correction of its tenant, of its
            // worker and with its very operation. Unique by its id already; without the filter EF adds to a unique index on a nullable column, because a
            // foreign key cannot reference a filtered index.
            entity.HasIndex(static correction => new { correction.TenantId, correction.EmployeeId, correction.Id, correction.ObjectionOperationId })
                .HasDatabaseName(CorrectionOperationKey)
                .IsUnique()
                .HasFilter(null);
            entity.HasIndex(static correction => correction.CreatedPunchId)
                .HasDatabaseName("UQ_PunchCorrection_CreatedPunchId")
                .IsUnique()
                .HasFilter("[CreatedPunchId] IS NOT NULL");
            entity.HasOne<Punch>().WithMany().HasForeignKey(static correction => correction.TargetPunchId)
                .HasConstraintName("FK_PunchCorrection_TargetPunch")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<PunchCorrection>().WithMany().HasForeignKey(static correction => correction.ParentCorrectionId)
                .HasConstraintName("FK_PunchCorrection_Parent")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<PunchNote>().WithOne().HasForeignKey<PunchCorrection>(static correction => correction.ReasonNoteId)
                .HasConstraintName("FK_PunchCorrection_ReasonNote")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<Punch>().WithOne().HasForeignKey<PunchCorrection>(static correction => correction.CreatedPunchId)
                .HasConstraintName("FK_PunchCorrection_CreatedPunch")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static correction => correction.Id).ValueGeneratedNever();
            entity.Property(static correction => correction.Kind).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correction => correction.ProposedPunchType).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correction => correction.ReasonCode).HasMaxLength(48).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correction => correction.Origin).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correction => correction.ContentSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static correction => correction.Status).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correction => correction.RowVersion).IsRowVersion();
        });

    // 06 ENT-PunchCorrectionEvent: append-only, read by its correction (its history, oldest first). Each event is the first one of its origin or a row of
    // RN-187 with the part that row asks for; a rejection carries its comment, and a resolution by the employer its justification and its evidence (RN-164):
    // an attachment or, until BLK-F2-010, a note that describes it (part 19g).
    // Whether the person who acts plays that part needs the identities, so only the domain checks it (CorrectionMachine.Decide).
    private static void ConfigurePunchCorrectionEvent(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchCorrectionEvent>(entity =>
        {
            entity.ToTable("PunchCorrectionEvent", static table =>
            {
                table.HasCheckConstraint("CK_PunchCorrectionEvent_EventType", $"[EventType] IN ({Quoted(CorrectionVocabulary.EventTypes)})");
                table.HasCheckConstraint("CK_PunchCorrectionEvent_Transition", CorrectionVocabulary.TransitionCheck);
                table.HasCheckConstraint("CK_PunchCorrectionEvent_Actor", CorrectionVocabulary.ActorCheck);
                table.HasCheckConstraint("CK_PunchCorrectionEvent_Note", CorrectionVocabulary.NoteCheck);
                table.HasCheckConstraint("CK_PunchCorrectionEvent_Evidence", CorrectionVocabulary.EvidenceCheck);
                table.HasCheckConstraint("CK_PunchCorrectionEvent_ReauthAtUtc", "[ReauthAtUtc] IS NULL OR [ReauthAtUtc] <= [RecordedAtUtc]");
                table.HasCheckConstraint("CK_PunchCorrectionEvent_LedgerSeq", "[LedgerSeq] >= 1");
            });

            entity.HasKey(static correctionEvent => correctionEvent.Id).IsClustered(false);
            entity.HasIndex(static correctionEvent => new { correctionEvent.TenantId, correctionEvent.CorrectionId, correctionEvent.RecordedAtUtc, correctionEvent.Id })
                .HasDatabaseName("CIX_PunchCorrectionEvent")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static correctionEvent => correctionEvent.NoteId)
                .HasDatabaseName("UQ_PunchCorrectionEvent_NoteId")
                .IsUnique()
                .HasFilter("[NoteId] IS NOT NULL");
            entity.HasOne<PunchCorrection>().WithMany().HasForeignKey(static correctionEvent => correctionEvent.CorrectionId)
                .HasConstraintName("FK_PunchCorrectionEvent_PunchCorrection")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<PunchNote>().WithOne().HasForeignKey<PunchCorrectionEvent>(static correctionEvent => correctionEvent.NoteId)
                .HasConstraintName("FK_PunchCorrectionEvent_PunchNote")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasIndex(static correctionEvent => correctionEvent.EvidenceNoteId)
                .HasDatabaseName("UQ_PunchCorrectionEvent_EvidenceNoteId")
                .IsUnique()
                .HasFilter("[EvidenceNoteId] IS NOT NULL");
            entity.HasOne<PunchNote>().WithOne().HasForeignKey<PunchCorrectionEvent>(static correctionEvent => correctionEvent.EvidenceNoteId)
                .HasConstraintName("FK_PunchCorrectionEvent_EvidenceNote")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static correctionEvent => correctionEvent.Id).ValueGeneratedNever();
            entity.Property(static correctionEvent => correctionEvent.EventType).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correctionEvent => correctionEvent.FromStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correctionEvent => correctionEvent.ToStatus).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correctionEvent => correctionEvent.ActorRole).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static correctionEvent => correctionEvent.ContentSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static correctionEvent => correctionEvent.IpCommitment).HasMaxLength(32).IsFixedLength();
            entity.Property(static correctionEvent => correctionEvent.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-PunchCorrectionOperationOutcome (ADR-IMP-014 step 6.2): append-only, one outcome per operation of the port of the objection, clustered by the
    // tenant and the operation as 06 writes it (two simultaneous calls: the one that loses reads the outcome of the other). A created correction names its
    // correction, of the same tenant and worker and with the same operation (the composite foreign key of the migration); a rejection its code, with no
    // check of the catalogue (07 §1.3).
    private static void ConfigurePunchCorrectionOperationOutcome(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PunchCorrectionOperationOutcome>(entity =>
        {
            entity.ToTable("PunchCorrectionOperationOutcome", static table =>
            {
                table.HasCheckConstraint("CK_PunchCorrectionOperationOutcome_Outcome", CorrectionVocabulary.OperationOutcomeCheck);
                table.HasCheckConstraint("CK_PunchCorrectionOperationOutcome_Actor", CorrectionVocabulary.OperationOutcomeActorCheck);

                // The protection of an append-only table (db/security, 06 §5.1): EF Core saves without OUTPUT.
                table.HasTrigger("TR_PunchCorrectionOperationOutcome_AppendOnly");
            });

            entity.HasKey(static outcome => outcome.Id).IsClustered(false);
            entity.HasIndex(static outcome => new { outcome.TenantId, outcome.ObjectionOperationId })
                .HasDatabaseName("UQ_PunchCorrectionOperationOutcome_TenantId_ObjectionOperationId")
                .IsUnique()
                .IsClustered();

            // FK_PunchCorrectionOperationOutcome_Correction is composite, (TenantId, EmployeeId, CorrectionId, ObjectionOperationId) to the four columns of
            // CorrectionOperationKey, and its migration writes it: EF makes every column of a principal key required, and ObjectionOperationId of a
            // correction is null outside an objection. SQL Server does not check a foreign key with a null column, so a rejection (no correction) is free.

            entity.Property(static outcome => outcome.Id).ValueGeneratedNever();
            entity.Property(static outcome => outcome.RequestSha256).HasMaxLength(32).IsFixedLength();
            entity.Property(static outcome => outcome.Outcome)
                .HasMaxLength(CorrectionVocabulary.OperationOutcomeMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static outcome => outcome.RejectionCode)
                .HasMaxLength(CorrectionVocabulary.RejectionCodeMaxLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static outcome => outcome.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    /// <summary>The unique index of <c>time.PunchCorrection</c> that the composite foreign key of an outcome references.</summary>
    internal const string CorrectionOperationKey = "UQ_PunchCorrection_TenantId_EmployeeId_Id_ObjectionOperationId";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
