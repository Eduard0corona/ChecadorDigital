using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <summary>
    /// Adds <c>plat.PublicVerificationRecord</c> (06 ENT-PublicVerificationRecord, BLK-F1-031 part 31d): the public registry of the codes of verification,
    /// with the unique SHA-256 of each manifest and the index of the folio. Expand only: a new table, which no code read before. Its permissions live with
    /// the security scripts (db/security/060_platform.sql).
    /// </summary>
    internal partial class AddPublicVerificationRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PublicVerificationRecord",
                schema: "plat",
                columns: table => new
                {
                    Code = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ManifestSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    EmployerLegalName = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    RecordCount = table.Column<int>(type: "int", nullable: false),
                    GeneratedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicVerificationRecord", x => x.Code);
                    table.CheckConstraint("CK_PublicVerificationRecord_Code", "DATALENGTH([Code]) = 14 AND [Code] LIKE '[0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z]-[0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z]-[0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z]'");
                    table.CheckConstraint("CK_PublicVerificationRecord_EmployerLegalName", "[EmployerLegalName] IS NULL OR LEN([EmployerLegalName]) > 0");
                    table.CheckConstraint("CK_PublicVerificationRecord_Kind", "[Kind] IN ('AuthorityExport', 'EmployeeCertificate', 'VacationStatement', 'PayrollExport')");
                    table.CheckConstraint("CK_PublicVerificationRecord_RecordCount", "[RecordCount] >= 0");
                    table.CheckConstraint("CK_PublicVerificationRecord_Validity", "[ExpiresAtUtc] IS NULL OR [ExpiresAtUtc] > [GeneratedAtUtc]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PublicVerificationRecord_ExportJobId",
                schema: "plat",
                table: "PublicVerificationRecord",
                column: "ExportJobId");

            migrationBuilder.CreateIndex(
                name: "UQ_PublicVerificationRecord_ManifestSha256",
                schema: "plat",
                table: "PublicVerificationRecord",
                column: "ManifestSha256",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PublicVerificationRecord",
                schema: "plat");
        }
    }
}
