using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-029 part 29d: <c>rep.ExportJob</c> and <c>rep.ExportFile</c> (06 ENT-ExportJob), the exports and their files with their log (R-AUD). Their
    /// permissions and triggers come from db/security/table-classes.json (content-immutable and append-only).
    /// </summary>
    internal partial class ReportingExports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExportJob",
                schema: "rep",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ReportCode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FiltersJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LayoutId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReasonCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Reference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    IncludeSensitive = table.Column<bool>(type: "bit", nullable: false),
                    SensitiveJustification = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CutoffJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ManifestSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    ManifestKid = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    VerificationCode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RowCount = table.Column<int>(type: "int", nullable: true),
                    ErrorCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExportJob", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_ExportJob_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_ExportJob_Authority", "[Kind] <> 'Authority' OR ([TemplateId] IS NOT NULL AND [ReasonCode] IS NOT NULL AND [Reference] IS NOT NULL AND LEN([Reference]) > 0)");
                    table.CheckConstraint("CK_ExportJob_Completed", "([Status] IN ('Completed', 'Expired') AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [StartedAtUtc] AND [RowCount] IS NOT NULL AND [RowCount] >= 0) OR ([Status] NOT IN ('Completed', 'Expired') AND [CompletedAtUtc] IS NULL AND [RowCount] IS NULL)");
                    table.CheckConstraint("CK_ExportJob_CutoffJson", "ISJSON([CutoffJson], OBJECT) = 1");
                    table.CheckConstraint("CK_ExportJob_ErrorCode", "([Status] = 'Failed' AND [ErrorCode] IS NOT NULL AND LEN([ErrorCode]) > 0) OR ([Status] <> 'Failed' AND [ErrorCode] IS NULL)");
                    table.CheckConstraint("CK_ExportJob_ExpiresAtUtc", "[ExpiresAtUtc] > [RequestedAtUtc]");
                    table.CheckConstraint("CK_ExportJob_FiltersJson", "ISJSON([FiltersJson], OBJECT) = 1");
                    table.CheckConstraint("CK_ExportJob_Kind", "[Kind] IN ('Authority', 'Payroll', 'Report', 'EmployeeCertificate', 'ArcoAccess', 'TenantOffboarding')");
                    table.CheckConstraint("CK_ExportJob_ReasonCode", "[ReasonCode] IS NULL OR [ReasonCode] IN ('Inspection', 'Lawsuit', 'InternalAudit', 'EmployeeRequest', 'Other')");
                    table.CheckConstraint("CK_ExportJob_ReportCode", "([Kind] = 'Report' AND [ReportCode] IS NOT NULL AND [ReportCode] LIKE 'REP-[0-9][0-9][0-9]') OR ([Kind] <> 'Report' AND [ReportCode] IS NULL)");
                    table.CheckConstraint("CK_ExportJob_Sensitive", "([IncludeSensitive] = 1 AND [SensitiveJustification] IS NOT NULL AND LEN([SensitiveJustification]) > 0) OR ([IncludeSensitive] = 0 AND [SensitiveJustification] IS NULL)");
                    table.CheckConstraint("CK_ExportJob_Started", "([Status] IN ('Queued', 'Cancelled') AND [StartedAtUtc] IS NULL) OR ([Status] NOT IN ('Queued', 'Cancelled') AND [StartedAtUtc] IS NOT NULL AND [StartedAtUtc] >= [RequestedAtUtc])");
                    table.CheckConstraint("CK_ExportJob_Status", "[Status] IN ('Queued', 'Running', 'Completed', 'Failed', 'Cancelled', 'Expired')");
                });

            migrationBuilder.CreateTable(
                name: "ExportFile",
                schema: "rep",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BlobPath = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Sha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExportFile", x => new { x.TenantId, x.ExportJobId, x.FileName })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ExportFile_BlobPath", "DATALENGTH([BlobPath]) = 110 AND [BlobPath] LIKE LOWER(CONVERT(char(36), [TenantId])) + '/' + LOWER(CONVERT(char(36), [ExportJobId])) + '/' + REPLICATE('[0-9a-f]', 8) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 12)");
                    table.CheckConstraint("CK_ExportFile_ContentType", "LEN([ContentType]) > 0");
                    table.CheckConstraint("CK_ExportFile_FileName", "LEN([FileName]) > 0 AND [FileName] NOT LIKE '%[^a-z0-9._-]%' AND [FileName] NOT LIKE '.%'");
                    table.CheckConstraint("CK_ExportFile_SizeBytes", "[SizeBytes] >= 0");
                    table.ForeignKey(
                        name: "FK_ExportFile_ExportJob",
                        columns: x => new { x.TenantId, x.ExportJobId },
                        principalSchema: "rep",
                        principalTable: "ExportJob",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "CIX_ExportJob",
                schema: "rep",
                table: "ExportJob",
                columns: new[] { "TenantId", "RequestedAtUtc", "Id" },
                unique: true,
                descending: new[] { false, true, true })
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExportFile",
                schema: "rep");

            migrationBuilder.DropTable(
                name: "ExportJob",
                schema: "rep");
        }
    }
}
