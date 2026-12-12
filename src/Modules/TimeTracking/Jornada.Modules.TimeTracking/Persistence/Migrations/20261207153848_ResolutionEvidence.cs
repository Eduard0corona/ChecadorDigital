using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ResolutionEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchNote_Kind",
                schema: "time",
                table: "PunchNote");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchCorrectionEvent_Evidence",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.AddColumn<Guid>(
                name: "EvidenceNoteId",
                schema: "time",
                table: "PunchCorrectionEvent",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchNote_Kind",
                schema: "time",
                table: "PunchNote",
                sql: "[Kind] IN ('PunchComment', 'PunchAnnotation', 'CorrectionReason', 'CorrectionResponse', 'ReviewComment', 'EmployerResolution', 'ResolutionEvidence')");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrectionEvent_EvidenceNoteId",
                schema: "time",
                table: "PunchCorrectionEvent",
                column: "EvidenceNoteId",
                unique: true,
                filter: "[EvidenceNoteId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchCorrectionEvent_Evidence",
                schema: "time",
                table: "PunchCorrectionEvent",
                sql: "[EventType] <> 'EmployerResolved' OR [EvidenceAttachmentId] IS NOT NULL OR [EvidenceNoteId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_PunchCorrectionEvent_EvidenceNote",
                schema: "time",
                table: "PunchCorrectionEvent",
                column: "EvidenceNoteId",
                principalSchema: "time",
                principalTable: "PunchNote",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PunchCorrectionEvent_EvidenceNote",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchNote_Kind",
                schema: "time",
                table: "PunchNote");

            migrationBuilder.DropIndex(
                name: "UQ_PunchCorrectionEvent_EvidenceNoteId",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchCorrectionEvent_Evidence",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.DropColumn(
                name: "EvidenceNoteId",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchNote_Kind",
                schema: "time",
                table: "PunchNote",
                sql: "[Kind] IN ('PunchComment', 'PunchAnnotation', 'CorrectionReason', 'CorrectionResponse', 'ReviewComment', 'EmployerResolution')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchCorrectionEvent_Evidence",
                schema: "time",
                table: "PunchCorrectionEvent",
                sql: "[EventType] <> 'EmployerResolved' OR [EvidenceAttachmentId] IS NOT NULL");
        }
    }
}
