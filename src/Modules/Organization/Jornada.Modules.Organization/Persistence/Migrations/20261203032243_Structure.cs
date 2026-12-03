using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class Structure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Employer",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    Rfc = table.Column<string>(type: "varchar(13)", unicode: false, maxLength: 13, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PersonType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TaxRegime = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true),
                    FiscalAddressJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    LegalRepresentativeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LogoBlobPath = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: true),
                    CompanySizeBand = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    ScianCode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true),
                    Jurisdiction = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RegistrationMandatoryFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employer", x => x.Id);
                    table.CheckConstraint("CK_Employer_FiscalAddressJson", "ISJSON([FiscalAddressJson]) = 1");
                    table.CheckConstraint("CK_Employer_Jurisdiction", "[Jurisdiction] IN ('Federal', 'Local')");
                    table.CheckConstraint("CK_Employer_PersonType", "[PersonType] IN ('Moral', 'Physical')");
                    table.CheckConstraint("CK_Employer_Rfc", "([PersonType] = 'Moral' AND [Rfc] LIKE '[A-ZÑ&][A-ZÑ&][A-ZÑ&][0-9][0-9][0-9][0-9][0-9][0-9][A-Z0-9][A-Z0-9][A-Z0-9]') OR ([PersonType] = 'Physical' AND [Rfc] LIKE '[A-ZÑ&][A-ZÑ&][A-ZÑ&][A-ZÑ&][0-9][0-9][0-9][0-9][0-9][0-9][A-Z0-9][A-Z0-9][A-Z0-9]')");
                    table.CheckConstraint("CK_Employer_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "WorkSite",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AddressJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MunicipalityCode = table.Column<string>(type: "char(5)", unicode: false, fixedLength: true, maxLength: 5, nullable: true),
                    Latitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    Longitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    TimeZone = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ResponsibleEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HolidayCalendarId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSite", x => x.Id);
                    table.CheckConstraint("CK_WorkSite_AddressJson", "ISJSON([AddressJson]) = 1");
                    table.CheckConstraint("CK_WorkSite_Coords", "([Latitude] IS NULL AND [Longitude] IS NULL) OR ([Latitude] BETWEEN 14.0 AND 33.0 AND [Longitude] BETWEEN -119.0 AND -86.0)");
                    table.CheckConstraint("CK_WorkSite_Kind", "[Kind] IN ('Office', 'Plant', 'Store', 'Warehouse', 'Site', 'Other')");
                    table.CheckConstraint("CK_WorkSite_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "EmployerRegistration",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RegistrationNumber = table.Column<string>(type: "varchar(11)", unicode: false, maxLength: 11, nullable: false, collation: "Latin1_General_100_BIN2"),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployerRegistration", x => x.Id);
                    table.CheckConstraint("CK_EmployerRegistration_Number", "[RegistrationNumber] LIKE '[A-Z0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'");
                    table.CheckConstraint("CK_EmployerRegistration_Status", "[Status] IN ('Active', 'Inactive')");
                    table.ForeignKey(
                        name: "FK_EmployerRegistration_Employer",
                        column: x => x.EmployerId,
                        principalSchema: "org",
                        principalTable: "Employer",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EmployerRegistration_WorkSite",
                        column: x => x.WorkSiteId,
                        principalSchema: "org",
                        principalTable: "WorkSite",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "WorkSiteEmployer",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSiteEmployer", x => new { x.TenantId, x.WorkSiteId, x.EmployerId });
                    table.CheckConstraint("CK_WorkSiteEmployer_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_WorkSiteEmployer_Employer",
                        column: x => x.EmployerId,
                        principalSchema: "org",
                        principalTable: "Employer",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_WorkSiteEmployer_WorkSite",
                        column: x => x.WorkSiteId,
                        principalSchema: "org",
                        principalTable: "WorkSite",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_Employer_TenantId_Rfc",
                schema: "org",
                table: "Employer",
                columns: new[] { "TenantId", "Rfc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployerRegistration_EmployerId",
                schema: "org",
                table: "EmployerRegistration",
                column: "EmployerId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployerRegistration_TenantId_EmployerId",
                schema: "org",
                table: "EmployerRegistration",
                columns: new[] { "TenantId", "EmployerId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployerRegistration_WorkSiteId",
                schema: "org",
                table: "EmployerRegistration",
                column: "WorkSiteId");

            migrationBuilder.CreateIndex(
                name: "UQ_EmployerRegistration_TenantId_RegistrationNumber",
                schema: "org",
                table: "EmployerRegistration",
                columns: new[] { "TenantId", "RegistrationNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UQ_WorkSite_TenantId_Code",
                schema: "org",
                table: "WorkSite",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkSiteEmployer_EmployerId",
                schema: "org",
                table: "WorkSiteEmployer",
                column: "EmployerId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkSiteEmployer_TenantId_EmployerId",
                schema: "org",
                table: "WorkSiteEmployer",
                columns: new[] { "TenantId", "EmployerId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkSiteEmployer_WorkSiteId",
                schema: "org",
                table: "WorkSiteEmployer",
                column: "WorkSiteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployerRegistration",
                schema: "org");

            migrationBuilder.DropTable(
                name: "WorkSiteEmployer",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Employer",
                schema: "org");

            migrationBuilder.DropTable(
                name: "WorkSite",
                schema: "org");
        }
    }
}
