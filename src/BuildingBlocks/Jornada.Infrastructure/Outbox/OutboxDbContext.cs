using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The model of the <c>outbox</c> schema (06 §3.12, ADR-011): <c>outbox.OutboxMessage</c> and <c>outbox.InboxMessage</c>. It exists for the migrations of
/// the schema (06 §9.1: one context per schema, with its own migrations history); the writes and the dispatch go through <see cref="OutboxReader"/> and
/// <see cref="InboxReader"/> on the connection and the transaction of the unit of work, because the dispatch needs <c>UPDLOCK, READPAST</c>.
/// </summary>
/// <remarks>
/// Not a <c>TenantDbContext</c>: the schema is exempt from row-level security (06 §4.2) and its tables hold only ids and metadata, never personal data. The
/// dispatcher reads the messages of every tenant and opens the tenant of each one before running its handlers.
/// </remarks>
public sealed class OutboxDbContext(DbContextOptions<OutboxDbContext> options) : DbContext(options)
{
    /// <summary>The schema of the outbox and the inbox.</summary>
    public const string Schema = "outbox";

    internal DbSet<OutboxMessageRow> Messages => Set<OutboxMessageRow>();

    internal DbSet<InboxMessageRow> Inbox => Set<InboxMessageRow>();

    /// <inheritdoc />
    /// <summary>Every instant is <c>datetime2(3)</c> UTC (06 §1, the <c>dt</c> of 06 §3.12).</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTime>().HavePrecision(3);
        configurationBuilder.Properties<DateTime?>().HavePrecision(3);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<OutboxMessageRow>(entity =>
        {
            entity.ToTable("OutboxMessage", table => table.HasCheckConstraint("CK_OutboxMessage_PayloadJson", "ISJSON([PayloadJson]) = 1"));
            entity.HasKey(message => message.Id).IsClustered();
            entity.Property(message => message.Id).UseIdentityColumn();
            entity.HasIndex(message => message.MessageId).IsUnique();
            entity.Property(message => message.Type).HasMaxLength(128).IsUnicode(false);
            entity.Property(message => message.PayloadJson);
            entity.Property(message => message.LastError).HasMaxLength(1000);
            entity.HasIndex(message => new { message.AvailableAtUtc, message.Id })
                .HasDatabaseName("IX_OutboxMessage_Pending")
                .HasFilter("[ProcessedAtUtc] IS NULL");
        });

        modelBuilder.Entity<InboxMessageRow>(entity =>
        {
            entity.ToTable("InboxMessage");
            entity.HasKey(inbox => new { inbox.MessageId, inbox.Handler });
            entity.Property(inbox => inbox.Handler).HasMaxLength(200).IsUnicode(false);
        });
    }
}

/// <summary>A row of <c>outbox.OutboxMessage</c> (06 §3.12).</summary>
internal sealed class OutboxMessageRow
{
    public long Id { get; set; }

    public Guid MessageId { get; set; }

    public Guid TenantId { get; set; }

    public string Type { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = "{}";

    public DateTime OccurredAtUtc { get; set; }

    public DateTime AvailableAtUtc { get; set; }

    public DateTime? ProcessedAtUtc { get; set; }

    public short Attempts { get; set; }

    public string? LastError { get; set; }
}

/// <summary>A row of <c>outbox.InboxMessage</c>: one handler has processed one message (06 §3.12).</summary>
internal sealed class InboxMessageRow
{
    public Guid MessageId { get; set; }

    public string Handler { get; set; } = string.Empty;

    public DateTime ProcessedAtUtc { get; set; }
}
