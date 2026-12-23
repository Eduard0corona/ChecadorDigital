using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <summary>
    /// Expand of 06 ENT-AttendanceEvent and ENT-AttendanceNote (03 §10, D14, D56; BLK-F1-028 part 28f-1b-1, PA-028-15 and PA-028-40): the append-only
    /// events of the transitions of a case of objection and the suppressible note with the explanation of a case closed as NoChangeNeeded, empty. Nothing
    /// writes in them until /assign and /resolve (part 28f-1b-2). Only new tables and their indexes, so the previous version of the code runs on this schema.
    /// </summary>
    internal partial class AttendanceEventsAndNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AttendanceEvent",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FromStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ToStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceEvent", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_AttendanceEvent_Actor", "[ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL");
                    table.CheckConstraint("CK_AttendanceEvent_ActorKind", "[ActorKind] IN ('User')");
                    table.CheckConstraint("CK_AttendanceEvent_EventType", "[EventType] IN ('Assigned', 'CorrectionsResolved', 'NoChangeNeeded')");
                    table.CheckConstraint("CK_AttendanceEvent_FromStatus", "[FromStatus] IS NULL OR [FromStatus] IN ('Open', 'InProgress', 'Resolved')");
                    table.CheckConstraint("CK_AttendanceEvent_Note", "[SubjectType] NOT IN ('TimesheetObjectionCase') OR [EventType] NOT IN ('Assigned', 'CorrectionsResolved', 'NoChangeNeeded') OR ([EventType] IN ('NoChangeNeeded') AND [NoteId] IS NOT NULL) OR ([EventType] NOT IN ('NoChangeNeeded') AND [NoteId] IS NULL)");
                    table.CheckConstraint("CK_AttendanceEvent_SubjectType", "[SubjectType] IN ('TimesheetObjectionCase')");
                    table.CheckConstraint("CK_AttendanceEvent_ToStatus", "[ToStatus] IS NULL OR [ToStatus] IN ('Open', 'InProgress', 'Resolved')");
                    table.CheckConstraint("CK_AttendanceEvent_Transition", "[SubjectType] NOT IN ('TimesheetObjectionCase') OR [EventType] NOT IN ('Assigned', 'CorrectionsResolved', 'NoChangeNeeded') OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ('Open', 'InProgress', 'Resolved')) OR ([ToStatus] IS NOT NULL AND [ToStatus] NOT IN ('Open', 'InProgress', 'Resolved')) OR ([SubjectType] = 'TimesheetObjectionCase' AND [EventType] = 'Assigned' AND [FromStatus] IS NOT NULL AND [FromStatus] IN ('Open', 'InProgress') AND [ToStatus] IS NOT NULL AND [ToStatus] = 'InProgress') OR ([SubjectType] = 'TimesheetObjectionCase' AND [EventType] = 'CorrectionsResolved' AND [FromStatus] IS NOT NULL AND [FromStatus] IN ('InProgress') AND [ToStatus] IS NOT NULL AND [ToStatus] = 'Resolved') OR ([SubjectType] = 'TimesheetObjectionCase' AND [EventType] = 'NoChangeNeeded' AND [FromStatus] IS NOT NULL AND [FromStatus] IN ('InProgress') AND [ToStatus] IS NOT NULL AND [ToStatus] = 'Resolved')");
                });

            migrationBuilder.CreateTable(
                name: "AttendanceNote",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Salt = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    Commitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RetainUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    SuppressedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceNote", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_AttendanceNote_Kind", "[Kind] IN ('CaseResolution')");
                    table.CheckConstraint("CK_AttendanceNote_Suppression", "([Text] IS NOT NULL AND [Salt] IS NOT NULL AND [SuppressedAtUtc] IS NULL) OR ([Text] IS NULL AND [Salt] IS NULL AND [SuppressedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_AttendanceNote_Text", "[Text] IS NULL OR DATALENGTH([Text]) > 0");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_AttendanceEvent",
                schema: "att",
                table: "AttendanceEvent",
                columns: new[] { "TenantId", "SubjectType", "SubjectId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "CIX_AttendanceNote",
                schema: "att",
                table: "AttendanceNote",
                columns: new[] { "TenantId", "SubjectId", "CreatedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AttendanceEvent",
                schema: "att");

            migrationBuilder.DropTable(
                name: "AttendanceNote",
                schema: "att");
        }
    }
}
