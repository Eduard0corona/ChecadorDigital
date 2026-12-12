using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class TeamMembersAndLeader : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LeaderEmployeeId",
                schema: "org",
                table: "Team",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TeamMembership",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMembership", x => new { x.TenantId, x.TeamId, x.EmployeeId, x.ValidFrom });
                    table.CheckConstraint("CK_TeamMembership_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_TeamMembership_Employee",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeamMembership_Team",
                        column: x => x.TeamId,
                        principalSchema: "org",
                        principalTable: "Team",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Team_LeaderEmployeeId",
                schema: "org",
                table: "Team",
                column: "LeaderEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembership_EmployeeId",
                schema: "org",
                table: "TeamMembership",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembership_TeamId",
                schema: "org",
                table: "TeamMembership",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembership_TenantId_EmployeeId_ValidFrom",
                schema: "org",
                table: "TeamMembership",
                columns: new[] { "TenantId", "EmployeeId", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "TeamId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "UQ_TeamMembership_TenantId_TeamId_EmployeeId_Open",
                schema: "org",
                table: "TeamMembership",
                columns: new[] { "TenantId", "TeamId", "EmployeeId" },
                unique: true,
                filter: "[ValidTo] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Team_Leader",
                schema: "org",
                table: "Team",
                column: "LeaderEmployeeId",
                principalSchema: "org",
                principalTable: "Employee",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Team_Leader",
                schema: "org",
                table: "Team");

            migrationBuilder.DropTable(
                name: "TeamMembership",
                schema: "org");

            migrationBuilder.DropIndex(
                name: "IX_Team_LeaderEmployeeId",
                schema: "org",
                table: "Team");

            migrationBuilder.DropColumn(
                name: "LeaderEmployeeId",
                schema: "org",
                table: "Team");
        }
    }
}
