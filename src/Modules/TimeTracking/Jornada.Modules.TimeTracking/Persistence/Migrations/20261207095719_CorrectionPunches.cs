using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class CorrectionPunches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_Channel",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_ServerReceipt",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_TimeEvidenceStatus",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_TrustedTimeSource",
                schema: "time",
                table: "Punch");

            migrationBuilder.AddColumn<Guid>(
                name: "CorrectionId",
                schema: "time",
                table: "Punch",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_Channel",
                schema: "time",
                table: "Punch",
                sql: "[Channel] IN ('Web', 'Correction')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_ChannelSource",
                schema: "time",
                table: "Punch",
                sql: "([Channel] = 'Web' AND [CorrectionId] IS NULL) OR ([Channel] = 'Correction' AND [CorrectionId] IS NOT NULL AND [LedgerSeq] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_TimeEvidenceStatus",
                schema: "time",
                table: "Punch",
                sql: "[TimeEvidenceStatus] IN ('ServerObserved', 'AnchoredEstimate', 'UnanchoredEstimate')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_TimeOfChannel",
                schema: "time",
                table: "Punch",
                sql: "([Channel] = 'Web' AND [TrustedTimeSource] = 'ServerReceipt' AND [TimeEvidenceStatus] = 'ServerObserved' AND [TrustedOccurredAtUtc] = [ReceivedAtUtc]) OR ([Channel] = 'Correction' AND [TrustedTimeSource] = 'Unverifiable' AND [TimeEvidenceStatus] = 'UnanchoredEstimate')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_TrustedNotAfterReceived",
                schema: "time",
                table: "Punch",
                sql: "[TrustedOccurredAtUtc] <= [ReceivedAtUtc]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_TrustedTimeSource",
                schema: "time",
                table: "Punch",
                sql: "[TrustedTimeSource] IN ('ServerReceipt', 'MonotonicEstimate', 'DeviceClockCorrected', 'Unverifiable')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_Channel",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_ChannelSource",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_TimeEvidenceStatus",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_TimeOfChannel",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_TrustedNotAfterReceived",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_TrustedTimeSource",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "CorrectionId",
                schema: "time",
                table: "Punch");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_Channel",
                schema: "time",
                table: "Punch",
                sql: "[Channel] = 'Web'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_ServerReceipt",
                schema: "time",
                table: "Punch",
                sql: "[TrustedOccurredAtUtc] = [ReceivedAtUtc]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_TimeEvidenceStatus",
                schema: "time",
                table: "Punch",
                sql: "[TimeEvidenceStatus] = 'ServerObserved'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_TrustedTimeSource",
                schema: "time",
                table: "Punch",
                sql: "[TrustedTimeSource] = 'ServerReceipt'");
        }
    }
}
