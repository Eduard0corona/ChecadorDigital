using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ApprovalSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "req");

            migrationBuilder.CreateTable(
                name: "ApprovalStep",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectModule = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Level = table.Column<byte>(type: "tinyint", nullable: false),
                    AssigneeKind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AssigneeEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AssigneeUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DelegatedFromEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    DueAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    EscalationLevel = table.Column<byte>(type: "tinyint", nullable: false, defaultValue: (byte)0),
                    DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DecisionPayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalStep", x => x.Id);
                    table.CheckConstraint("CK_ApprovalStep_Assignee", "([AssigneeKind] IN ('DirectManager', 'ManagerOfManager') AND [AssigneeEmployeeId] IS NOT NULL) OR ([AssigneeKind] = 'SpecificUser' AND [AssigneeUserId] IS NOT NULL) OR ([AssigneeKind] = 'HrOfScope' AND [AssigneeEmployeeId] IS NULL)");
                    table.CheckConstraint("CK_ApprovalStep_AssigneeKind", "[AssigneeKind] IN ('DirectManager', 'ManagerOfManager', 'HrOfScope', 'SpecificUser')");
                    table.CheckConstraint("CK_ApprovalStep_Decision", "([Status] = 'Pending' AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL) OR ([Status] IN ('Approved', 'Rejected') AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL) OR [Status] NOT IN ('Pending', 'Approved', 'Rejected')");
                    table.CheckConstraint("CK_ApprovalStep_DecisionPayloadJson", "[DecisionPayloadJson] IS NULL OR ISJSON([DecisionPayloadJson]) = 1");
                    table.CheckConstraint("CK_ApprovalStep_Level", "[Level] >= 1");
                    table.CheckConstraint("CK_ApprovalStep_NotOwnSubject", "[AssigneeEmployeeId] IS NULL OR [AssigneeEmployeeId] <> [SubjectEmployeeId]");
                    table.CheckConstraint("CK_ApprovalStep_Status", "[Status] IN ('Pending', 'Approved', 'Rejected', 'Skipped', 'Cancelled', 'Superseded')");
                    table.CheckConstraint("CK_ApprovalStep_SubjectModule", "[SubjectModule] IN ('TimeTracking')");
                    table.CheckConstraint("CK_ApprovalStep_SubjectType", "[SubjectType] IN ('PunchCorrection')");
                    table.CheckConstraint("CK_ApprovalStep_SummaryJson", "ISJSON([SummaryJson]) = 1");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStep_AssigneeEmployee",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "AssigneeEmployeeId", "DueAtUtc" },
                filter: "[Status] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStep_AssigneeUser",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "AssigneeUserId", "DueAtUtc" },
                filter: "[Status] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStep_Subject",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "SubjectType", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "UQ_ApprovalStep_PendingPerSubject",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "SubjectType", "SubjectId" },
                unique: true,
                filter: "[Status] = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApprovalStep",
                schema: "req");
        }
    }
}
