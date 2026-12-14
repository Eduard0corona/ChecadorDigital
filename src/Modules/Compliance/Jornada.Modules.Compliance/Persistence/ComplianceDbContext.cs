using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// The context of the <c>compl</c> schema (06 §3.4), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: the data keys of the
/// envelope encryption (06 ENT-TenantDataKey, BLK-F1-002 part 2c), on a connection of its own, and the audit log (06 ENT-AuditEntry,
/// ENT-AuditEntryNetwork, BLK-F1-003 part 3c-2b), over the shared connection of the scope in the transaction of the audited command; and the agreement
/// of the record, the privacy notice, the consents and the data processing agreement (BLK-F1-020 part 20b); the legal holds with their categories, the
/// retention runs and the purge log (BLK-F1-033 part 33b-1), which nothing reads or writes yet (parts 33c and 33d); and the ARCO requests with their events,
/// their authorized resolutions and the runs of the administrative tool (BLK-F1-033 part 33b-2), which nothing reads or writes yet (parts 33e and 33h).
/// </summary>
internal sealed class ComplianceDbContext(DbContextOptions<ComplianceDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    /// <summary>The longest wrapped key the column keeps (06: vb(512); RSA-OAEP with RSA 4096 is 512 bytes).</summary>
    public const int WrappedDekMaxLength = 512;

    /// <summary>The longest user agent kept (06: nvc(256)).</summary>
    public const int UserAgentMaxLength = 256;

    /// <summary>The longest reason (06: nvc(400)).</summary>
    public const int ReasonMaxLength = 400;

    /// <summary>The longest title of an agreement (06: nvc(200)).</summary>
    public const int TitleMaxLength = 200;

    /// <summary>The longest contact of the data of an employer (PRV-036).</summary>
    public const int DataContactMaxLength = 400;

    /// <summary>The longest clause or description of what HR registers (06: nvc(200)).</summary>
    public const int ExternalReferenceMaxLength = 200;

    /// <summary>The longest name of the signatory of the data processing agreement (06: nvc(200)).</summary>
    public const int SignatoryNameMaxLength = 200;

    /// <summary>The longest role of the signatory (06: nvc(100)).</summary>
    public const int SignatoryRoleMaxLength = 100;

    internal DbSet<TenantDataKey> TenantDataKeys => Set<TenantDataKey>();

    internal DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    internal DbSet<AuditEntryNetwork> AuditEntryNetworks => Set<AuditEntryNetwork>();

    internal DbSet<TimeRecordingAgreement> Agreements => Set<TimeRecordingAgreement>();

    internal DbSet<TimeRecordingAgreementVersion> AgreementVersions => Set<TimeRecordingAgreementVersion>();

    internal DbSet<AgreementAcceptance> AgreementAcceptances => Set<AgreementAcceptance>();

    internal DbSet<EmployeeAgreementProjection> EmployeeAgreementStatuses => Set<EmployeeAgreementProjection>();

    internal DbSet<PrivacyNotice> PrivacyNotices => Set<PrivacyNotice>();

    internal DbSet<PrivacyNoticeVersion> PrivacyNoticeVersions => Set<PrivacyNoticeVersion>();

    internal DbSet<ConsentEvent> ConsentEvents => Set<ConsentEvent>();

    internal DbSet<DpaAcceptance> DpaAcceptances => Set<DpaAcceptance>();

    internal DbSet<LegalHoldRecord> LegalHolds => Set<LegalHoldRecord>();

    internal DbSet<LegalHoldCategory> LegalHoldCategories => Set<LegalHoldCategory>();

    internal DbSet<RetentionRun> RetentionRuns => Set<RetentionRun>();

    internal DbSet<PurgeLogEntry> PurgeLogEntries => Set<PurgeLogEntry>();

    internal DbSet<ArcoRequestRecord> ArcoRequests => Set<ArcoRequestRecord>();

    internal DbSet<ArcoRequestEventRecord> ArcoRequestEvents => Set<ArcoRequestEventRecord>();

    internal DbSet<ArcoResolutionRecord> ArcoResolutions => Set<ArcoResolutionRecord>();

    internal DbSet<ArcoCommandRun> ArcoCommandRuns => Set<ArcoCommandRun>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(ComplianceModule.Schema);
        modelBuilder.Entity<TenantDataKey>(entity =>
        {
            entity.ToTable("TenantDataKey", static table =>
            {
                table.HasCheckConstraint("CK_TenantDataKey_KeyYear", "[KeyYear] = 0 OR [KeyYear] BETWEEN 2000 AND 9999");
                table.HasCheckConstraint("CK_TenantDataKey_KeyVersion", "[KeyVersion] >= 1");
                table.HasCheckConstraint("CK_TenantDataKey_Algorithm", "[Algorithm] = 'A256GCM'");
                table.HasCheckConstraint("CK_TenantDataKey_WrappedDek", "DATALENGTH([WrappedDek]) > 0");
                table.HasCheckConstraint("CK_TenantDataKey_KekKeyVersion", "LEN([KekKeyVersion]) > 0");
            });
            entity.HasKey(static key => new { key.TenantId, key.KeyYear, key.KeyVersion });
            entity.Property(static key => key.WrappedDek).HasMaxLength(WrappedDekMaxLength);
            entity.Property(static key => key.KekKeyVersion).HasMaxLength(64).IsUnicode(false);
            entity.Property(static key => key.Algorithm).HasMaxLength(16).IsUnicode(false);
            entity.Property(static key => key.CreatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static key => key.RetiredAtUtc).HasColumnType("datetime2(3)");
        });

        modelBuilder.Entity<AuditEntry>(entity =>
        {
            entity.ToTable("AuditEntry", static table =>
            {
                table.HasCheckConstraint("CK_AuditEntry_Seq", "[Seq] >= 1");
                table.HasCheckConstraint("CK_AuditEntry_ActorKind", "[ActorKind] IN ('User', 'System', 'Kiosk', 'Support')");
                // 06 ENT-SupportGrant: every action of support names its grant, and only those.
                table.HasCheckConstraint(
                    "CK_AuditEntry_SupportGrant",
                    "([ActorKind] = 'Support' AND [SupportGrantId] IS NOT NULL) OR ([ActorKind] <> 'Support' AND [SupportGrantId] IS NULL)");
                table.HasCheckConstraint("CK_AuditEntry_ScopeJson", "[ScopeJson] IS NULL OR ISJSON([ScopeJson]) = 1");
                table.HasCheckConstraint("CK_AuditEntry_ChangesJson", "[ChangesJson] IS NULL OR ISJSON([ChangesJson]) = 1");

                // The protection of an append-only table (db/security, 06 §5.2).
                table.HasTrigger("TR_AuditEntry_AppendOnly");
            });

            // 05 §13.2: a sequential clustered identity. OPTIMIZE_FOR_SEQUENTIAL_KEY in the migration (EF has no API for the option of a key).
            entity.HasKey(static entry => entry.Id).HasName("PK_AuditEntry").IsClustered();
            entity.Property(static entry => entry.Id).UseIdentityColumn();

            // 06: the chain of the tenant has one entry per seq.
            entity.HasIndex(static entry => new { entry.TenantId, entry.Seq }).HasDatabaseName("UQ_AuditEntry_TenantId_Seq").IsUnique();

            // The key its network refers to with its tenant (MINOR of #120): a foreign key is checked without row-level security, so one over the id alone
            // would let the network of one tenant hang from an entry of another, and block the retention of that entry with a row its tenant cannot see.
            entity.HasAlternateKey(static entry => new { entry.TenantId, entry.Id }).HasName("UQ_AuditEntry_TenantId_Id");

            // RNF-023: the query of 30 days; and the history of one entity, which also serves the scope of a person narrower than the tenant (the workers
            // they reach). That one carries the seq and the columns of the filters, so the page of such a scope is chosen from the index alone: without
            // them, each entry of thousands of workers was read whole before the sort, 150,000 lookups for a page of one.
            entity.HasIndex(static entry => new { entry.TenantId, entry.OccurredAtUtc }).HasDatabaseName("IX_AuditEntry_TenantId_OccurredAtUtc");
            entity.HasIndex(static entry => new { entry.TenantId, entry.EntityType, entry.EntityId })
                .HasDatabaseName("IX_AuditEntry_TenantId_EntityType_EntityId")
                .IncludeProperties(static entry => new { entry.Seq, entry.OccurredAtUtc, entry.ActorUserId, entry.Action });

            entity.Property(static entry => entry.Seq).ValueGeneratedNever();
            entity.Property(static entry => entry.OccurredAtUtc).HasColumnType("datetime2(3)");
            entity.Property(static entry => entry.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.ActorRole).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.Action).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.EntityType).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.EntityId).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.Reason).HasMaxLength(ReasonMaxLength);
            entity.Property(static entry => entry.IpCommitment).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static entry => entry.PrevHash).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static entry => entry.EntryHash).HasMaxLength(HashLength).IsFixedLength();
        });

        modelBuilder.Entity<AuditEntryNetwork>(entity =>
        {
            entity.ToTable("AuditEntryNetwork", static table =>
            {
                // Suppressible (db/security, 06 §5.1): the application only inserts it; the retention deletes it after a year (R-IP).
                table.HasCheckConstraint("CK_AuditEntryNetwork_IpAddress", "DATALENGTH([IpAddress]) IN (4, 16)");
                table.HasCheckConstraint("CK_AuditEntryNetwork_IpSalt", "DATALENGTH([IpSalt]) = 32");
            });
            entity.HasKey(static network => new { network.TenantId, network.AuditEntryId }).HasName("PK_AuditEntryNetwork");
            // The network and its entry are of the same tenant: the key carries it (UQ_AuditEntry_TenantId_Id).
            entity.HasOne<AuditEntry>()
                .WithOne()
                .HasForeignKey<AuditEntryNetwork>(static network => new { network.TenantId, network.AuditEntryId })
                .HasPrincipalKey<AuditEntry>(static entry => new { entry.TenantId, entry.Id })
                .HasConstraintName("FK_AuditEntryNetwork_AuditEntry")
                .OnDelete(DeleteBehavior.NoAction);

            // One network per entry. The primary key serves the check of the foreign key when the retention deletes an entry (R-AUD).
            entity.HasIndex(static network => network.AuditEntryId).IsUnique().HasDatabaseName("UQ_AuditEntryNetwork_AuditEntryId");

            // The retention looks for the rows whose time has come.
            entity.HasIndex(static network => new { network.TenantId, network.RetainUntilUtc }).HasDatabaseName("IX_AuditEntryNetwork_TenantId_RetainUntilUtc");

            entity.Property(static network => network.AuditEntryId).ValueGeneratedNever();
            entity.Property(static network => network.IpAddress).HasMaxLength(16);
            entity.Property(static network => network.IpSalt).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static network => network.UserAgent).HasMaxLength(UserAgentMaxLength);
            entity.Property(static network => network.RetainUntilUtc).HasColumnType("datetime2(3)");
        });

        ConfigureAgreement(modelBuilder);
        ConfigureAgreementVersion(modelBuilder);
        ConfigureAgreementAcceptance(modelBuilder);
        ConfigureEmployeeAgreementStatus(modelBuilder);
        ConfigurePrivacyNotice(modelBuilder);
        ConfigurePrivacyNoticeVersion(modelBuilder);
        ConfigureConsentEvent(modelBuilder);
        ConfigureDpaAcceptance(modelBuilder);
        ConfigureLegalHold(modelBuilder);
        ConfigureLegalHoldCategory(modelBuilder);
        ConfigureRetentionRun(modelBuilder);
        ConfigurePurgeLogEntry(modelBuilder);
        ConfigureArcoRequest(modelBuilder);
        ConfigureArcoRequestEvent(modelBuilder);
        ConfigureArcoResolution(modelBuilder);
        ConfigureArcoCommandRun(modelBuilder);
    }

    // 06 ENT-TimeRecordingAgreement (BLK-F1-020 part 20b): one agreement per employer, with its draft. Mutable. Its key with the tenant is what its versions
    // refer to: a foreign key is checked without row-level security, so one over the id alone would let a version of one tenant hang from the agreement of
    // another (MINOR of #120).
    private static void ConfigureAgreement(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimeRecordingAgreement>(entity =>
        {
            entity.ToTable("TimeRecordingAgreement", static table =>
            {
                table.HasCheckConstraint("CK_TimeRecordingAgreement_Title", "LEN([Title]) > 0");
                table.HasCheckConstraint("CK_TimeRecordingAgreement_DraftMarkdown", ComplianceVocabulary.DraftLengthCheck("DraftMarkdown"));
            });
            entity.HasKey(static agreement => agreement.Id).IsClustered(false);
            entity.HasIndex(static agreement => new { agreement.TenantId, agreement.EmployerId })
                .HasDatabaseName("CIX_TimeRecordingAgreement")
                .IsUnique()
                .IsClustered();
            entity.HasAlternateKey(static agreement => new { agreement.TenantId, agreement.Id }).HasName("UQ_TimeRecordingAgreement_TenantId_Id");

            entity.Property(static agreement => agreement.Id).ValueGeneratedNever();
            entity.Property(static agreement => agreement.Title).HasMaxLength(TitleMaxLength);
            entity.Property(static agreement => agreement.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static agreement => agreement.RowVersion).IsRowVersion();
        });

    // 06 ENT-TimeRecordingAgreementVersion: content-immutable (06 §5.1), only its status changes. At most one in force per agreement (RN-189), the first one
    // substantial (PRV-007), and the checklist of the sections it was published with as a JSON array (NRM-015).
    private static void ConfigureAgreementVersion(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TimeRecordingAgreementVersion>(entity =>
        {
            entity.ToTable("TimeRecordingAgreementVersion", static table =>
            {
                table.HasCheckConstraint("CK_TimeRecordingAgreementVersion_Status", $"[Status] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.VersionStatuses)})");
                table.HasCheckConstraint("CK_TimeRecordingAgreementVersion_VersionNumber", "[VersionNumber] >= 1");
                table.HasCheckConstraint("CK_TimeRecordingAgreementVersion_FirstSubstantial", "[VersionNumber] > 1 OR [IsSubstantial] = 1");
                table.HasCheckConstraint("CK_TimeRecordingAgreementVersion_ContentMarkdown", "DATALENGTH([ContentMarkdown]) > 0");
                table.HasCheckConstraint("CK_TimeRecordingAgreementVersion_SectionsChecklistJson", "ISJSON([SectionsChecklistJson], ARRAY) = 1");

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it changes the status.
                table.HasTrigger("TR_TimeRecordingAgreementVersion_ContentImmutable");
            });
            entity.HasKey(static version => version.Id).IsClustered(false);
            entity.HasIndex(static version => new { version.TenantId, version.AgreementId, version.VersionNumber })
                .HasDatabaseName("CIX_TimeRecordingAgreementVersion")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static version => new { version.TenantId, version.AgreementId })
                .HasDatabaseName("UQ_TimeRecordingAgreementVersion_InForce")
                .IsUnique()
                .HasFilter($"[Status] = '{ComplianceVocabulary.InForceStatus}'");
            entity.HasAlternateKey(static version => new { version.TenantId, version.Id }).HasName("UQ_TimeRecordingAgreementVersion_TenantId_Id");
            entity.HasOne<TimeRecordingAgreement>()
                .WithMany()
                .HasForeignKey(static version => new { version.TenantId, version.AgreementId })
                .HasPrincipalKey(static agreement => new { agreement.TenantId, agreement.Id })
                .HasConstraintName("FK_TimeRecordingAgreementVersion_Agreement")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static version => version.Id).ValueGeneratedNever();
            entity.Property(static version => version.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static version => version.ContentSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static version => version.SectionsChecklistJson).HasMaxLength(SectionsChecklistMaxLength);
            entity.Property(static version => version.RowVersion).IsRowVersion();
        });

    // 06 ENT-AgreementAcceptance: append-only, read by the person (their acts, oldest first) and by version (the progress of 20d). Its check constraints keep
    // RN-168 and D15 whoever writes it: a person acts with their user, declines only by themselves, and HR registers its channels with their evidence.
    private static void ConfigureAgreementAcceptance(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AgreementAcceptance>(entity =>
        {
            entity.ToTable("AgreementAcceptance", static table =>
            {
                table.HasCheckConstraint("CK_AgreementAcceptance_Action", $"[Action] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.AgreementActions)})");
                table.HasCheckConstraint("CK_AgreementAcceptance_Channel", $"[Channel] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.AgreementChannels)})");
                table.HasCheckConstraint("CK_AgreementAcceptance_Declined", ComplianceVocabulary.DeclinedCheck);
                table.HasCheckConstraint("CK_AgreementAcceptance_Evidence", ComplianceVocabulary.EvidenceCheck);
                table.HasCheckConstraint("CK_AgreementAcceptance_DeviceId", ComplianceVocabulary.DeviceCheck);
                table.HasCheckConstraint("CK_AgreementAcceptance_ExternalReference", "[ExternalReference] IS NULL OR LEN([ExternalReference]) > 0");
                table.HasCheckConstraint(
                    "CK_AgreementAcceptance_Actor",
                    $"[ActorKind] = '{ComplianceVocabulary.UserActor}' AND [ActorUserId] IS NOT NULL");
                table.HasCheckConstraint("CK_AgreementAcceptance_ReauthAtUtc", "[ReauthAtUtc] IS NULL OR [ReauthAtUtc] <= [RecordedAtUtc]");
                table.HasCheckConstraint("CK_AgreementAcceptance_LedgerSeq", "[LedgerSeq] >= 1");

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_AgreementAcceptance_AppendOnly");
            });
            entity.HasKey(static acceptance => acceptance.Id).IsClustered(false);
            entity.HasIndex(static acceptance => new { acceptance.TenantId, acceptance.EmployeeId, acceptance.RecordedAtUtc, acceptance.Id })
                .HasDatabaseName("CIX_AgreementAcceptance")
                .IsUnique()
                .IsClustered();
            entity.HasOne<TimeRecordingAgreementVersion>()
                .WithMany()
                .HasForeignKey(static acceptance => new { acceptance.TenantId, acceptance.AgreementVersionId })
                .HasPrincipalKey(static version => new { version.TenantId, version.Id })
                .HasConstraintName("FK_AgreementAcceptance_Version")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static acceptance => acceptance.Id).ValueGeneratedNever();
            entity.Property(static acceptance => acceptance.Action).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static acceptance => acceptance.Channel).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static acceptance => acceptance.ContentSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static acceptance => acceptance.IpCommitment).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static acceptance => acceptance.ExternalReference).HasMaxLength(ExternalReferenceMaxLength);
            entity.Property(static acceptance => acceptance.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-EmployeeAgreementStatus: a projection (06 §5.1), one row per person and employer, with the versions its status has (AgreementStandings.Of) and
    // an index for the progress of the acceptance of an employer (20d).
    private static void ConfigureEmployeeAgreementStatus(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<EmployeeAgreementProjection>(entity =>
        {
            entity.ToTable("EmployeeAgreementStatus", static table =>
            {
                table.HasCheckConstraint("CK_EmployeeAgreementStatus_Status", $"[Status] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.StandingStatuses)})");
                table.HasCheckConstraint("CK_EmployeeAgreementStatus_Shape", ComplianceVocabulary.StandingShapeCheck);
                table.HasCheckConstraint(
                    "CK_EmployeeAgreementStatus_Versions",
                    "[AcceptedVersionId] IS NULL OR [PendingVersionId] IS NULL OR [AcceptedVersionId] <> [PendingVersionId]");
            });
            entity.HasKey(static standing => new { standing.TenantId, standing.EmployeeId, standing.EmployerId }).HasName("PK_EmployeeAgreementStatus");
            entity.HasIndex(static standing => new { standing.TenantId, standing.EmployerId, standing.Status })
                .HasDatabaseName("IX_EmployeeAgreementStatus_TenantId_EmployerId_Status");
            entity.HasOne<TimeRecordingAgreementVersion>()
                .WithMany()
                .HasForeignKey(static standing => new { standing.TenantId, standing.AcceptedVersionId })
                .HasPrincipalKey(static version => new { version.TenantId, version.Id })
                .HasConstraintName("FK_EmployeeAgreementStatus_AcceptedVersion")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<TimeRecordingAgreementVersion>()
                .WithMany()
                .HasForeignKey(static standing => new { standing.TenantId, standing.PendingVersionId })
                .HasPrincipalKey(static version => new { version.TenantId, version.Id })
                .HasConstraintName("FK_EmployeeAgreementStatus_PendingVersion")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static standing => standing.Status).HasMaxLength(24).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-PrivacyNotice: one notice per employer, with the contact of its data (PRV-036) and the drafts of its two kinds. Mutable.
    private static void ConfigurePrivacyNotice(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PrivacyNotice>(entity =>
        {
            entity.ToTable("PrivacyNotice", static table =>
            {
                table.HasCheckConstraint("CK_PrivacyNotice_DataContact", "[DataContact] IS NULL OR LEN([DataContact]) > 0");
                table.HasCheckConstraint("CK_PrivacyNotice_FullDraftMarkdown", ComplianceVocabulary.DraftLengthCheck("FullDraftMarkdown"));
                table.HasCheckConstraint("CK_PrivacyNotice_SimplifiedDraftMarkdown", ComplianceVocabulary.DraftLengthCheck("SimplifiedDraftMarkdown"));
            });
            entity.HasKey(static notice => notice.Id).IsClustered(false);
            entity.HasIndex(static notice => new { notice.TenantId, notice.EmployerId })
                .HasDatabaseName("CIX_PrivacyNotice")
                .IsUnique()
                .IsClustered();
            entity.HasAlternateKey(static notice => new { notice.TenantId, notice.Id }).HasName("UQ_PrivacyNotice_TenantId_Id");

            entity.Property(static notice => notice.Id).ValueGeneratedNever();
            entity.Property(static notice => notice.DataContact).HasMaxLength(DataContactMaxLength);
            entity.Property(static notice => notice.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static notice => notice.RowVersion).IsRowVersion();
        });

    // 06 ENT-PrivacyNotice (its versions): content-immutable like the versions of the agreement; each kind has its own numbers and at most one in force.
    private static void ConfigurePrivacyNoticeVersion(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PrivacyNoticeVersion>(entity =>
        {
            entity.ToTable("PrivacyNoticeVersion", static table =>
            {
                table.HasCheckConstraint("CK_PrivacyNoticeVersion_Kind", $"[Kind] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.NoticeKinds)})");
                table.HasCheckConstraint("CK_PrivacyNoticeVersion_Status", $"[Status] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.VersionStatuses)})");
                table.HasCheckConstraint("CK_PrivacyNoticeVersion_VersionNumber", "[VersionNumber] >= 1");
                table.HasCheckConstraint("CK_PrivacyNoticeVersion_FirstSubstantial", "[VersionNumber] > 1 OR [IsSubstantial] = 1");
                table.HasCheckConstraint("CK_PrivacyNoticeVersion_ContentMarkdown", "DATALENGTH([ContentMarkdown]) > 0");
                table.HasCheckConstraint("CK_PrivacyNoticeVersion_SectionsChecklistJson", "ISJSON([SectionsChecklistJson], ARRAY) = 1");

                // The protection of a content-immutable table (db/security, 06 §5.1).
                table.HasTrigger("TR_PrivacyNoticeVersion_ContentImmutable");
            });
            entity.HasKey(static version => version.Id).IsClustered(false);
            entity.HasIndex(static version => new { version.TenantId, version.PrivacyNoticeId, version.Kind, version.VersionNumber })
                .HasDatabaseName("CIX_PrivacyNoticeVersion")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static version => new { version.TenantId, version.PrivacyNoticeId, version.Kind })
                .HasDatabaseName("UQ_PrivacyNoticeVersion_InForce")
                .IsUnique()
                .HasFilter($"[Status] = '{ComplianceVocabulary.InForceStatus}'");
            entity.HasAlternateKey(static version => new { version.TenantId, version.Id }).HasName("UQ_PrivacyNoticeVersion_TenantId_Id");
            entity.HasOne<PrivacyNotice>()
                .WithMany()
                .HasForeignKey(static version => new { version.TenantId, version.PrivacyNoticeId })
                .HasPrincipalKey(static notice => new { notice.TenantId, notice.Id })
                .HasConstraintName("FK_PrivacyNoticeVersion_PrivacyNotice")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static version => version.Id).ValueGeneratedNever();
            entity.Property(static version => version.Kind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static version => version.Status).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static version => version.ContentSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static version => version.SectionsChecklistJson).HasMaxLength(SectionsChecklistMaxLength);
            entity.Property(static version => version.RowVersion).IsRowVersion();
        });

    // 06 ENT-ConsentEvent: append-only, read by the person (their consents and the notices they saw, oldest first).
    private static void ConfigureConsentEvent(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ConsentEvent>(entity =>
        {
            entity.ToTable("ConsentEvent", static table =>
            {
                table.HasCheckConstraint("CK_ConsentEvent_Purpose", $"[Purpose] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.ConsentPurposes)})");
                table.HasCheckConstraint("CK_ConsentEvent_Action", $"[Action] IN ({ComplianceVocabulary.Quoted(ComplianceVocabulary.ConsentActions)})");
                table.HasCheckConstraint("CK_ConsentEvent_Shape", ComplianceVocabulary.ConsentShapeCheck);
                table.HasCheckConstraint("CK_ConsentEvent_Actor", ComplianceVocabulary.ConsentActorCheck);
                table.HasCheckConstraint("CK_ConsentEvent_LedgerSeq", "[LedgerSeq] >= 1");

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_ConsentEvent_AppendOnly");
            });
            entity.HasKey(static consent => consent.Id).IsClustered(false);
            entity.HasIndex(static consent => new { consent.TenantId, consent.EmployeeId, consent.RecordedAtUtc, consent.Id })
                .HasDatabaseName("CIX_ConsentEvent")
                .IsUnique()
                .IsClustered();
            entity.HasOne<PrivacyNoticeVersion>()
                .WithMany()
                .HasForeignKey(static consent => new { consent.TenantId, consent.PrivacyNoticeVersionId })
                .HasPrincipalKey(static version => new { version.TenantId, version.Id })
                .HasConstraintName("FK_ConsentEvent_PrivacyNoticeVersion")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static consent => consent.Id).ValueGeneratedNever();
            entity.Property(static consent => consent.Purpose).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static consent => consent.Action).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static consent => consent.ContentSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static consent => consent.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-DpaAcceptance: append-only; one acceptance per version of the agreement and tenant, by the administrator who signs it.
    private static void ConfigureDpaAcceptance(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<DpaAcceptance>(entity =>
        {
            entity.ToTable("DpaAcceptance", static table =>
            {
                table.HasCheckConstraint("CK_DpaAcceptance_DpaVersion", "LEN([DpaVersion]) > 0");
                table.HasCheckConstraint("CK_DpaAcceptance_SignatoryName", "LEN([SignatoryName]) > 0");
                table.HasCheckConstraint("CK_DpaAcceptance_SignatoryRole", "LEN([SignatoryRole]) > 0");
                table.HasCheckConstraint(
                    "CK_DpaAcceptance_Actor",
                    $"[ActorKind] = '{ComplianceVocabulary.UserActor}' AND [ActorUserId] = [AcceptedByUserId]");

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_DpaAcceptance_AppendOnly");
            });
            entity.HasKey(static acceptance => acceptance.Id).IsClustered(false);
            entity.HasIndex(static acceptance => new { acceptance.TenantId, acceptance.DpaVersion })
                .HasDatabaseName("CIX_DpaAcceptance")
                .IsUnique()
                .IsClustered();

            entity.Property(static acceptance => acceptance.Id).ValueGeneratedNever();
            entity.Property(static acceptance => acceptance.DpaVersion).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static acceptance => acceptance.ContentSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static acceptance => acceptance.SignatoryName).HasMaxLength(SignatoryNameMaxLength);
            entity.Property(static acceptance => acceptance.SignatoryRole).HasMaxLength(SignatoryRoleMaxLength);
            entity.Property(static acceptance => acceptance.ActorKind).HasMaxLength(16).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-LegalHold (BLK-F1-033 part 33b-1): "mutable solo en estado", so content-immutable (db/security): only its status, its release and the Updated…
    // columns of [C] change. Clustered by tenant and placement (the list of the holds of a tenant, part 33d); 06's index serves IsHeldAsync (part 33c: the
    // active holds of the tenant). Its key with the tenant is what its categories refer to: a foreign key is checked without row-level security (MINOR of
    // #120). The check constraints come from the domain of part 33a-1 (LegalHolds.Check, DecideRelease) through RetentionVocabulary.
    // SUPUESTO: a check cannot see the old row, so going back from Released to Active (clearing the release) is refused by the domain (DecideRelease,
    // AlreadyReleased) and the writer of part 33d, not by the schema. SUPUESTO: two checks 06 does not spell out, a hold always names its subject
    // (never the empty id) and a hold of the tenant names its own tenant.
    private static void ConfigureLegalHold(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<LegalHoldRecord>(entity =>
        {
            entity.ToTable("LegalHold", static table =>
            {
                table.HasCheckConstraint("CK_LegalHold_ScopeType", RetentionVocabulary.ScopeTypeCheck);
                table.HasCheckConstraint("CK_LegalHold_ScopeId", RetentionVocabulary.ScopeIdCheck);
                table.HasCheckConstraint("CK_LegalHold_TenantScope", RetentionVocabulary.TenantScopeCheck);
                table.HasCheckConstraint("CK_LegalHold_Period", RetentionVocabulary.PeriodCheck);
                table.HasCheckConstraint("CK_LegalHold_CaseReference", RetentionVocabulary.CaseReferenceCheck);
                table.HasCheckConstraint("CK_LegalHold_Reason", RetentionVocabulary.ReasonCheck);
                table.HasCheckConstraint("CK_LegalHold_Status", RetentionVocabulary.HoldStatusCheck);
                table.HasCheckConstraint("CK_LegalHold_Release", RetentionVocabulary.ReleaseCheck);

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it releases a hold.
                table.HasTrigger("TR_LegalHold_ContentImmutable");
            });

            entity.HasKey(static hold => hold.Id).IsClustered(false);
            entity.HasIndex(static hold => new { hold.TenantId, hold.PlacedAtUtc, hold.Id })
                .HasDatabaseName("CIX_LegalHold")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static hold => new { hold.TenantId, hold.Status, hold.ScopeType, hold.ScopeId })
                .HasDatabaseName("IX_LegalHold_TenantId_Status_ScopeType_ScopeId");
            entity.HasAlternateKey(static hold => new { hold.TenantId, hold.Id }).HasName("UQ_LegalHold_TenantId_Id");

            entity.Property(static hold => hold.Id).ValueGeneratedNever();
            entity.Property(static hold => hold.ScopeType).HasMaxLength(RetentionVocabulary.ScopeTypeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static hold => hold.CaseReference).HasMaxLength(RetentionVocabulary.CaseReferenceLength);
            entity.Property(static hold => hold.Reason).HasMaxLength(RetentionVocabulary.ReasonLength);
            entity.Property(static hold => hold.Status).HasMaxLength(RetentionVocabulary.StatusLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static hold => hold.ReleaseReason).HasMaxLength(RetentionVocabulary.ReasonLength);
            entity.Property(static hold => hold.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static hold => hold.RowVersion).IsRowVersion();
        });

    // SUPUESTO: the categories of a legal hold (D56; 06 has no column for them, note of BLK-F1-033 §6) are a child table: one row per category, the
    // categories of a hold together. Append-only (db/security): they are written with their hold and never change. "At least one" spans rows, so no check
    // constraint can hold it: the domain refuses a draft without categories (LegalHolds.Check) and part 33d writes the hold and its categories in one
    // transaction.
    private static void ConfigureLegalHoldCategory(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<LegalHoldCategory>(entity =>
        {
            entity.ToTable("LegalHoldCategory", static table =>
            {
                table.HasCheckConstraint("CK_LegalHoldCategory_DataCategory", RetentionVocabulary.DataCategoryCheck);

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_LegalHoldCategory_AppendOnly");
            });

            entity.HasKey(static category => new { category.TenantId, category.LegalHoldId, category.DataCategory }).HasName("PK_LegalHoldCategory").IsClustered();
            entity.HasOne<LegalHoldRecord>()
                .WithMany()
                .HasForeignKey(static category => new { category.TenantId, category.LegalHoldId })
                .HasPrincipalKey(static hold => new { hold.TenantId, hold.Id })
                .HasConstraintName("FK_LegalHoldCategory_LegalHold")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static category => category.DataCategory)
                .HasMaxLength(RetentionVocabulary.DataCategoryLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
        });

    // 06 ENT-RetentionRun: one per tenant and day (06's UQ, clustered). Content-immutable (db/security): its status, its end and its summary change as it
    // moves. Its key with the tenant is what its purge log refers to.
    private static void ConfigureRetentionRun(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RetentionRun>(entity =>
        {
            entity.ToTable("RetentionRun", static table =>
            {
                table.HasCheckConstraint("CK_RetentionRun_Status", RetentionVocabulary.RunStatusCheck);
                table.HasCheckConstraint("CK_RetentionRun_Completed", RetentionVocabulary.RunCompletedCheck);
                table.HasCheckConstraint("CK_RetentionRun_SummaryJson", RetentionVocabulary.SummaryJsonCheck);

                // The protection of a content-immutable table (db/security, 06 §5.1).
                table.HasTrigger("TR_RetentionRun_ContentImmutable");
            });

            entity.HasKey(static run => run.Id).IsClustered(false);
            entity.HasIndex(static run => new { run.TenantId, run.RunDate })
                .HasDatabaseName("CIX_RetentionRun")
                .IsUnique()
                .IsClustered();
            entity.HasAlternateKey(static run => new { run.TenantId, run.Id }).HasName("UQ_RetentionRun_TenantId_Id");

            entity.Property(static run => run.Id).ValueGeneratedNever();
            entity.Property(static run => run.Status).HasMaxLength(RetentionVocabulary.StatusLength).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // SUPUESTO (note of BLK-F1-033 §4, SUPUESTO 6): besides the columns of 06, ArcoRequestId, a nullable RetentionRunId (exactly one of the two) and
    // ItemsSha256 NOT NULL, all from the start, so no later part adds a NOT NULL column to an append-only table.
    // 06 ENT-PurgeLogEntry: append-only of limited life (db/security: retentionDelete, R-AUD), a bigint identity as 06 gives it. Clustered by tenant and id,
    // so the entries of a tenant are read in the order they were written (the purges applied again after a restore, PRV-026); the entries of a run and of an
    // ARCO request each have their index. The entry of a run hangs from the run of its tenant, and the one of an ARCO request from the request of its tenant
    // (part 33b-2).
    private static void ConfigurePurgeLogEntry(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PurgeLogEntry>(entity =>
        {
            entity.ToTable("PurgeLogEntry", static table =>
            {
                table.HasCheckConstraint("CK_PurgeLogEntry_Origin", RetentionVocabulary.OriginCheck);
                table.HasCheckConstraint("CK_PurgeLogEntry_DataCategory", RetentionVocabulary.DataCategoryCheck);
                table.HasCheckConstraint("CK_PurgeLogEntry_Store", RetentionVocabulary.StoreCheck);
                table.HasCheckConstraint("CK_PurgeLogEntry_Action", RetentionVocabulary.ActionCheck);
                table.HasCheckConstraint("CK_PurgeLogEntry_ItemCount", RetentionVocabulary.ItemCountCheck);

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_PurgeLogEntry_AppendOnly");
            });

            entity.HasKey(static entry => entry.Id).HasName("PK_PurgeLogEntry").IsClustered(false);
            entity.Property(static entry => entry.Id).UseIdentityColumn();
            entity.HasIndex(static entry => new { entry.TenantId, entry.Id })
                .HasDatabaseName("CIX_PurgeLogEntry")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static entry => new { entry.TenantId, entry.RetentionRunId })
                .HasDatabaseName("IX_PurgeLogEntry_TenantId_RetentionRunId")
                .HasFilter("[RetentionRunId] IS NOT NULL");
            entity.HasIndex(static entry => new { entry.TenantId, entry.ArcoRequestId })
                .HasDatabaseName("IX_PurgeLogEntry_TenantId_ArcoRequestId")
                .HasFilter("[ArcoRequestId] IS NOT NULL");
            entity.HasOne<RetentionRun>()
                .WithMany()
                .HasForeignKey(static entry => new { entry.TenantId, entry.RetentionRunId })
                .HasPrincipalKey(static run => new { run.TenantId, run.Id })
                .HasConstraintName("FK_PurgeLogEntry_RetentionRun")
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne<ArcoRequestRecord>()
                .WithMany()
                .HasForeignKey(static entry => new { entry.TenantId, entry.ArcoRequestId })
                .HasPrincipalKey(static request => new { request.TenantId, request.Id })
                .HasConstraintName("FK_PurgeLogEntry_ArcoRequest")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static entry => entry.DataCategory).HasMaxLength(RetentionVocabulary.DataCategoryLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.Store).HasMaxLength(RetentionVocabulary.StoreLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.Action).HasMaxLength(RetentionVocabulary.ActionLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.ItemsSha256).HasMaxLength(HashLength).IsFixedLength();
        });

    // 06 ENT-ArcoRequest (BLK-F1-033 part 33b-2). SUPUESTO: content-immutable (db/security) rather than 06's "mutable": what arrived, who received it, its
    // folio, its receipt and its day to forward never change; its status, the instants of its acts, its terms in force, its answer, its closing, the reason of
    // its extension and its note (both SUP, cleared when they are dissociated), its export and the Updated… columns of [C] do. Clustered by tenant and folio
    // number (the inbox of a tenant, part 33f); 06's UQ on the folio; the index of the deadlines (ArcoDeadlineJob, part 33g: the open requests of a tenant by
    // their term) and the one of the requests of a worker (the portal, part 33e-2). Its key with the tenant is what its events, its resolution and the purge
    // log refer to: a foreign key is checked without row-level security (MINOR of #120). The check constraints come from the domain of part 33a-2 through
    // ArcoVocabulary. SUPUESTO: without 06's LegalExceptionCode: the exception of the law to a cancellation is decided per category, so it lives in the grounds
    // of the resolution (ArcoGround.LegalObligation), not in one code of the request. SUPUESTO: a check cannot see the old row, so a step back (from a
    // closed status to an open one) is refused by the domain (ArcoMachine) and the writer of part 33e, not by the schema.
    private static void ConfigureArcoRequest(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ArcoRequestRecord>(entity =>
        {
            entity.ToTable("ArcoRequest", static table =>
            {
                table.HasCheckConstraint("CK_ArcoRequest_FolioNumber", ArcoVocabulary.FolioNumberCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Folio", ArcoVocabulary.FolioCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Kind", ArcoVocabulary.KindCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Controller", ArcoVocabulary.ControllerCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Intake", ArcoVocabulary.IntakeCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Channel", ArcoVocabulary.ChannelCheck);
                table.HasCheckConstraint("CK_ArcoRequest_ChannelOfIntake", ArcoVocabulary.ChannelOfIntakeCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Portal", ArcoVocabulary.PortalCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Status", ArcoVocabulary.StatusCheck);
                table.HasCheckConstraint("CK_ArcoRequest_ReceivedDate", ArcoVocabulary.ReceivedDateCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Deadlines", ArcoVocabulary.DeadlinesCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Forward", ArcoVocabulary.ForwardCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Order", ArcoVocabulary.OrderCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Extension", ArcoVocabulary.ExtensionCheck);
                table.HasCheckConstraint("CK_ArcoRequest_ExtensionReason", ArcoVocabulary.ExtensionReasonCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Answer", ArcoVocabulary.AnswerCheck);
                table.HasCheckConstraint("CK_ArcoRequest_OutcomeCode", ArcoVocabulary.OutcomeCodeCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Rejection", ArcoVocabulary.RejectionCheck);
                table.HasCheckConstraint("CK_ArcoRequest_RejectionReasonCode", ArcoVocabulary.RejectionReasonCodeCheck);
                table.HasCheckConstraint("CK_ArcoRequest_Closed", ArcoVocabulary.ClosedCheck);
                table.HasCheckConstraint("CK_ArcoRequest_RequestNoteText", ArcoVocabulary.RequestNoteTextCheck);

                // The protection of a content-immutable table (db/security, 06 §5.1): EF must not use OUTPUT without INTO when it records an act.
                table.HasTrigger("TR_ArcoRequest_ContentImmutable");
            });

            entity.HasKey(static request => request.Id).IsClustered(false);
            entity.HasIndex(static request => new { request.TenantId, request.FolioNumber })
                .HasDatabaseName("CIX_ArcoRequest")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static request => new { request.TenantId, request.Folio }).HasDatabaseName("UQ_ArcoRequest_TenantId_Folio").IsUnique();
            entity.HasIndex(static request => new { request.TenantId, request.Status, request.ResponseDueDate })
                .HasDatabaseName("IX_ArcoRequest_TenantId_Status_ResponseDueDate");
            entity.HasIndex(static request => new { request.TenantId, request.SubjectEmployeeId })
                .HasDatabaseName("IX_ArcoRequest_TenantId_SubjectEmployeeId")
                .HasFilter("[SubjectEmployeeId] IS NOT NULL");
            entity.HasAlternateKey(static request => new { request.TenantId, request.Id }).HasName("UQ_ArcoRequest_TenantId_Id");

            entity.Property(static request => request.Id).ValueGeneratedNever();
            entity.Property(static request => request.FolioNumber).ValueGeneratedNever();
            entity.Property(static request => request.Folio).HasMaxLength(ArcoVocabulary.FolioLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.Kind).HasMaxLength(ArcoVocabulary.KindLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.Controller).HasMaxLength(ArcoVocabulary.ControllerLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.Intake).HasMaxLength(ArcoVocabulary.IntakeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.Channel).HasMaxLength(ArcoVocabulary.ChannelLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.Status).HasMaxLength(ArcoVocabulary.StatusLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.ExtensionReason).HasMaxLength(ArcoVocabulary.ExtensionReasonLength);
            entity.Property(static request => request.OutcomeCode).HasMaxLength(ArcoVocabulary.CodeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.RejectionReasonCode).HasMaxLength(ArcoVocabulary.CodeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static request => request.RequestNoteText).HasMaxLength(ArcoVocabulary.RequestNoteTextLength);
            entity.Property(static request => request.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(static request => request.RowVersion).IsRowVersion();
        });

    // 06 compl.ArcoRequestEvent: append-only (06 §5.1), with the block [E]. Clustered by tenant, request and instant, so the life of a request is read in
    // order. Each act at most once in a request (the UQ): the machine has no cycle, and its one loop, the forward, happens once (ArcoRefusal.AlreadyForwarded).
    // SUPUESTO: without 06's Comment (SUP), whose one use, the reason of the extension, lives in the request (ArcoRequest.ExtensionReason).
    private static void ConfigureArcoRequestEvent(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ArcoRequestEventRecord>(entity =>
        {
            entity.ToTable("ArcoRequestEvent", static table =>
            {
                table.HasCheckConstraint("CK_ArcoRequestEvent_Act", ArcoVocabulary.ActCheck);
                table.HasCheckConstraint("CK_ArcoRequestEvent_FromStatus", ArcoVocabulary.FromStatusCheck);
                table.HasCheckConstraint("CK_ArcoRequestEvent_ToStatus", ArcoVocabulary.ToStatusCheck);
                table.HasCheckConstraint("CK_ArcoRequestEvent_ActedAs", ArcoVocabulary.ActedAsCheck);
                table.HasCheckConstraint("CK_ArcoRequestEvent_Transition", ArcoVocabulary.TransitionCheck);
                table.HasCheckConstraint("CK_ArcoRequestEvent_ActorKind", ArcoVocabulary.ActorKindCheck);
                table.HasCheckConstraint("CK_ArcoRequestEvent_Actor", ArcoVocabulary.ActorCheck);

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_ArcoRequestEvent_AppendOnly");
            });

            entity.HasKey(static change => change.Id).IsClustered(false);
            entity.HasIndex(static change => new { change.TenantId, change.ArcoRequestId, change.RecordedAtUtc, change.Id })
                .HasDatabaseName("CIX_ArcoRequestEvent")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static change => new { change.TenantId, change.ArcoRequestId, change.Act })
                .HasDatabaseName("UQ_ArcoRequestEvent_TenantId_ArcoRequestId_Act")
                .IsUnique();
            entity.HasOne<ArcoRequestRecord>()
                .WithMany()
                .HasForeignKey(static change => new { change.TenantId, change.ArcoRequestId })
                .HasPrincipalKey(static request => new { request.TenantId, request.Id })
                .HasConstraintName("FK_ArcoRequestEvent_ArcoRequest")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static change => change.Id).ValueGeneratedNever();
            entity.Property(static change => change.Act).HasMaxLength(ArcoVocabulary.ActLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.FromStatus).HasMaxLength(ArcoVocabulary.StatusLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.ToStatus).HasMaxLength(ArcoVocabulary.StatusLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.ActedAs).HasMaxLength(ArcoVocabulary.PartLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static change => change.ActorKind).HasMaxLength(ArcoVocabulary.ActorKindLength).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // SUPUESTO (06 has no entity for it; note of BLK-F1-033 §6): the authorized resolution of a request (D56), append-only (06 §5.1), one per request: its key
    // is the request, so a second answer is refused by the key too (07: "primera resolución gana"). Its canonical content and its SHA-256 (part 33a-2): the
    // runs of the tool refer to it by request and hash, so they execute exactly what was authorized. The schema does not recompute the hash (its JSON in SQL is
    // not JCS): the writer of part 33e computes it and the verifier of part 33h checks it.
    private static void ConfigureArcoResolution(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ArcoResolutionRecord>(entity =>
        {
            entity.ToTable("ArcoResolution", static table =>
            {
                table.HasCheckConstraint("CK_ArcoResolution_CanonicalVersion", ArcoVocabulary.CanonicalVersionCheck);
                table.HasCheckConstraint("CK_ArcoResolution_OutcomeCode", ArcoVocabulary.ResolutionOutcomeCheck);
                table.HasCheckConstraint("CK_ArcoResolution_CanonicalJson", ArcoVocabulary.CanonicalJsonCheck);

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_ArcoResolution_AppendOnly");
            });

            entity.HasKey(static resolution => new { resolution.TenantId, resolution.ArcoRequestId }).HasName("PK_ArcoResolution").IsClustered();
            entity.HasAlternateKey(static resolution => new { resolution.TenantId, resolution.ArcoRequestId, resolution.ResolutionSha256 })
                .HasName("UQ_ArcoResolution_TenantId_ArcoRequestId_ResolutionSha256");
            entity.HasOne<ArcoRequestRecord>()
                .WithMany()
                .HasForeignKey(static resolution => new { resolution.TenantId, resolution.ArcoRequestId })
                .HasPrincipalKey(static request => new { request.TenantId, request.Id })
                .HasConstraintName("FK_ArcoResolution_ArcoRequest")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static resolution => resolution.OutcomeCode).HasMaxLength(ArcoVocabulary.CodeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static resolution => resolution.ResolutionSha256).HasMaxLength(HashLength).IsFixedLength();
        });

    // SUPUESTO (06 has no entity for it; note of BLK-F1-033 §6): the runs of `jornada-admin arco …` (08 §4.10, part 33h), append-only (06 §5.1), written once
    // when a run ends. Clustered by tenant, request and start. Each one names the resolution it executes by its hash (the foreign key), one measure and one
    // category; an execution (not a simulation) of a measure on a category happens once per request (the filtered UQ), so the tool is idempotent.
    private static void ConfigureArcoCommandRun(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ArcoCommandRun>(entity =>
        {
            entity.ToTable("ArcoCommandRun", static table =>
            {
                table.HasCheckConstraint("CK_ArcoCommandRun_Measure", ArcoVocabulary.MeasureCheck);
                table.HasCheckConstraint("CK_ArcoCommandRun_DataCategory", RetentionVocabulary.DataCategoryCheck);
                table.HasCheckConstraint("CK_ArcoCommandRun_MeasureOfCategory", ArcoVocabulary.MeasureOfCategoryCheck);
                table.HasCheckConstraint("CK_ArcoCommandRun_Completed", ArcoVocabulary.RunCompletedCheck);
                table.HasCheckConstraint("CK_ArcoCommandRun_Counts", ArcoVocabulary.CountsCheck);

                // The protection of an append-only table (db/security, 06 §5.1).
                table.HasTrigger("TR_ArcoCommandRun_AppendOnly");
            });

            entity.HasKey(static run => run.Id).IsClustered(false);
            entity.HasIndex(static run => new { run.TenantId, run.ArcoRequestId, run.StartedAtUtc, run.Id })
                .HasDatabaseName("CIX_ArcoCommandRun")
                .IsUnique()
                .IsClustered();
            entity.HasIndex(static run => new { run.TenantId, run.ArcoRequestId, run.Measure, run.DataCategory })
                .HasDatabaseName("UQ_ArcoCommandRun_Execution")
                .IsUnique()
                .HasFilter("[IsDryRun] = 0");
            entity.HasIndex(static run => new { run.TenantId, run.ArcoRequestId, run.ResolutionSha256 })
                .HasDatabaseName("IX_ArcoCommandRun_TenantId_ArcoRequestId_ResolutionSha256");
            entity.HasOne<ArcoResolutionRecord>()
                .WithMany()
                .HasForeignKey(static run => new { run.TenantId, run.ArcoRequestId, run.ResolutionSha256 })
                .HasPrincipalKey(static resolution => new { resolution.TenantId, resolution.ArcoRequestId, resolution.ResolutionSha256 })
                .HasConstraintName("FK_ArcoCommandRun_ArcoResolution")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static run => run.Id).ValueGeneratedNever();
            entity.Property(static run => run.ResolutionSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static run => run.Measure).HasMaxLength(ArcoVocabulary.MeasureLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static run => run.DataCategory).HasMaxLength(RetentionVocabulary.DataCategoryLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static run => run.OutputSha256).HasMaxLength(HashLength).IsFixedLength();
        });

    // The length of a SHA-256 hash or an HMAC, the type of every hash column (06: b32).
    private const int HashLength = 32;

    // Binary collation: the names are compared exactly, as the chain does.
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    // The longest checklist of sections, a JSON array of their keys (NRM-015 has nine, PRV-004 six).
    private const int SectionsChecklistMaxLength = 2000;
}
