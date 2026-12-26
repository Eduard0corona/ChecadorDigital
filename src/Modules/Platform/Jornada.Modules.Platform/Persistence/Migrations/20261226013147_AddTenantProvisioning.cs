using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <summary>
    /// Adds <c>plat.TenantProvisioning</c> (06 §9.3; BLK-F2-004 part 4h-2b-3a, resolution of the owner on <c>PA-F2-004-58</c>): the durable state of the
    /// provisioning of each tenant, one row per tenant with its foreign key to <c>plat.Tenant</c>, and the filtered index of the pending ones. Expand only: a
    /// new table, which no code read before; the tenants that already exist have no row (the hourly seed of the routes reconciles them). Its permissions
    /// live with the security scripts (db/security/060_platform.sql).
    /// </summary>
    internal partial class AddTenantProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TenantProvisioning",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantProvisioning", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TenantProvisioning_Tenant",
                        column: x => x.Id,
                        principalSchema: "plat",
                        principalTable: "Tenant",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TenantProvisioning_Pending",
                schema: "plat",
                table: "TenantProvisioning",
                column: "Id",
                filter: "[CompletedAtUtc] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TenantProvisioning",
                schema: "plat");
        }
    }
}
