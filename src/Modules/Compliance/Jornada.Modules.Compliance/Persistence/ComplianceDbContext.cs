using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// The context of the <c>compl</c> schema (06 §3.4), with the tenant filter and row-level security of <see cref="TenantDbContext"/>: the data keys of the
/// envelope encryption (06 ENT-TenantDataKey, BLK-F1-002 part 2c), on a connection of its own, and the audit log (06 ENT-AuditEntry,
/// ENT-AuditEntryNetwork, BLK-F1-003 part 3c-2b), over the shared connection of the scope in the transaction of the audited command.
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

    internal DbSet<TenantDataKey> TenantDataKeys => Set<TenantDataKey>();

    internal DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    internal DbSet<AuditEntryNetwork> AuditEntryNetworks => Set<AuditEntryNetwork>();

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

            // RNF-023: the query of 30 days; and the history of one entity.
            entity.HasIndex(static entry => new { entry.TenantId, entry.OccurredAtUtc }).HasDatabaseName("IX_AuditEntry_TenantId_OccurredAtUtc");
            entity.HasIndex(static entry => new { entry.TenantId, entry.EntityType, entry.EntityId }).HasDatabaseName("IX_AuditEntry_TenantId_EntityType_EntityId");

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
    }

    // The length of a SHA-256 hash or an HMAC, the type of every hash column (06: b32).
    private const int HashLength = 32;

    // Binary collation: the names are compared exactly, as the chain does.
    private const string BinaryCollation = "Latin1_General_100_BIN2";
}
