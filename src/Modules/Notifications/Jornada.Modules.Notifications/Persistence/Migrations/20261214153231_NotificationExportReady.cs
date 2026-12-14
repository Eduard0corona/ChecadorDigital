using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Notifications.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-032 part 32i-2 (expand): the checks of <c>notif.Notification</c> that come from the catalog admit N-29 (<c>ExportReady</c>, about an
    /// <c>ExportJob</c>, template <c>ExportReady.v1</c>, never critical). They only widen: every row the code before it writes still passes, and nothing
    /// writes N-29 yet (its consumer waits for an answer on how Notifications learns the requester of an export).
    /// </summary>
    internal partial class NotificationExportReady : Migration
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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_EventCode",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_IsCritical",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending') OR [IsCritical] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_Subject",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending') OR ([SubjectType] = 'PunchCorrection' AND [EventCode] IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved')) OR ([SubjectType] = 'Punch' AND [EventCode] IN ('PunchReviewed')) OR ([SubjectType] = 'MissingPunch' AND [EventCode] IN ('MissingPunchDetected')) OR ([SubjectType] = 'TimeRecordingAgreementVersion' AND [EventCode] IN ('AgreementPending'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notification_TitleKey",
                schema: "notif",
                table: "Notification",
                sql: "[EventCode] NOT IN ('CorrectionProposed', 'CorrectionReminder', 'CorrectionResponded', 'CorrectionEmployerResolved', 'PunchReviewed', 'MissingPunchDetected', 'AgreementPending') OR ([EventCode] = 'CorrectionProposed' AND [TitleKey] IN ('CorrectionProposed.v1')) OR ([EventCode] = 'CorrectionReminder' AND [TitleKey] IN ('CorrectionReminder.v1')) OR ([EventCode] = 'CorrectionResponded' AND [TitleKey] IN ('CorrectionResponded.v1')) OR ([EventCode] = 'CorrectionEmployerResolved' AND [TitleKey] IN ('CorrectionEmployerResolved.v1')) OR ([EventCode] = 'PunchReviewed' AND [TitleKey] IN ('PunchReviewed.v1')) OR ([EventCode] = 'MissingPunchDetected' AND [TitleKey] IN ('MissingPunchDetected.v1')) OR ([EventCode] = 'AgreementPending' AND [TitleKey] IN ('AgreementPending.v1'))");
        }
    }
}
