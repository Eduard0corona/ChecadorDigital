using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PolicyValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PolicyValue",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Policy = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Key = table.Column<string>(type: "varchar(96)", unicode: false, maxLength: 96, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ValueJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    ChangeReason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    LegalWarningAcceptedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyValue", x => x.Id);
                    table.CheckConstraint("CK_PolicyValue_Policy", "[Policy] IN ('Attendance', 'Verification', 'Overtime', 'Vacation', 'Correction', 'Approval', 'Travel', 'PayPeriod', 'Retention', 'Reports')");
                    table.CheckConstraint("CK_PolicyValue_ScopeId", "([ScopeType] = 'Tenant' AND [ScopeId] IS NULL) OR ([ScopeType] <> 'Tenant' AND [ScopeId] IS NOT NULL)");
                    table.CheckConstraint("CK_PolicyValue_ScopeType", "[ScopeType] IN ('Tenant', 'Employer', 'WorkSite', 'Team', 'PolicyGroup', 'Employee')");
                    table.CheckConstraint("CK_PolicyValue_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.CheckConstraint("CK_PolicyValue_ValueJson", "ISJSON([ValueJson], VALUE) = 1");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_PolicyValue_TenantId_Policy_Key_ScopeType_ScopeId_Open",
                schema: "org",
                table: "PolicyValue",
                columns: new[] { "TenantId", "Policy", "Key", "ScopeType", "ScopeId" },
                unique: true,
                filter: "[ValidTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_PolicyValue_TenantId_Policy_Key_ScopeType_ScopeId_ValidFrom",
                schema: "org",
                table: "PolicyValue",
                columns: new[] { "TenantId", "Policy", "Key", "ScopeType", "ScopeId", "ValidFrom" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "ValidTo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PolicyValue",
                schema: "org");
        }
    }
}
