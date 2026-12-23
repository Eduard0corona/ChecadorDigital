using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Notifications.Persistence;

/// <summary>
/// The context of the <c>notif</c> schema (06 §3.9; BLK-F1-021 part 21b), with the tenant filter and row-level security of <see cref="TenantDbContext"/>:
/// the notifications of each recipient and their deliveries by push and e-mail. The push tokens (<c>notif.DeviceToken</c>) arrive with part 21h, and the
/// preferences (<c>notif.NotificationPreference</c>) with BLK-F2-007.
/// </summary>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, ITenantContext tenantContext, UnitOfWorkConnection? unitOfWork = null)
    : TenantDbContext(options, tenantContext, unitOfWork)
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    internal DbSet<Notification> Notifications => Set<Notification>();

    internal DbSet<NotificationDelivery> Deliveries => Set<NotificationDelivery>();

    internal DbSet<MissingPunchEscalationNotice> EscalationNotices => Set<MissingPunchEscalationNotice>();

    internal DbSet<MissingPunchReconciliation> Reconciliations => Set<MissingPunchReconciliation>();

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(NotificationsModule.Schema);
        ConfigureNotification(modelBuilder);
        ConfigureNotificationDelivery(modelBuilder);
        ConfigureMissingPunchEscalationNotice(modelBuilder);
        ConfigureMissingPunchReconciliation(modelBuilder);
    }

    // 06 ENT-Notification: clustered by recipient, newest first (06's index with the id, for the list of 07 GET /me/notifications in a stable order, and the
    // unread count of RF-NOT-002 CA1 reads the same range). Its key with the tenant is what its deliveries refer to: a foreign key is checked without
    // row-level security (MINOR of #120).
    private static void ConfigureNotification(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.ToTable("Notification", static table =>
            {
                table.HasCheckConstraint("CK_Notification_EventCode", NotificationsVocabulary.EventCodeCheck);
                table.HasCheckConstraint("CK_Notification_TitleKey", NotificationsVocabulary.TitleKeyCheck);
                table.HasCheckConstraint("CK_Notification_IsCritical", NotificationsVocabulary.IsCriticalCheck);
                table.HasCheckConstraint("CK_Notification_Subject", NotificationsVocabulary.SubjectCheck);
                table.HasCheckConstraint("CK_Notification_PayloadJson", "ISJSON([PayloadJson], OBJECT) = 1");
                table.HasCheckConstraint("CK_Notification_DeepLink", NotificationsVocabulary.DeepLinkCheck);
                table.HasCheckConstraint("CK_Notification_DeliverAfterUtc", "[DeliverAfterUtc] >= [CreatedAtUtc]");
                table.HasCheckConstraint("CK_Notification_ReadAtUtc", "[ReadAtUtc] IS NULL OR [ReadAtUtc] >= [CreatedAtUtc]");
                table.HasCheckConstraint("CK_Notification_ExpiresAtUtc", NotificationsVocabulary.ExpiresAtCheck);
            });

            entity.HasKey(static notification => notification.Id).IsClustered(false);
            entity.HasIndex(static notification => new { notification.TenantId, notification.RecipientUserId, notification.CreatedAtUtc, notification.Id })
                .HasDatabaseName("CIX_Notification")
                .IsUnique()
                .IsClustered()
                .IsDescending(false, false, true, true);
            entity.HasAlternateKey(static notification => new { notification.TenantId, notification.Id }).HasName("UQ_Notification_TenantId_Id");

            entity.Property(static notification => notification.Id).ValueGeneratedNever();
            entity.Property(static notification => notification.EventCode).HasMaxLength(NotificationsVocabulary.EventCodeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static notification => notification.TitleKey).HasMaxLength(NotificationsVocabulary.TitleKeyLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static notification => notification.DeepLink).HasMaxLength(NotificationsVocabulary.DeepLinkLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static notification => notification.SubjectType).HasMaxLength(NotificationsVocabulary.SubjectTypeLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static notification => notification.RowVersion).IsRowVersion();
        });

    // 06 ENT-NotificationDelivery: its key (TenantId, NotificationId, Channel), clustered, the deliveries of a notification together, one per channel.
    private static void ConfigureNotificationDelivery(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<NotificationDelivery>(entity =>
        {
            entity.ToTable("NotificationDelivery", static table =>
            {
                table.HasCheckConstraint("CK_NotificationDelivery_Channel", NotificationsVocabulary.ChannelCheck);
                table.HasCheckConstraint("CK_NotificationDelivery_Status", NotificationsVocabulary.StatusCheck);
                table.HasCheckConstraint("CK_NotificationDelivery_Attempts", "[Attempts] >= 0");
                table.HasCheckConstraint("CK_NotificationDelivery_Sent", NotificationsVocabulary.SentCheck);
                table.HasCheckConstraint("CK_NotificationDelivery_Attempted", NotificationsVocabulary.AttemptedCheck);
                table.HasCheckConstraint("CK_NotificationDelivery_Skipped", NotificationsVocabulary.SkippedCheck);
                table.HasCheckConstraint("CK_NotificationDelivery_LastErrorCode", NotificationsVocabulary.LastErrorCodeCheck);
                table.HasCheckConstraint("CK_NotificationDelivery_ProviderMessageId", NotificationsVocabulary.ProviderMessageIdCheck);
            });

            entity.HasKey(static delivery => new { delivery.TenantId, delivery.NotificationId, delivery.Channel }).IsClustered();
            entity.HasOne<Notification>()
                .WithMany()
                .HasForeignKey(static delivery => new { delivery.TenantId, delivery.NotificationId })
                .HasPrincipalKey(static notification => new { notification.TenantId, notification.Id })
                .HasConstraintName("FK_NotificationDelivery_Notification")
                .OnDelete(DeleteBehavior.NoAction);

            entity.Property(static delivery => delivery.Channel).HasMaxLength(NotificationsVocabulary.ChannelLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static delivery => delivery.Status).HasMaxLength(NotificationsVocabulary.StatusLength).IsUnicode(false).UseCollation(BinaryCollation);
            entity.Property(static delivery => delivery.ProviderMessageId)
                .HasMaxLength(NotificationsVocabulary.ProviderMessageIdLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static delivery => delivery.LastErrorCode).HasMaxLength(NotificationsVocabulary.LastErrorCodeLength).IsUnicode(false).UseCollation(BinaryCollation);
        });

    // 06 ENT-MissingPunchEscalationNotice (BLK-F1-021 part 21g-1): its key (TenantId, OccurrenceId, Channel), clustered, one notice per tenant, occurrence and
    // channel; RowVersion the control of concurrency; and the filtered index of the notices to retry (Pending and Unroutable) by their last attempt, for the
    // reconciliation of part 21g-2. Each enumeration is stored by its name, within the closed list of its CHECK.
    private static void ConfigureMissingPunchEscalationNotice(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<MissingPunchEscalationNotice>(entity =>
        {
            entity.ToTable("MissingPunchEscalationNotice", static table =>
            {
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_Channel", NotificationsVocabulary.NoticeChannelCheck);
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_MissingType", NotificationsVocabulary.NoticeMissingTypeCheck);
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_RecipientCategory", NotificationsVocabulary.NoticeRecipientCategoryCheck);
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_Status", NotificationsVocabulary.NoticeStatusCheck);
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_Attempts", NotificationsVocabulary.NoticeAttemptsCheck);
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_Delivered", NotificationsVocabulary.NoticeDeliveredCheck);
                table.HasCheckConstraint("CK_MissingPunchEscalationNotice_Closed", NotificationsVocabulary.NoticeClosedCheck);
            });

            entity.HasKey(static notice => new { notice.TenantId, notice.OccurrenceId, notice.Channel }).IsClustered();
            entity.HasIndex(static notice => new { notice.TenantId, notice.Status, notice.LastAttemptAtUtc })
                .HasDatabaseName("IX_MissingPunchEscalationNotice_Retry")
                .HasFilter(NotificationsVocabulary.NoticeRetryFilter);

            entity.Property(static notice => notice.Channel)
                .HasConversion<string>()
                .HasMaxLength(NotificationsVocabulary.NoticeChannelLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static notice => notice.MissingType)
                .HasConversion<string>()
                .HasMaxLength(NotificationsVocabulary.NoticeMissingTypeLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static notice => notice.RecipientCategory)
                .HasConversion<string>()
                .HasMaxLength(NotificationsVocabulary.NoticeRecipientCategoryLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static notice => notice.Status)
                .HasConversion<string>()
                .HasMaxLength(NotificationsVocabulary.NoticeStatusLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static notice => notice.ClosedReason)
                .HasConversion<string>()
                .HasMaxLength(NotificationsVocabulary.NoticeClosedReasonLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static notice => notice.RowVersion).IsRowVersion();
        });

    // 06 ENT-MissingPunchReconciliation (BLK-F1-021 part 21g-2): one row per tenant, its key the tenant, clustered. Each checkpoint is the position of the
    // cursor of Attendance as JSON and nothing else, the code of error is a code, and the cutoff the application never updates (appUpdateColumns).
    private static void ConfigureMissingPunchReconciliation(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<MissingPunchReconciliation>(entity =>
        {
            entity.ToTable("MissingPunchReconciliation", static table =>
            {
                table.HasCheckConstraint("CK_MissingPunchReconciliation_InitialCheckpointJson", NotificationsVocabulary.CheckpointCheck("InitialCheckpointJson"));
                table.HasCheckConstraint("CK_MissingPunchReconciliation_PeriodicCheckpointJson", NotificationsVocabulary.CheckpointCheck("PeriodicCheckpointJson"));
                table.HasCheckConstraint("CK_MissingPunchReconciliation_BackupCheckpointJson", NotificationsVocabulary.CheckpointCheck("BackupCheckpointJson"));
                table.HasCheckConstraint("CK_MissingPunchReconciliation_InitialCompleted", NotificationsVocabulary.InitialCompletedCheck);
                table.HasCheckConstraint("CK_MissingPunchReconciliation_Attempts", NotificationsVocabulary.ReconciliationAttemptsCheck);
                table.HasCheckConstraint("CK_MissingPunchReconciliation_LastErrorCode", NotificationsVocabulary.LastErrorCodeCheck);
            });

            entity.HasKey(static reconciliation => reconciliation.TenantId).IsClustered();
            entity.Property(static reconciliation => reconciliation.TenantId).ValueGeneratedNever();
            entity.Property(static reconciliation => reconciliation.InitialCheckpointJson).IsUnicode();
            entity.Property(static reconciliation => reconciliation.PeriodicCheckpointJson).IsUnicode();
            entity.Property(static reconciliation => reconciliation.BackupCheckpointJson).IsUnicode();
            entity.Property(static reconciliation => reconciliation.LastErrorCode)
                .HasMaxLength(NotificationsVocabulary.LastErrorCodeLength)
                .IsUnicode(false)
                .UseCollation(BinaryCollation);
            entity.Property(static reconciliation => reconciliation.RowVersion).IsRowVersion();
        });
}
