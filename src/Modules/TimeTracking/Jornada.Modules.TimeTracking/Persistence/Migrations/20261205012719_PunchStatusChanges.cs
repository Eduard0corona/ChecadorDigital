using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchStatusChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PunchStatusChange",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ToStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ReferenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchStatusChange", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchStatusChange_ActorKind", "([Reason] IN ('ReviewValidated', 'ReviewReopened', 'InvalidatedByCorrection') AND [ActorKind] = 'User') OR ([Reason] IN ('AutoRevalidated', 'AsyncSignalEscalation') AND [ActorKind] = 'System')");
                    table.CheckConstraint("CK_PunchStatusChange_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_PunchStatusChange_Note", "[Reason] NOT IN ('ReviewReopened') OR [NoteId] IS NOT NULL");
                    table.CheckConstraint("CK_PunchStatusChange_Reference", "[Reason] NOT IN ('AutoRevalidated', 'InvalidatedByCorrection') OR [ReferenceId] IS NOT NULL");
                    table.CheckConstraint("CK_PunchStatusChange_Transition", "([FromStatus] = 'UnderReview' AND [Reason] = 'ReviewValidated' AND [ToStatus] = 'Valid') OR ([FromStatus] = 'UnderReview' AND [Reason] = 'AutoRevalidated' AND [ToStatus] = 'Valid') OR ([FromStatus] = 'UnderReview' AND [Reason] = 'InvalidatedByCorrection' AND [ToStatus] = 'Invalidated') OR ([FromStatus] = 'Valid' AND [Reason] = 'InvalidatedByCorrection' AND [ToStatus] = 'Invalidated') OR ([FromStatus] = 'Valid' AND [Reason] = 'ReviewReopened' AND [ToStatus] = 'UnderReview') OR ([FromStatus] = 'Valid' AND [Reason] = 'AsyncSignalEscalation' AND [ToStatus] = 'UnderReview')");
                    table.CheckConstraint("CK_PunchStatusChange_User", "[ActorKind] <> 'User' OR [ActorUserId] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_PunchStatusChange_Punch",
                        column: x => x.PunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PunchStatusChange_PunchNote",
                        column: x => x.NoteId,
                        principalSchema: "time",
                        principalTable: "PunchNote",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_PunchStatusChange",
                schema: "time",
                table: "PunchStatusChange",
                columns: new[] { "TenantId", "PunchId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PunchStatusChange_PunchId",
                schema: "time",
                table: "PunchStatusChange",
                column: "PunchId");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchStatusChange_NoteId",
                schema: "time",
                table: "PunchStatusChange",
                column: "NoteId",
                unique: true,
                filter: "[NoteId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PunchStatusChange",
                schema: "time");
        }
    }
}
