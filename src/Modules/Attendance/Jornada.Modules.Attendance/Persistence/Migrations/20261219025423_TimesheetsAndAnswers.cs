using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <summary>
    /// Expand of 06 ENT-Timesheet, ENT-TimesheetAcknowledgement and ENT-TimesheetObjectionCase (RN-169, RN-188, D14, D29; BLK-F1-028 part 28b): the three
    /// tables of the weekly summary, empty. Nothing writes in them yet: the job that generates and delivers the summary, the answer of the worker and the
    /// case of an objection come with later parts of the block. Only new tables and their indexes, so the previous version of the code runs on this schema.
    /// </summary>
    internal partial class TimesheetsAndAnswers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Timesheet",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ContentJson = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    ChainHeadsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    GeneratedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliveredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ResponseDueAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    SupersededById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Timesheet", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_Timesheet_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_Timesheet_ChainHeadsJson", "ISJSON([ChainHeadsJson], OBJECT) = 1");
                    table.CheckConstraint("CK_Timesheet_ContentJson", "ISNULL(DATALENGTH(DECOMPRESS([ContentJson])), 0) > 0 AND HASHBYTES('SHA2_256', DECOMPRESS([ContentJson])) = [ContentSha256]");
                    table.CheckConstraint("CK_Timesheet_Status", "[Status] IN ('Pending', 'Acknowledged', 'Objected', 'NoResponse', 'Superseded')");
                    table.CheckConstraint("CK_Timesheet_Superseded", "[Status] NOT IN ('Pending', 'Acknowledged', 'Objected', 'NoResponse', 'Superseded') OR ([Status] = 'Superseded' AND [SupersededById] IS NOT NULL AND [SupersededById] <> [Id]) OR ([Status] <> 'Superseded' AND [SupersededById] IS NULL)");
                    table.CheckConstraint("CK_Timesheet_Times", "[DeliveredAtUtc] >= [GeneratedAtUtc] AND [ResponseDueAtUtc] > [DeliveredAtUtc]");
                    table.CheckConstraint("CK_Timesheet_Version", "[Version] >= 1");
                });

            migrationBuilder.CreateTable(
                name: "TimesheetAcknowledgement",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimesheetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Response = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    ObjectedDatesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IpCommitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetAcknowledgement", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_TimesheetAcknowledgement_Actor", "[ActorKind] NOT IN ('User', 'System') OR [Response] NOT IN ('Acknowledged', 'Objected', 'NoResponse') OR ([ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL AND [Response] IN ('NoResponse')) OR ([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL AND [Response] IN ('Acknowledged', 'Objected'))");
                    table.CheckConstraint("CK_TimesheetAcknowledgement_ActorKind", "[ActorKind] IN ('User', 'System')");
                    table.CheckConstraint("CK_TimesheetAcknowledgement_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_TimesheetAcknowledgement_ObjectedDatesJson", "[ObjectedDatesJson] IS NULL OR CASE WHEN ISJSON([ObjectedDatesJson], ARRAY) = 1 THEN JSON_PATH_EXISTS([ObjectedDatesJson], '$[0]') ELSE 0 END = 1");
                    table.CheckConstraint("CK_TimesheetAcknowledgement_Objection", "[Response] NOT IN ('Acknowledged', 'Objected', 'NoResponse') OR ([Response] = 'Objected' AND [ObjectedDatesJson] IS NOT NULL) OR ([Response] <> 'Objected' AND [ObjectedDatesJson] IS NULL)");
                    table.CheckConstraint("CK_TimesheetAcknowledgement_Response", "[Response] IN ('Acknowledged', 'Objected', 'NoResponse')");
                    table.ForeignKey(
                        name: "FK_TimesheetAcknowledgement_Timesheet",
                        columns: x => new { x.TenantId, x.TimesheetId },
                        principalSchema: "att",
                        principalTable: "Timesheet",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "TimesheetObjectionCase",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimesheetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    ObjectedDatesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AssignedToUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ResolutionCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetObjectionCase", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_TimesheetObjectionCase_Assigned", "[Status] NOT IN ('Open', 'InProgress', 'Resolved') OR ([Status] = 'Open' AND [AssignedToUserId] IS NULL) OR ([Status] <> 'Open' AND [AssignedToUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_TimesheetObjectionCase_ObjectedDatesJson", "CASE WHEN ISJSON([ObjectedDatesJson], ARRAY) = 1 THEN JSON_PATH_EXISTS([ObjectedDatesJson], '$[0]') ELSE 0 END = 1");
                    table.CheckConstraint("CK_TimesheetObjectionCase_Resolution", "[Status] NOT IN ('Open', 'InProgress', 'Resolved') OR ([Status] = 'Resolved' AND [ResolvedAtUtc] IS NOT NULL AND [ResolutionCode] IS NOT NULL) OR ([Status] <> 'Resolved' AND [ResolvedAtUtc] IS NULL AND [ResolutionCode] IS NULL)");
                    table.CheckConstraint("CK_TimesheetObjectionCase_ResolutionCode", "[ResolutionCode] IS NULL OR [ResolutionCode] IN ('CorrectionsResolved', 'NoChangeNeeded')");
                    table.CheckConstraint("CK_TimesheetObjectionCase_Status", "[Status] IN ('Open', 'InProgress', 'Resolved')");
                    table.ForeignKey(
                        name: "FK_TimesheetObjectionCase_Timesheet",
                        columns: x => new { x.TenantId, x.TimesheetId },
                        principalSchema: "att",
                        principalTable: "Timesheet",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Timesheet_TenantId_ResponseDueAtUtc",
                schema: "att",
                table: "Timesheet",
                columns: new[] { "TenantId", "ResponseDueAtUtc" },
                filter: "[Status] = 'Pending'")
                .Annotation("SqlServer:Include", new[] { "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "UQ_Timesheet_TenantId_EmployeeId_WeekStart_Version",
                schema: "att",
                table: "Timesheet",
                columns: new[] { "TenantId", "EmployeeId", "WeekStart", "Version" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetAcknowledgement_TenantId_TimesheetId",
                schema: "att",
                table: "TimesheetAcknowledgement",
                columns: new[] { "TenantId", "TimesheetId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UQ_TimesheetObjectionCase_TenantId_TimesheetId",
                schema: "att",
                table: "TimesheetObjectionCase",
                columns: new[] { "TenantId", "TimesheetId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TimesheetAcknowledgement",
                schema: "att");

            migrationBuilder.DropTable(
                name: "TimesheetObjectionCase",
                schema: "att");

            migrationBuilder.DropTable(
                name: "Timesheet",
                schema: "att");
        }
    }
}
