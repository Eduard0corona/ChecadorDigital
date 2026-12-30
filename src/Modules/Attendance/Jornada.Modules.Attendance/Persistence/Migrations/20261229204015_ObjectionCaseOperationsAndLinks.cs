using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <summary>
    /// Expand of 06 ENT-TimesheetObjectionCaseOperation, ENT-TimesheetObjectionCaseLink and ENT-AttendanceNote (BLK-F1-028 part 28f-2a-2; ADR-IMP-014 step 6
    /// and point 7; PA-028-46, PA-028-47): the two tables, empty, with their checks, indexes and foreign keys (and the unique key of the case by tenant,
    /// worker and id that those reference); the kind <c>OperationReason</c> of a note and the note admitted on the close as <c>CorrectionsResolved</c>. Both
    /// checks are dropped and added again wider (<c>ADD CONSTRAINT</c> validates every row, <c>WITH CHECK</c>): each row they admitted is still admitted.
    /// <c>FK_TimesheetObjectionCaseLink_Operation</c> is composite (review 8200156070), from an <c>Origin</c> to the very operation, correction and workday of
    /// its case, on a unique index without a filter; EF cannot map it (a column of a principal key is nullable), so it is written by hand, validated, after
    /// that index. Nothing writes the tables yet and the commands still refuse what the wider checks admit, so the code before this part runs on this schema.
    /// </summary>
    internal partial class ObjectionCaseOperationsAndLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AttendanceNote_Kind",
                schema: "att",
                table: "AttendanceNote");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AttendanceEvent_Note",
                schema: "att",
                table: "AttendanceEvent");

            migrationBuilder.AddUniqueConstraint(
                name: "UQ_TimesheetObjectionCase_TenantId_EmployeeId_Id",
                schema: "att",
                table: "TimesheetObjectionCase",
                columns: new[] { "TenantId", "EmployeeId", "Id" });

            migrationBuilder.CreateTable(
                name: "TimesheetObjectionCaseLink",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LinkKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PriorCaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CorrectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Role = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: true),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceCaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Provenance = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ReviewReasonCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetObjectionCaseLink", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_Actor", "([ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL) OR ([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_LinkKind", "[LinkKind] IN ('PriorCase', 'Correction', 'ReferenceReview')");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_PriorCase", "[PriorCaseId] IS NULL OR [PriorCaseId] <> [CaseId]");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_Provenance", "[Provenance] IS NULL OR [Provenance] IN ('AutoOnNewVersion', 'AutoOnOriginConfirmed')");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_ReviewReasonCode", "[ReviewReasonCode] IS NULL OR [ReviewReasonCode] IN ('WorkdayChanged', 'ReassignmentSplit')");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_Role", "[Role] IS NULL OR [Role] IN ('Origin', 'Reference')");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_Shape", "[LinkKind] NOT IN ('PriorCase', 'Correction', 'ReferenceReview') OR ([Role] IS NOT NULL AND [Role] NOT IN ('Origin', 'Reference')) OR ([LinkKind] = 'PriorCase' AND [Role] IS NULL AND [PriorCaseId] IS NOT NULL AND [CorrectionId] IS NULL AND [WorkdayDate] IS NULL AND [OperationId] IS NULL AND [SourceCaseId] IS NULL AND [Provenance] IS NULL AND [ReviewReasonCode] IS NULL) OR ([LinkKind] = 'Correction' AND [Role] IS NOT NULL AND [Role] = 'Origin' AND [PriorCaseId] IS NULL AND [CorrectionId] IS NOT NULL AND [WorkdayDate] IS NOT NULL AND [OperationId] IS NOT NULL AND [SourceCaseId] IS NULL AND [Provenance] IS NULL AND [ReviewReasonCode] IS NULL) OR ([LinkKind] = 'Correction' AND [Role] IS NOT NULL AND [Role] = 'Reference' AND [PriorCaseId] IS NULL AND [CorrectionId] IS NOT NULL AND [WorkdayDate] IS NOT NULL AND [OperationId] IS NULL AND [SourceCaseId] IS NOT NULL AND [Provenance] IS NOT NULL AND [ReviewReasonCode] IS NULL) OR ([LinkKind] = 'ReferenceReview' AND [Role] IS NULL AND [PriorCaseId] IS NULL AND [CorrectionId] IS NOT NULL AND [WorkdayDate] IS NOT NULL AND [OperationId] IS NULL AND [SourceCaseId] IS NOT NULL AND [Provenance] IS NOT NULL AND [ReviewReasonCode] IS NOT NULL)");
                    table.CheckConstraint("CK_TimesheetObjectionCaseLink_SourceCase", "[SourceCaseId] IS NULL OR [SourceCaseId] <> [CaseId]");
                    table.ForeignKey(
                        name: "FK_TimesheetObjectionCaseLink_Case",
                        columns: x => new { x.TenantId, x.EmployeeId, x.CaseId },
                        principalSchema: "att",
                        principalTable: "TimesheetObjectionCase",
                        principalColumns: new[] { "TenantId", "EmployeeId", "Id" });
                    table.ForeignKey(
                        name: "FK_TimesheetObjectionCaseLink_PriorCase",
                        columns: x => new { x.TenantId, x.EmployeeId, x.PriorCaseId },
                        principalSchema: "att",
                        principalTable: "TimesheetObjectionCase",
                        principalColumns: new[] { "TenantId", "EmployeeId", "Id" });
                    table.ForeignKey(
                        name: "FK_TimesheetObjectionCaseLink_SourceCase",
                        columns: x => new { x.TenantId, x.EmployeeId, x.SourceCaseId },
                        principalSchema: "att",
                        principalTable: "TimesheetObjectionCase",
                        principalColumns: new[] { "TenantId", "EmployeeId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "TimesheetObjectionCaseOperation",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKeySha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    RequestSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    RequestJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReasonNoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OutcomeCode = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ReferencePropagatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetObjectionCaseOperation", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_Id", x => new { x.TenantId, x.CaseId, x.Id });
                    table.CheckConstraint("CK_TimesheetObjectionCaseOperation_Correction", "([Status] = 'Confirmed' AND [CorrectionId] IS NOT NULL) OR ([Status] <> 'Confirmed' AND [CorrectionId] IS NULL)");
                    table.CheckConstraint("CK_TimesheetObjectionCaseOperation_OutcomeCode", "[Status] <> 'Rejected' OR [OutcomeCode] IS NOT NULL");
                    table.CheckConstraint("CK_TimesheetObjectionCaseOperation_Propagated", "[ReferencePropagatedAtUtc] IS NULL OR [Status] = 'Confirmed'");
                    table.CheckConstraint("CK_TimesheetObjectionCaseOperation_RequestJson", "ISJSON([RequestJson], OBJECT) = 1");
                    table.CheckConstraint("CK_TimesheetObjectionCaseOperation_Status", "[Status] IN ('Pending', 'Uncertain', 'Confirmed', 'Rejected')");
                    table.ForeignKey(
                        name: "FK_TimesheetObjectionCaseOperation_Case",
                        columns: x => new { x.TenantId, x.EmployeeId, x.CaseId },
                        principalSchema: "att",
                        principalTable: "TimesheetObjectionCase",
                        principalColumns: new[] { "TenantId", "EmployeeId", "Id" });
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttendanceNote_Kind",
                schema: "att",
                table: "AttendanceNote",
                sql: "[Kind] IN ('CaseResolution', 'OperationReason')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttendanceEvent_Note",
                schema: "att",
                table: "AttendanceEvent",
                sql: "[SubjectType] NOT IN ('TimesheetObjectionCase') OR [EventType] NOT IN ('Assigned', 'CorrectionsResolved', 'NoChangeNeeded') OR ([EventType] IN ('NoChangeNeeded') AND [NoteId] IS NOT NULL) OR [EventType] IN ('CorrectionsResolved') OR ([EventType] NOT IN ('NoChangeNeeded', 'CorrectionsResolved') AND [NoteId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "CIX_TimesheetObjectionCaseLink",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "CaseId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetObjectionCaseLink_TenantId_EmployeeId_CaseId",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "EmployeeId", "CaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetObjectionCaseLink_TenantId_EmployeeId_PriorCaseId",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "EmployeeId", "PriorCaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetObjectionCaseLink_TenantId_EmployeeId_SourceCaseId",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "EmployeeId", "SourceCaseId" });

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetObjectionCaseLink_Origin",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "CorrectionId" },
                unique: true,
                filter: "[Role] = 'Origin'");

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetObjectionCaseLink_TenantId_CaseId_CorrectionId",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "CaseId", "CorrectionId" },
                unique: true,
                filter: "[CorrectionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetObjectionCaseLink_TenantId_CaseId_PriorCaseId",
                schema: "att",
                table: "TimesheetObjectionCaseLink",
                columns: new[] { "TenantId", "CaseId", "PriorCaseId" },
                unique: true,
                filter: "[PriorCaseId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetObjectionCaseOperation_TenantId_EmployeeId_CaseId",
                schema: "att",
                table: "TimesheetObjectionCaseOperation",
                columns: new[] { "TenantId", "EmployeeId", "CaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetObjectionCaseOperation_Unpropagated",
                schema: "att",
                table: "TimesheetObjectionCaseOperation",
                columns: new[] { "TenantId", "CaseId" },
                filter: "[Status] = 'Confirmed' AND [ReferencePropagatedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetObjectionCaseOperation_Unsettled",
                schema: "att",
                table: "TimesheetObjectionCaseOperation",
                columns: new[] { "TenantId", "CaseId" },
                filter: "[Status] IN ('Pending', 'Uncertain')");

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_Id_CorrectionId_WorkdayDate",
                schema: "att",
                table: "TimesheetObjectionCaseOperation",
                columns: new[] { "TenantId", "CaseId", "Id", "CorrectionId", "WorkdayDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_IdempotencyKeySha256",
                schema: "att",
                table: "TimesheetObjectionCaseOperation",
                columns: new[] { "TenantId", "CaseId", "IdempotencyKeySha256" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.Sql(
                "ALTER TABLE [att].[TimesheetObjectionCaseLink] WITH CHECK ADD CONSTRAINT [FK_TimesheetObjectionCaseLink_Operation] "
                + "FOREIGN KEY ([TenantId], [CaseId], [OperationId], [CorrectionId], [WorkdayDate]) "
                + "REFERENCES [att].[TimesheetObjectionCaseOperation] ([TenantId], [CaseId], [Id], [CorrectionId], [WorkdayDate]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TimesheetObjectionCaseLink",
                schema: "att");

            migrationBuilder.DropTable(
                name: "TimesheetObjectionCaseOperation",
                schema: "att");

            migrationBuilder.DropUniqueConstraint(
                name: "UQ_TimesheetObjectionCase_TenantId_EmployeeId_Id",
                schema: "att",
                table: "TimesheetObjectionCase");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AttendanceNote_Kind",
                schema: "att",
                table: "AttendanceNote");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AttendanceEvent_Note",
                schema: "att",
                table: "AttendanceEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttendanceNote_Kind",
                schema: "att",
                table: "AttendanceNote",
                sql: "[Kind] IN ('CaseResolution')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttendanceEvent_Note",
                schema: "att",
                table: "AttendanceEvent",
                sql: "[SubjectType] NOT IN ('TimesheetObjectionCase') OR [EventType] NOT IN ('Assigned', 'CorrectionsResolved', 'NoChangeNeeded') OR ([EventType] IN ('NoChangeNeeded') AND [NoteId] IS NOT NULL) OR ([EventType] NOT IN ('NoChangeNeeded') AND [NoteId] IS NULL)");
        }
    }
}
