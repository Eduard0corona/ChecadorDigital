using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class InitialTenantDataKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "compl");

            migrationBuilder.CreateTable(
                name: "TenantDataKey",
                schema: "compl",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyYear = table.Column<short>(type: "smallint", nullable: false),
                    KeyVersion = table.Column<short>(type: "smallint", nullable: false),
                    WrappedDek = table.Column<byte[]>(type: "varbinary(512)", maxLength: 512, nullable: false),
                    KekKeyVersion = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Algorithm = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RetiredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantDataKey", x => new { x.TenantId, x.KeyYear, x.KeyVersion });
                    table.CheckConstraint("CK_TenantDataKey_Algorithm", "[Algorithm] = 'A256GCM'");
                    table.CheckConstraint("CK_TenantDataKey_KekKeyVersion", "LEN([KekKeyVersion]) > 0");
                    table.CheckConstraint("CK_TenantDataKey_KeyVersion", "[KeyVersion] >= 1");
                    table.CheckConstraint("CK_TenantDataKey_KeyYear", "[KeyYear] = 0 OR [KeyYear] BETWEEN 2000 AND 9999");
                    table.CheckConstraint("CK_TenantDataKey_WrappedDek", "DATALENGTH([WrappedDek]) > 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TenantDataKey",
                schema: "compl");
        }
    }
}
