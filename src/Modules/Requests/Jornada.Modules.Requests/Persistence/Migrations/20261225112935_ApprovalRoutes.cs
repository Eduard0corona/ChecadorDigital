using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ApprovalRoutes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApprovalRoute",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LevelsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EscalationJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_ApprovalRoute", x => x.Id);
                    table.CheckConstraint("CK_ApprovalRoute_EscalationJson", "ISJSON([EscalationJson], OBJECT) = 1");
                    table.CheckConstraint("CK_ApprovalRoute_LevelsJson", "ISJSON([LevelsJson]) = 1 AND [LevelsJson] LIKE N'[[]{%}]'");
                    table.CheckConstraint("CK_ApprovalRoute_ScopeId", "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                    table.CheckConstraint("CK_ApprovalRoute_ScopeType", "[ScopeType] IN ('Tenant', 'Employer', 'PolicyGroup')");
                    table.CheckConstraint("CK_ApprovalRoute_SubjectKind", "[SubjectKind] IN ('LateArrivalPermission', 'EarlyDeparture', 'HourlyLeave', 'Vacation', 'Leave', 'MedicalLeave', 'Overtime', 'PunchCorrection', 'OvertimeRatification', 'Justification', 'WorkModeException', 'BusinessTrip')");
                    table.CheckConstraint("CK_ApprovalRoute_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.CheckConstraint("CK_ApprovalRoute_Version", "[Version] >= 1");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_ApprovalRoute_TenantId_SubjectKind_ScopeType_ScopeId_Open",
                schema: "req",
                table: "ApprovalRoute",
                columns: new[] { "TenantId", "SubjectKind", "ScopeType", "ScopeId" },
                unique: true,
                filter: "[ValidTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_ApprovalRoute_TenantId_SubjectKind_ScopeType_ScopeId_ValidFrom",
                schema: "req",
                table: "ApprovalRoute",
                columns: new[] { "TenantId", "SubjectKind", "ScopeType", "ScopeId", "ValidFrom" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "UQ_ApprovalRoute_TenantId_SubjectKind_ScopeType_ScopeId_Version",
                schema: "req",
                table: "ApprovalRoute",
                columns: new[] { "TenantId", "SubjectKind", "ScopeType", "ScopeId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApprovalRoute",
                schema: "req");
        }
    }
}
