using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class LegalHoldsRetentionRunsAndPurgeLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LegalHold",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CaseReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PlacedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlacedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReleasedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReleasedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ReleaseReason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalHold", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_LegalHold_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_LegalHold_CaseReference", "LEN([CaseReference]) > 0");
                    table.CheckConstraint("CK_LegalHold_Period", "[PeriodFrom] IS NULL OR [PeriodTo] IS NULL OR [PeriodTo] >= [PeriodFrom]");
                    table.CheckConstraint("CK_LegalHold_Reason", "LEN([Reason]) > 0");
                    table.CheckConstraint("CK_LegalHold_Release", "[Status] NOT IN ('Active', 'Released') OR ([Status] = 'Active' AND [ReleasedByUserId] IS NULL AND [ReleasedAtUtc] IS NULL AND [ReleaseReason] IS NULL) OR ([Status] = 'Released' AND [ReleasedByUserId] IS NOT NULL AND [ReleasedAtUtc] IS NOT NULL AND [ReleasedAtUtc] >= [PlacedAtUtc] AND [ReleaseReason] IS NOT NULL AND LEN([ReleaseReason]) > 0)");
                    table.CheckConstraint("CK_LegalHold_ScopeId", "[ScopeId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_LegalHold_ScopeType", "[ScopeType] IN ('Employee', 'WorkSite', 'Employer', 'Tenant')");
                    table.CheckConstraint("CK_LegalHold_Status", "[Status] IN ('Active', 'Released')");
                    table.CheckConstraint("CK_LegalHold_TenantScope", "[ScopeType] <> 'Tenant' OR [ScopeId] = [TenantId]");
                });

            migrationBuilder.CreateTable(
                name: "RetentionRun",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RunDate = table.Column<DateOnly>(type: "date", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetentionRun", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_RetentionRun_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_RetentionRun_Completed", "[Status] NOT IN ('Running', 'Completed', 'Failed') OR ([Status] IN ('Running') AND [CompletedAtUtc] IS NULL) OR ([Status] NOT IN ('Running') AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [StartedAtUtc])");
                    table.CheckConstraint("CK_RetentionRun_Status", "[Status] IN ('Running', 'Completed', 'Failed')");
                    table.CheckConstraint("CK_RetentionRun_SummaryJson", "ISJSON([SummaryJson], OBJECT) = 1");
                });

            migrationBuilder.CreateTable(
                name: "LegalHoldCategory",
                schema: "compl",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LegalHoldId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataCategory = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalHoldCategory", x => new { x.TenantId, x.LegalHoldId, x.DataCategory })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_LegalHoldCategory_DataCategory", "[DataCategory] IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications')");
                    table.ForeignKey(
                        name: "FK_LegalHoldCategory_LegalHold",
                        columns: x => new { x.TenantId, x.LegalHoldId },
                        principalSchema: "compl",
                        principalTable: "LegalHold",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PurgeLogEntry",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RetentionRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ArcoRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DataCategory = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Store = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Action = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectRef = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ItemCount = table.Column<int>(type: "int", nullable: false),
                    ItemsSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurgeLogEntry", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PurgeLogEntry_Action", "[Action] IN ('Truncated', 'Deleted', 'Dissociated', 'Blocked', 'HeldSkipped')");
                    table.CheckConstraint("CK_PurgeLogEntry_DataCategory", "[DataCategory] IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications')");
                    table.CheckConstraint("CK_PurgeLogEntry_ItemCount", "[ItemCount] >= 0");
                    table.CheckConstraint("CK_PurgeLogEntry_Origin", "([RetentionRunId] IS NOT NULL AND [ArcoRequestId] IS NULL) OR ([RetentionRunId] IS NULL AND [ArcoRequestId] IS NOT NULL)");
                    table.CheckConstraint("CK_PurgeLogEntry_Store", "[Store] IN ('Sql', 'Blob')");
                    table.ForeignKey(
                        name: "FK_PurgeLogEntry_RetentionRun",
                        columns: x => new { x.TenantId, x.RetentionRunId },
                        principalSchema: "compl",
                        principalTable: "RetentionRun",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "CIX_LegalHold",
                schema: "compl",
                table: "LegalHold",
                columns: new[] { "TenantId", "PlacedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_LegalHold_TenantId_Status_ScopeType_ScopeId",
                schema: "compl",
                table: "LegalHold",
                columns: new[] { "TenantId", "Status", "ScopeType", "ScopeId" });

            migrationBuilder.CreateIndex(
                name: "CIX_PurgeLogEntry",
                schema: "compl",
                table: "PurgeLogEntry",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PurgeLogEntry_TenantId_ArcoRequestId",
                schema: "compl",
                table: "PurgeLogEntry",
                columns: new[] { "TenantId", "ArcoRequestId" },
                filter: "[ArcoRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PurgeLogEntry_TenantId_RetentionRunId",
                schema: "compl",
                table: "PurgeLogEntry",
                columns: new[] { "TenantId", "RetentionRunId" },
                filter: "[RetentionRunId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "CIX_RetentionRun",
                schema: "compl",
                table: "RetentionRun",
                columns: new[] { "TenantId", "RunDate" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LegalHoldCategory",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "PurgeLogEntry",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "LegalHold",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "RetentionRun",
                schema: "compl");
        }
    }
}
