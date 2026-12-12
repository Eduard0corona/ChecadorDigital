using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// The context of the <c>integ</c> schema (06 §10.3), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: the chain of each
/// worker (<c>integ.ChainHead</c>, <c>integ.LedgerEntry</c>), the head of the audit log of each tenant (<c>integ.AuditChainHead</c>) and the daily anchor
/// of each tenant with the root of each employer (<c>integ.DailyAnchor</c>, <c>integ.DailyMerkleRoot</c>). Over the shared connection of the scope it joins
/// the transaction of the command that records the fact or does the audited action (05 §3.5).
/// </summary>
internal sealed class IntegrityDbContext(DbContextOptions<IntegrityDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    /// <summary>The length of a SHA-256 hash, the type of every hash column (06: <c>b32</c>).</summary>
    internal const int HashLength = 32;

    /// <summary>The largest canonical entry (06: <c>vb(4000)</c>).</summary>
    internal const int MaxEntryBytes = 4000;

    internal DbSet<ChainHead> ChainHeads => Set<ChainHead>();

    internal DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    internal DbSet<AuditChainHead> AuditChainHeads => Set<AuditChainHead>();

    internal DbSet<DailyAnchor> DailyAnchors => Set<DailyAnchor>();

    internal DbSet<DailyMerkleRoot> DailyMerkleRoots => Set<DailyMerkleRoot>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(IntegrityModule.Schema);

        modelBuilder.Entity<ChainHead>(entity =>
        {
            entity.ToTable("ChainHead", static table =>
            {
                table.HasCheckConstraint("CK_ChainHead_LastSeq", "[LastSeq] >= 0");

                // The protection of a content-immutable table (db/security, 06 §5.2): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_ChainHead_ContentImmutable");
            });
            entity.HasKey(static head => new { head.TenantId, head.EmployeeId }).HasName("PK_ChainHead").IsClustered().HasFillFactor(90);
            entity.Property(static head => head.LastEntryHash).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static head => head.GenesisHash).HasMaxLength(HashLength).IsFixedLength();
        });

        modelBuilder.Entity<LedgerEntry>(entity =>
        {
            entity.ToTable("LedgerEntry", static table =>
            {
                table.HasCheckConstraint("CK_LedgerEntry_Seq", "[Seq] >= 1");
                table.HasCheckConstraint(
                    "CK_LedgerEntry_EntryType", $"[EntryType] IN ({string.Join(", ", LedgerEntryTypes.V1.Select(static type => $"'{type}'"))})");
                table.HasCheckConstraint("CK_LedgerEntry_Bytes", $"DATALENGTH([CanonicalBytes]) BETWEEN 2 AND {MaxEntryBytes}");

                // The protection of an append-only table (db/security, 06 §5.2).
                table.HasTrigger("TR_LedgerEntry_AppendOnly");
            });

            // 05 §5.5: the clustered unique key (TenantId, EmployeeId, Seq) makes a fork impossible. PAGE compression in the migration (EF has no API for
            // the compression of a key).
            entity.HasKey(static entry => new { entry.TenantId, entry.EmployeeId, entry.Seq }).HasName("PK_LedgerEntry").IsClustered().HasFillFactor(90);
            entity.HasOne<ChainHead>()
                .WithMany()
                .HasForeignKey(static entry => new { entry.TenantId, entry.EmployeeId })
                .HasConstraintName("FK_LedgerEntry_ChainHead")
                .OnDelete(DeleteBehavior.NoAction);

            // The leaves of the daily anchor (05 §5.6). OPTIMIZE_FOR_SEQUENTIAL_KEY in the migration (EF has no API for it).
            entity.HasIndex(static entry => new { entry.TenantId, entry.RecordedAtUtc })
                .HasDatabaseName("IX_LedgerEntry_TenantId_RecordedAtUtc")
                .IncludeProperties(static entry => new { entry.EmployeeId, entry.EmployerId, entry.Seq, entry.EntryHash })
                .UseDataCompression(DataCompressionType.Page);

            // One fact, one entry: the retry of a fact gives back its entry (06 ENT-LedgerEntry).
            entity.HasIndex(static entry => new { entry.TenantId, entry.EntryType, entry.SourceId })
                .HasDatabaseName("UQ_LedgerEntry_TenantId_EntryType_SourceId")
                .IsUnique()
                .UseDataCompression(DataCompressionType.Page);

            entity.Property(static entry => entry.Seq).ValueGeneratedNever();
            entity.Property(static entry => entry.EntryType).HasMaxLength(32).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static entry => entry.CanonicalBytes).HasMaxLength(MaxEntryBytes);
            entity.Property(static entry => entry.PrevHash).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static entry => entry.EntryHash).HasMaxLength(HashLength).IsFixedLength();
        });

        // 06 ENT-AuditChainHead: one row per tenant, updated in place (fixed-length columns), so the default fill factor.
        modelBuilder.Entity<AuditChainHead>(entity =>
        {
            entity.ToTable("AuditChainHead", static table =>
            {
                table.HasCheckConstraint("CK_AuditChainHead_LastSeq", "[LastSeq] >= 0");

                // The protection of a content-immutable table (db/security, 06 §5.2): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_AuditChainHead_ContentImmutable");
            });
            entity.HasKey(static head => head.TenantId).HasName("PK_AuditChainHead").IsClustered();
            entity.Property(static head => head.LastEntryHash).HasMaxLength(HashLength).IsFixedLength();
        });

        // 06 ENT-DailyAnchor: one row per tenant and UTC day. Each day the row of every tenant lands at the end of the range of its tenant, inside the
        // index, so a little room on each page. Only the verification changes, in place (a fixed-length column, and a status one byte longer at most).
        modelBuilder.Entity<DailyAnchor>(entity =>
        {
            entity.ToTable("DailyAnchor", static table =>
            {
                table.HasCheckConstraint(
                    "CK_DailyAnchor_VerificationStatus",
                    $"[VerificationStatus] IN ({string.Join(", ", AnchorVerificationStatuses.All.Select(static status => $"'{status}'"))})");

                // A verified anchor says when; a pending one has not been compared yet.
                table.HasCheckConstraint(
                    "CK_DailyAnchor_Verified",
                    $"([VerificationStatus] = '{AnchorVerificationStatuses.Pending}' AND [VerifiedAtUtc] IS NULL) OR "
                    + $"([VerificationStatus] <> '{AnchorVerificationStatuses.Pending}' AND [VerifiedAtUtc] IS NOT NULL)");
                table.HasCheckConstraint("CK_DailyAnchor_AuditSeq", "[AuditSeq] >= 0");
                table.HasCheckConstraint("CK_DailyAnchor_LeafTotal", "[LeafTotal] >= 0");

                // The path of 05 §5.6, exactly: a row never points at the blob of another tenant or of another day (the verification reads that blob).
                table.HasCheckConstraint("CK_DailyAnchor_BlobPath", $"DATALENGTH([BlobPath]) = {AnchorBlobPathLength} AND [BlobPath] = {AnchorDayPrefix} + '/anchor.json'");

                // The protection of a content-immutable table (db/security, 06 §5.2): EF must not use OUTPUT without INTO in its statements.
                table.HasTrigger("TR_DailyAnchor_ContentImmutable");
            });
            entity.HasKey(static anchor => new { anchor.TenantId, anchor.AnchorDate }).HasName("PK_DailyAnchor").IsClustered().HasFillFactor(90);
            entity.Property(static anchor => anchor.AnchorSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static anchor => anchor.PrevAnchorSha256).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static anchor => anchor.TenantRoot).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static anchor => anchor.AuditEntryHash).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static anchor => anchor.BlobPath).HasMaxLength(200).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static anchor => anchor.BlobVersionId).HasMaxLength(64).IsUnicode(false);
            entity.Property(static anchor => anchor.BlobETag).HasMaxLength(64).IsUnicode(false);
            entity.Property(static anchor => anchor.Generator).HasMaxLength(48).IsUnicode(false);
            entity.Property(static anchor => anchor.VerificationStatus)
                .HasMaxLength(16)
                .IsUnicode(false)
                .UseCollation(BinaryCollation)
                .HasDefaultValue(AnchorVerificationStatuses.Pending, "DF_DailyAnchor_VerificationStatus");
        });

        // 06 ENT-DailyMerkleRoot: append-only, written with its anchor in the same transaction (06 §10.3).
        modelBuilder.Entity<DailyMerkleRoot>(entity =>
        {
            entity.ToTable("DailyMerkleRoot", static table =>
            {
                table.HasCheckConstraint("CK_DailyMerkleRoot_LeafCount", "[LeafCount] >= 0");
                table.HasCheckConstraint(
                    "CK_DailyMerkleRoot_LeavesBlobPath",
                    $"DATALENGTH([LeavesBlobPath]) = {LeavesBlobPathLength} AND [LeavesBlobPath] = {AnchorDayPrefix} + '/leaves/' + LOWER(CONVERT(char(36), [EmployerId])) + '.jsonl.gz'");

                // The protection of an append-only table (db/security, 06 §5.2).
                table.HasTrigger("TR_DailyMerkleRoot_AppendOnly");
            });
            entity.HasKey(static root => new { root.TenantId, root.AnchorDate, root.EmployerId }).HasName("PK_DailyMerkleRoot").IsClustered().HasFillFactor(90);

            // With the tenant in the key, a root never hangs from the anchor of another tenant.
            entity.HasOne<DailyAnchor>()
                .WithMany()
                .HasForeignKey(static root => new { root.TenantId, root.AnchorDate })
                .HasConstraintName("FK_DailyMerkleRoot_DailyAnchor")
                .OnDelete(DeleteBehavior.NoAction);
            entity.Property(static root => root.MerkleRoot).HasMaxLength(HashLength).IsFixedLength();
            entity.Property(static root => root.LeavesBlobPath).HasMaxLength(200).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static root => root.LeavesSha256).HasMaxLength(HashLength).IsFixedLength();
        });
    }

    // Binary collation: the types are compared exactly, as the chain does ('punchrecorded' is not 'PunchRecorded').
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    // anchors/v1/{tenantId}/{yyyy}/{MM}/{dd} of a row (05 §5.6): style 111 of CONVERT writes a date as yyyy/MM/dd.
    private const string AnchorDayPrefix = "'anchors/v1/' + LOWER(CONVERT(char(36), [TenantId])) + '/' + CONVERT(char(10), [AnchorDate], 111)";

    // 11 + 36 + 1 + 10 characters of the prefix, then "/anchor.json" (12) or "/leaves/" (8), an id (36) and ".jsonl.gz" (9).
    private const int AnchorBlobPathLength = 70;

    private const int LeavesBlobPathLength = 111;
}
