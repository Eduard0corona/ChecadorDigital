using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Notifications.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-021 part 21b: <c>notif.Notification</c> and <c>notif.NotificationDelivery</c> (06 §3.9), the notifications of each recipient (the in-app
    /// channel) and their deliveries by push and e-mail. Their permissions come from db/security/table-classes.json (suppressible: only the retention role
    /// deletes them, 06 §8), and the row-level security of db/security covers them by their <c>TenantId</c>.
    /// </summary>
    internal partial class NotificationsAndDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "notif");

            migrationBuilder.CreateTable(
                name: "Notification",
                schema: "notif",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecipientUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsCritical = table.Column<bool>(type: "bit", nullable: false),
                    TitleKey = table.Column<string>(type: "varchar(96)", unicode: false, maxLength: 96, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DeepLink = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeliverAfterUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notification", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_Notification_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_Notification_DeepLink", "[DeepLink] LIKE '/%' AND [DeepLink] NOT LIKE '//%' AND [DeepLink] NOT LIKE '%\\%' AND [DeepLink] NOT LIKE '%[^!-~]%'");
                    table.CheckConstraint("CK_Notification_DeliverAfterUtc", "[DeliverAfterUtc] >= [CreatedAtUtc]");
                    table.CheckConstraint("CK_Notification_EventCode", "[EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending')");
                    table.CheckConstraint("CK_Notification_ExpiresAtUtc", "[ExpiresAtUtc] = DATEADD(DAY, 90, [CreatedAtUtc])");
                    table.CheckConstraint("CK_Notification_IsCritical", "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending') OR [IsCritical] = 0");
                    table.CheckConstraint("CK_Notification_PayloadJson", "ISJSON([PayloadJson], OBJECT) = 1");
                    table.CheckConstraint("CK_Notification_ReadAtUtc", "[ReadAtUtc] IS NULL OR [ReadAtUtc] >= [CreatedAtUtc]");
                    table.CheckConstraint("CK_Notification_Subject", "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending') OR ([SubjectType] = 'PunchCorrection' AND [EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved')) OR ([SubjectType] = 'Punch' AND [EventCode] IN ('PunchReviewed')) OR ([SubjectType] = 'MissingPunch' AND [EventCode] IN ('MissingPunchDetected')) OR ([SubjectType] = 'TimeRecordingAgreementVersion' AND [EventCode] IN ('AgreementPending'))");
                    table.CheckConstraint("CK_Notification_TitleKey", "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending') OR ([EventCode] = 'CorrectionProposed' AND [TitleKey] IN ('CorrectionProposed.v1')) OR ([EventCode] = 'CorrectionReminder' AND [TitleKey] IN ('CorrectionReminder.v1')) OR ([EventCode] = 'CorrectionResponded' AND [TitleKey] IN ('CorrectionResponded.v1')) OR ([EventCode] = 'CorrectionEmployerResolved' AND [TitleKey] IN ('CorrectionEmployerResolved.v1')) OR ([EventCode] = 'PunchReviewed' AND [TitleKey] IN ('PunchReviewed.v1')) OR ([EventCode] = 'MissingPunchDetected' AND [TitleKey] IN ('MissingPunchDetected.v1')) OR ([EventCode] = 'AgreementPending' AND [TitleKey] IN ('AgreementPending.v1'))");
                });

            migrationBuilder.CreateTable(
                name: "NotificationDelivery",
                schema: "notif",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NotificationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Channel = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Attempts = table.Column<short>(type: "smallint", nullable: false),
                    ProviderMessageId = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    LastErrorCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationDelivery", x => new { x.TenantId, x.NotificationId, x.Channel })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_NotificationDelivery_Attempted", "[Status] NOT IN ('Sent', 'Failed') OR [Attempts] >= 1");
                    table.CheckConstraint("CK_NotificationDelivery_Attempts", "[Attempts] >= 0");
                    table.CheckConstraint("CK_NotificationDelivery_Channel", "[Channel] IN ('Push', 'Email')");
                    table.CheckConstraint("CK_NotificationDelivery_LastErrorCode", "[LastErrorCode] IS NULL OR (LEN([LastErrorCode]) > 0 AND [LastErrorCode] NOT LIKE '%[^A-Za-z0-9]%')");
                    table.CheckConstraint("CK_NotificationDelivery_ProviderMessageId", "[ProviderMessageId] IS NULL OR ([Attempts] >= 1 AND LEN([ProviderMessageId]) > 0 AND [ProviderMessageId] NOT LIKE '%[^!-~]%')");
                    table.CheckConstraint("CK_NotificationDelivery_Sent", "([Status] = 'Sent' AND [SentAtUtc] IS NOT NULL) OR ([Status] <> 'Sent' AND [SentAtUtc] IS NULL)");
                    table.CheckConstraint("CK_NotificationDelivery_Skipped", "[Channel] NOT IN ('Push', 'Email') OR ([Status] = 'Skipped' AND [LastErrorCode] IS NOT NULL AND (([Channel] = 'Push' AND [LastErrorCode] IN ('ChannelDisabled', 'NoPushToken')) OR ([Channel] = 'Email' AND [LastErrorCode] IN ('ChannelDisabled', 'NoEmailAddress')))) OR ([Status] <> 'Skipped' AND ([LastErrorCode] IS NULL OR [LastErrorCode] NOT IN ('ChannelDisabled', 'NoPushToken', 'NoEmailAddress')))");
                    table.CheckConstraint("CK_NotificationDelivery_Status", "[Status] IN ('Pending', 'Sent', 'Failed', 'Skipped')");
                    table.ForeignKey(
                        name: "FK_NotificationDelivery_Notification",
                        columns: x => new { x.TenantId, x.NotificationId },
                        principalSchema: "notif",
                        principalTable: "Notification",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "CIX_Notification",
                schema: "notif",
                table: "Notification",
                columns: new[] { "TenantId", "RecipientUserId", "CreatedAtUtc", "Id" },
                unique: true,
                descending: new[] { false, false, true, true })
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NotificationDelivery",
                schema: "notif");

            migrationBuilder.DropTable(
                name: "Notification",
                schema: "notif");
        }
    }
}
