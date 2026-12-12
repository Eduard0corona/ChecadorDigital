using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class HolidayCalendars : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HolidayCalendar",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IncludeStateElectionsFor = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HolidayCalendar", x => x.Id);
                    table.CheckConstraint("CK_HolidayCalendar_IncludeStateElectionsFor", "[IncludeStateElectionsFor] IS NULL OR ([IncludeStateElectionsFor] LIKE '[0-3][0-9]' AND [IncludeStateElectionsFor] BETWEEN '01' AND '32')");
                    table.CheckConstraint("CK_HolidayCalendar_ScopeId", "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                    table.CheckConstraint("CK_HolidayCalendar_ScopeType", "[ScopeType] IN ('Tenant', 'Employer', 'WorkSite')");
                    table.CheckConstraint("CK_HolidayCalendar_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "HolidayCalendarEntry",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HolidayCalendarId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HolidayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LegalBasis = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HolidayCalendarEntry", x => x.Id);
                    table.CheckConstraint("CK_HolidayCalendarEntry_Kind", "[Kind] IN ('Company', 'Cct', 'ElectionLocal')");
                    table.ForeignKey(
                        name: "FK_HolidayCalendarEntry_HolidayCalendar",
                        column: x => x.HolidayCalendarId,
                        principalSchema: "sched",
                        principalTable: "HolidayCalendar",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_HolidayCalendar_TenantId_Name_Id",
                schema: "sched",
                table: "HolidayCalendar",
                columns: new[] { "TenantId", "Name", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_HolidayCalendar_TenantId_ScopeType_ScopeId",
                schema: "sched",
                table: "HolidayCalendar",
                columns: new[] { "TenantId", "ScopeType", "ScopeId" });

            migrationBuilder.CreateIndex(
                name: "IX_HolidayCalendarEntry_HolidayCalendarId",
                schema: "sched",
                table: "HolidayCalendarEntry",
                column: "HolidayCalendarId");

            migrationBuilder.CreateIndex(
                name: "UQ_HolidayCalendarEntry_TenantId_HolidayCalendarId_HolidayDate",
                schema: "sched",
                table: "HolidayCalendarEntry",
                columns: new[] { "TenantId", "HolidayCalendarId", "HolidayDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HolidayCalendarEntry",
                schema: "sched");

            migrationBuilder.DropTable(
                name: "HolidayCalendar",
                schema: "sched");
        }
    }
}
