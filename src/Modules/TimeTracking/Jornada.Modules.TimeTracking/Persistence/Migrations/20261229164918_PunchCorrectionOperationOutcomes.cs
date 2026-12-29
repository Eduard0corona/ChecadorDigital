using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <summary>
    /// Expand of 06 ENT-PunchCorrection <c>ObjectionOperationId</c> and ENT-PunchCorrectionOperationOutcome (ADR-IMP-014 step 6.2; BLK-F1-028 part 28f-2a-3):
    /// the operation of Attendance that asked for a correction through the port of the objection, with its unique index and
    /// <c>CK_PunchCorrection_ObjectionOperation</c>, and the append-only outcome of each operation, empty. Nothing writes in them until the port (part 28f-2).
    /// A created outcome references its correction by a composite foreign key, (TenantId, EmployeeId, CorrectionId, ObjectionOperationId) to the unique
    /// index of the same four columns of the correction: only a correction of its tenant, of its worker and with its very operation, so never one of another
    /// operation; a rejection, with no correction, is not checked. EF cannot map it (a principal key is never nullable), so it is written here, after its
    /// index. The check is added validated (WITH CHECK, the default of ADD CONSTRAINT): in main no path creates a correction <c>Objection</c> before the
    /// port, and if the deployment found one the migration stops instead of creating it NOCHECK (06, <c>SUPUESTO</c>). A nullable column, a new table, their
    /// indexes and constraints only, so the previous version of the code runs on this schema. Its permissions, triggers and row-level security come from its
    /// <c>TenantId</c> and db/security/table-classes.json (append-only).
    /// </summary>
    internal partial class PunchCorrectionOperationOutcomes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ObjectionOperationId",
                schema: "time",
                table: "PunchCorrection",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PunchCorrectionOperationOutcome",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ObjectionOperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    Outcome = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RejectionCode = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchCorrectionOperationOutcome", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchCorrectionOperationOutcome_Actor", "([ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL) OR ([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_PunchCorrectionOperationOutcome_Outcome", "([Outcome] = 'Created' AND [CorrectionId] IS NOT NULL AND [RejectionCode] IS NULL) OR ([Outcome] = 'Rejected' AND [CorrectionId] IS NULL AND [RejectionCode] IS NOT NULL)");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrection_ObjectionOperation",
                schema: "time",
                table: "PunchCorrection",
                columns: new[] { "TenantId", "ObjectionOperationId" },
                unique: true,
                filter: "[ObjectionOperationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrection_TenantId_EmployeeId_Id_ObjectionOperationId",
                schema: "time",
                table: "PunchCorrection",
                columns: new[] { "TenantId", "EmployeeId", "Id", "ObjectionOperationId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchCorrection_ObjectionOperation",
                schema: "time",
                table: "PunchCorrection",
                sql: "([ObjectionOperationId] IS NULL OR [ObjectionCaseId] IS NOT NULL) AND ([Origin] <> 'Objection' OR [ObjectionOperationId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrectionOperationOutcome_TenantId_ObjectionOperationId",
                schema: "time",
                table: "PunchCorrectionOperationOutcome",
                columns: new[] { "TenantId", "ObjectionOperationId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.Sql(
                "ALTER TABLE [time].[PunchCorrectionOperationOutcome] WITH CHECK ADD CONSTRAINT [FK_PunchCorrectionOperationOutcome_Correction] "
                + "FOREIGN KEY ([TenantId], [EmployeeId], [CorrectionId], [ObjectionOperationId]) "
                + "REFERENCES [time].[PunchCorrection] ([TenantId], [EmployeeId], [Id], [ObjectionOperationId]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PunchCorrectionOperationOutcome",
                schema: "time");

            migrationBuilder.DropIndex(
                name: "UQ_PunchCorrection_ObjectionOperation",
                schema: "time",
                table: "PunchCorrection");

            migrationBuilder.DropIndex(
                name: "UQ_PunchCorrection_TenantId_EmployeeId_Id_ObjectionOperationId",
                schema: "time",
                table: "PunchCorrection");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchCorrection_ObjectionOperation",
                schema: "time",
                table: "PunchCorrection");

            migrationBuilder.DropColumn(
                name: "ObjectionOperationId",
                schema: "time",
                table: "PunchCorrection");
        }
    }
}
