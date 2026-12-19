using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Notifications.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-021 part 21g-1 (expand): <c>notif.MissingPunchEscalationNotice</c> (06 ENT-MissingPunchEscalationNotice), one notice per tenant, occurrence
    /// and channel of an escalated missing punch, with its filtered index of the notices to retry; and the checks of <c>notif.Notification</c> that come
    /// from the catalog admit N-14 escalated (<c>MissingPunchEscalated</c>, about a <c>MissingPunchOccurrence</c>, template <c>MissingPunchEscalated.v1</c>,
    /// never critical). It only adds a table and widens the checks: every row the code before it writes still passes, and the code before it neither
    /// reads nor writes the new table.
    /// </summary>
    internal partial class NotificationEscalationNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_EventCode",
                schema: "notif",
                table: "Notification");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_IsCritical",
                schema: "notif",
                table: "Notification");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_Subject",
                schema: "notif",
                table: "Notification");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_TitleKey",
                schema: "notif",
                table: "Notification");

            migrationBuilder.CreateTable(
                name: "MissingPunchEscalationNotice",
                schema: "notif",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurrenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Channel = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    MissingPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MissingType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecipientCategory = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Attempts = table.Column<short>(type: "smallint", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DeliveredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ClosedReason = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MissingPunchEscalationNotice", x => new { x.TenantId, x.OccurrenceId, x.Channel })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_Attempts", "[Attempts] >= 0 AND ([Status] = 'Pending' OR ([Attempts] >= 1 AND [LastAttemptAtUtc] IS NOT NULL))");
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_Channel", "[Channel] IN ('Web')");
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_Closed", "([Status] = 'Closed' AND [ClosedReason] IS NOT NULL AND [ClosedReason] IN ('Resolved')) OR ([Status] <> 'Closed' AND [ClosedReason] IS NULL)");
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_Delivered", "([Status] = 'Delivered' AND [DeliveredAtUtc] IS NOT NULL) OR ([Status] <> 'Delivered' AND [DeliveredAtUtc] IS NULL)");
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_MissingType", "[MissingType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_RecipientCategory", "[RecipientCategory] IN ('Manager', 'Hr')");
                    table.CheckConstraint("CK_MissingPunchEscalationNotice_Status", "[Status] IN ('Pending', 'Unroutable', 'Delivered', 'Closed')");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_EventCode",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'MissingPunchEscalated', 'AgreementPending', 'ExportReady')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_IsCritical",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'MissingPunchEscalated', 'AgreementPending', 'ExportReady') OR [IsCritical] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_Subject",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'MissingPunchEscalated', 'AgreementPending', 'ExportReady') OR ([SubjectType] = 'PunchCorrection' AND [EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved')) OR ([SubjectType] = 'Punch' AND [EventCode] IN ('PunchReviewed')) OR ([SubjectType] = 'MissingPunch' AND [EventCode] IN ('MissingPunchDetected')) OR ([SubjectType] = 'MissingPunchOccurrence' AND [EventCode] IN ('MissingPunchEscalated')) OR ([SubjectType] = 'TimeRecordingAgreementVersion' AND [EventCode] IN ('AgreementPending')) OR ([SubjectType] = 'ExportJob' AND [EventCode] IN ('ExportReady'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_TitleKey",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'MissingPunchEscalated', 'AgreementPending', 'ExportReady') OR ([EventCode] = 'CorrectionProposed' AND [TitleKey] IN ('CorrectionProposed.v1')) OR ([EventCode] = 'CorrectionReminder' AND [TitleKey] IN ('CorrectionReminder.v1')) OR ([EventCode] = 'CorrectionResponded' AND [TitleKey] IN ('CorrectionResponded.v1')) OR ([EventCode] = 'CorrectionEmployerResolved' AND [TitleKey] IN ('CorrectionEmployerResolved.v1')) OR ([EventCode] = 'PunchReviewed' AND [TitleKey] IN ('PunchReviewed.v1')) OR ([EventCode] = 'MissingPunchDetected' AND [TitleKey] IN ('MissingPunchDetected.v1')) OR ([EventCode] = 'MissingPunchEscalated' AND [TitleKey] IN ('MissingPunchEscalated.v1')) OR ([EventCode] = 'AgreementPending' AND [TitleKey] IN ('AgreementPending.v1')) OR ([EventCode] = 'ExportReady' AND [TitleKey] IN ('ExportReady.v1'))");

            migrationBuilder.CreateIndex(
                name: "IX_MissingPunchEscalationNotice_Retry",
                schema: "notif",
                table: "MissingPunchEscalationNotice",
                columns: new[] { "TenantId", "Status", "LastAttemptAtUtc" },
                filter: "[Status] IN ('Pending', 'Unroutable')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MissingPunchEscalationNotice",
                schema: "notif");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_EventCode",
                schema: "notif",
                table: "Notification");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_IsCritical",
                schema: "notif",
                table: "Notification");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_Subject",
                schema: "notif",
                table: "Notification");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notification_TitleKey",
                schema: "notif",
                table: "Notification");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_EventCode",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending', 'ExportReady')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_IsCritical",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending', 'ExportReady') OR [IsCritical] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_Subject",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending', 'ExportReady') OR ([SubjectType] = 'PunchCorrection' AND [EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved')) OR ([SubjectType] = 'Punch' AND [EventCode] IN ('PunchReviewed')) OR ([SubjectType] = 'MissingPunch' AND [EventCode] IN ('MissingPunchDetected')) OR ([SubjectType] = 'TimeRecordingAgreementVersion' AND [EventCode] IN ('AgreementPending')) OR ([SubjectType] = 'ExportJob' AND [EventCode] IN ('ExportReady'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_TitleKey",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending', 'ExportReady') OR ([EventCode] = 'CorrectionProposed' AND [TitleKey] IN ('CorrectionProposed.v1')) OR ([EventCode] = 'CorrectionReminder' AND [TitleKey] IN ('CorrectionReminder.v1')) OR ([EventCode] = 'CorrectionResponded' AND [TitleKey] IN ('CorrectionResponded.v1')) OR ([EventCode] = 'CorrectionEmployerResolved' AND [TitleKey] IN ('CorrectionEmployerResolved.v1')) OR ([EventCode] = 'PunchReviewed' AND [TitleKey] IN ('PunchReviewed.v1')) OR ([EventCode] = 'MissingPunchDetected' AND [TitleKey] IN ('MissingPunchDetected.v1')) OR ([EventCode] = 'AgreementPending' AND [TitleKey] IN ('AgreementPending.v1')) OR ([EventCode] = 'ExportReady' AND [TitleKey] IN ('ExportReady.v1'))");
        }
    }
}
