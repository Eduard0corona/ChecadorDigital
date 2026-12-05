using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class Invitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Invitation",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Channel = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActivationCodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActivatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ReminderCount = table.Column<short>(type: "smallint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitation", x => x.Id);
                    table.CheckConstraint("CK_Invitation_Activated", "([Status] = 'Activated' AND [ActivatedAtUtc] IS NOT NULL) OR ([Status] <> 'Activated' AND [ActivatedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_Invitation_Channel", "[Channel] IN ('Email', 'Sms', 'Printed')");
                    table.CheckConstraint("CK_Invitation_Expires", "[ExpiresAtUtc] > [SentAtUtc]");
                    table.CheckConstraint("CK_Invitation_ReminderCount", "[ReminderCount] >= 0");
                    table.CheckConstraint("CK_Invitation_Status", "[Status] IN ('Sent', 'Activated', 'Expired', 'Revoked')");
                    table.ForeignKey(
                        name: "FK_Invitation_Employee",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Invitation_EmployeeId",
                schema: "org",
                table: "Invitation",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitation_TenantId_EmployeeId",
                schema: "org",
                table: "Invitation",
                columns: new[] { "TenantId", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitation_TenantId_Status_ExpiresAtUtc",
                schema: "org",
                table: "Invitation",
                columns: new[] { "TenantId", "Status", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_Invitation_TenantId_ActivationCodeId",
                schema: "org",
                table: "Invitation",
                columns: new[] { "TenantId", "ActivationCodeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UQ_Invitation_TenantId_EmployeeId_Sent",
                schema: "org",
                table: "Invitation",
                columns: new[] { "TenantId", "EmployeeId" },
                unique: true,
                filter: "[Status] = 'Sent'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Invitation",
                schema: "org");
        }
    }
}
