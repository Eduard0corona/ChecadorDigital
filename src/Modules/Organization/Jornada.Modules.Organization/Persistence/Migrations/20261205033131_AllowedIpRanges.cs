using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AllowedIpRanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AllowedIpRange",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Cidr = table.Column<string>(type: "varchar(43)", unicode: false, maxLength: 43, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Family = table.Column<byte>(type: "tinyint", nullable: false),
                    RangeStart = table.Column<byte[]>(type: "varbinary(16)", maxLength: 16, nullable: false),
                    RangeEnd = table.Column<byte[]>(type: "varbinary(16)", maxLength: 16, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AllowedIpRange", x => x.Id);
                    table.CheckConstraint("CK_AllowedIpRange_Family", "[Family] IN (4, 6)");
                    table.CheckConstraint("CK_AllowedIpRange_Range", "DATALENGTH([RangeStart]) = CASE [Family] WHEN 4 THEN 4 ELSE 16 END AND DATALENGTH([RangeEnd]) = DATALENGTH([RangeStart]) AND [RangeStart] <= [RangeEnd]");
                    table.CheckConstraint("CK_AllowedIpRange_ScopeId", "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                    table.CheckConstraint("CK_AllowedIpRange_ScopeType", "[ScopeType] IN ('Tenant', 'WorkSite')");
                    table.CheckConstraint("CK_AllowedIpRange_Status", "[Status] IN ('Active', 'Inactive')");
                    table.CheckConstraint("CK_AllowedIpRange_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AllowedIpRange_TenantId_ScopeType_ScopeId_Status",
                schema: "org",
                table: "AllowedIpRange",
                columns: new[] { "TenantId", "ScopeType", "ScopeId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AllowedIpRange",
                schema: "org");
        }
    }
}
