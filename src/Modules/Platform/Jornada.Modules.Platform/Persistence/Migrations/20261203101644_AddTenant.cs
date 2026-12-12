using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddTenant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Tenant",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShortCode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DefaultTimeZone = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, defaultValue: "America/Mexico_City"),
                    DataRegion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, defaultValue: "mexicocentral", collation: "Latin1_General_100_BIN2"),
                    KekKeyName = table.Column<string>(type: "varchar(127)", unicode: false, maxLength: 127, nullable: false),
                    KekStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    TrialEndsAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    OffboardingStartedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    PurgedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DatabaseRef = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tenant", x => x.Id);
                    table.CheckConstraint("CK_Tenant_DataRegion", "[DataRegion] = 'mexicocentral'");
                    table.CheckConstraint("CK_Tenant_KekStatus", "[KekStatus] IN ('Active', 'PendingDestruction', 'Destroyed')");
                    table.CheckConstraint("CK_Tenant_Status", "[Status] IN ('Trial', 'Active', 'Grace', 'Suspended', 'Cancelled', 'Offboarding', 'Purged')");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_Tenant_ShortCode",
                schema: "plat",
                table: "Tenant",
                column: "ShortCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Tenant",
                schema: "plat");
        }
    }
}
