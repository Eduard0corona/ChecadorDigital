using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class EmployeesAndEmployments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Employee",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GivenNames = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FamilyName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SecondFamilyName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    Phone = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    CurpCipher = table.Column<byte[]>(type: "varbinary(128)", maxLength: 128, nullable: true),
                    CurpBlindIndex = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    RfcCipher = table.Column<byte[]>(type: "varbinary(128)", maxLength: 128, nullable: true),
                    RfcBlindIndex = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    NssCipher = table.Column<byte[]>(type: "varbinary(128)", maxLength: 128, nullable: true),
                    NssBlindIndex = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    Age16Date = table.Column<DateOnly>(type: "date", nullable: true),
                    MajorityDate = table.Column<DateOnly>(type: "date", nullable: true),
                    OvertimeRestricted = table.Column<bool>(type: "bit", nullable: false),
                    UsesKioskOnly = table.Column<bool>(type: "bit", nullable: false),
                    DataLifecycleState = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    BlockedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DissociatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employee", x => x.Id);
                    table.CheckConstraint("CK_Employee_Channel", "[DataLifecycleState] = 'Dissociated' OR ([UsesKioskOnly] = 1 AND [Email] IS NULL AND [Phone] IS NULL) OR ([UsesKioskOnly] = 0 AND ([Email] IS NOT NULL OR [Phone] IS NOT NULL))");
                    table.CheckConstraint("CK_Employee_CurpPair", "([CurpCipher] IS NULL AND [CurpBlindIndex] IS NULL) OR ([CurpCipher] IS NOT NULL AND [CurpBlindIndex] IS NOT NULL)");
                    table.CheckConstraint("CK_Employee_DataLifecycleState", "[DataLifecycleState] IN ('Active', 'Blocked', 'Dissociated')");
                    table.CheckConstraint("CK_Employee_MinorDates", "[Age16Date] IS NULL OR ([MajorityDate] IS NOT NULL AND [MajorityDate] > [Age16Date])");
                    table.CheckConstraint("CK_Employee_NssPair", "([NssCipher] IS NULL AND [NssBlindIndex] IS NULL) OR ([NssCipher] IS NOT NULL AND [NssBlindIndex] IS NOT NULL)");
                    table.CheckConstraint("CK_Employee_RfcPair", "([RfcCipher] IS NULL AND [RfcBlindIndex] IS NULL) OR ([RfcCipher] IS NOT NULL AND [RfcBlindIndex] IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "EmployeeAssignment",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Position = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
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
                    table.PrimaryKey("PK_EmployeeAssignment", x => x.Id);
                    table.CheckConstraint("CK_EmployeeAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_EmployeeAssignment_Department",
                        column: x => x.DepartmentId,
                        principalSchema: "org",
                        principalTable: "Department",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EmployeeAssignment_Employee",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EmployeeAssignment_WorkSite",
                        column: x => x.WorkSiteId,
                        principalSchema: "org",
                        principalTable: "WorkSite",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Employment",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeNumber = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    HireDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SeniorityDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TerminationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    TerminationReasonCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true),
                    IsTrustedPosition = table.Column<bool>(type: "bit", nullable: false),
                    PayPeriodFrequency = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employment", x => x.Id);
                    table.CheckConstraint("CK_Employment_PayPeriodFrequency", "[PayPeriodFrequency] IN ('Weekly', 'Biweekly14', 'Semimonthly', 'Monthly')");
                    table.CheckConstraint("CK_Employment_Termination", "[TerminationDate] IS NULL OR [TerminationDate] >= [HireDate]");
                    table.ForeignKey(
                        name: "FK_Employment_Employee",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Employment_Employer",
                        column: x => x.EmployerId,
                        principalSchema: "org",
                        principalTable: "Employer",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_TenantId_FamilyName_GivenNames",
                schema: "org",
                table: "Employee",
                columns: new[] { "TenantId", "FamilyName", "GivenNames" });

            migrationBuilder.CreateIndex(
                name: "UQ_Employee_TenantId_CurpBlindIndex",
                schema: "org",
                table: "Employee",
                columns: new[] { "TenantId", "CurpBlindIndex" },
                unique: true,
                filter: "[CurpBlindIndex] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAssignment_DepartmentId",
                schema: "org",
                table: "EmployeeAssignment",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAssignment_EmployeeId",
                schema: "org",
                table: "EmployeeAssignment",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAssignment_TenantId_WorkSiteId_ValidFrom",
                schema: "org",
                table: "EmployeeAssignment",
                columns: new[] { "TenantId", "WorkSiteId", "ValidFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAssignment_WorkSiteId",
                schema: "org",
                table: "EmployeeAssignment",
                column: "WorkSiteId");

            migrationBuilder.CreateIndex(
                name: "UQ_EmployeeAssignment_TenantId_EmployeeId_Open",
                schema: "org",
                table: "EmployeeAssignment",
                columns: new[] { "TenantId", "EmployeeId" },
                unique: true,
                filter: "[ValidTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_EmployeeAssignment_TenantId_EmployeeId_ValidFrom",
                schema: "org",
                table: "EmployeeAssignment",
                columns: new[] { "TenantId", "EmployeeId", "ValidFrom" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "ValidTo", "WorkSiteId", "DepartmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Employment_EmployeeId",
                schema: "org",
                table: "Employment",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Employment_EmployerId",
                schema: "org",
                table: "Employment",
                column: "EmployerId");

            migrationBuilder.CreateIndex(
                name: "IX_Employment_TenantId_EmployeeId_HireDate",
                schema: "org",
                table: "Employment",
                columns: new[] { "TenantId", "EmployeeId", "HireDate" });

            migrationBuilder.CreateIndex(
                name: "UQ_Employment_TenantId_EmployeeId_Open",
                schema: "org",
                table: "Employment",
                columns: new[] { "TenantId", "EmployeeId" },
                unique: true,
                filter: "[TerminationDate] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_Employment_TenantId_EmployerId_EmployeeNumber",
                schema: "org",
                table: "Employment",
                columns: new[] { "TenantId", "EmployerId", "EmployeeNumber" },
                unique: true,
                filter: "[TerminationDate] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeeAssignment",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Employment",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Employee",
                schema: "org");
        }
    }
}
