using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <summary>
    /// The imports (06 ENT-ImportJob; D57, BLK-F1-009 part 9f-2a): <c>org.ImportJob</c>, <c>org.ImportJobRow</c>, the reservation <c>org.ImportUpload</c>,
    /// the receipt <c>org.ImportReceipt</c> and the counter <c>org.ImportAdmissionCounter</c>. Only new tables: nothing of the code before them changes.
    /// </summary>
    internal partial class Imports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImportAdmissionCounter",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastAdmissionSequence = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportAdmissionCounter", x => x.TenantId);
                    table.CheckConstraint("CK_ImportAdmissionCounter_Last", "[LastAdmissionSequence] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "ImportJob",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FileSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    BlobPath = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TotalRows = table.Column<int>(type: "int", nullable: false),
                    ValidRows = table.Column<int>(type: "int", nullable: false),
                    ErrorRows = table.Column<int>(type: "int", nullable: false),
                    AppliedRows = table.Column<int>(type: "int", nullable: false),
                    CommitMode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CommitRequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CommitRequestedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    AdmissionSequence = table.Column<long>(type: "bigint", nullable: true),
                    CommitResumedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HaltReason = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    HaltedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    LastProgressAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    AttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    QueuedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RetakeCount = table.Column<short>(type: "smallint", nullable: false),
                    FileDeletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    FileCleanupAttempts = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportJob", x => x.Id);
                    table.CheckConstraint("CK_ImportJob_BlobPath", "DATALENGTH([BlobPath]) = 73 AND [BlobPath] LIKE LOWER(CONVERT(char(36), [TenantId])) + '/' + REPLICATE('[0-9a-f]', 8) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 12)");
                    table.CheckConstraint("CK_ImportJob_CommitMode", "[CommitMode] IS NULL OR [CommitMode] IN ('ValidOnly', 'AllOrNothing')");
                    table.CheckConstraint("CK_ImportJob_Counts", "[TotalRows] >= 0 AND [ValidRows] >= 0 AND [ErrorRows] >= 0 AND [AppliedRows] >= 0 AND [RetakeCount] >= 0 AND [FileCleanupAttempts] >= 0");
                    table.CheckConstraint("CK_ImportJob_Kind", "[Kind] IN ('Employees', 'VacationBalances', 'ScheduleAssignments')");
                    table.CheckConstraint("CK_ImportJob_Status", "[Status] IN ('Uploaded', 'Validating', 'Validated', 'Committing', 'Committed', 'Failed', 'Expired')");
                });

            migrationBuilder.CreateTable(
                name: "ImportReceipt",
                schema: "org",
                columns: table => new
                {
                    ImportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FileSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    CommitMode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AppliedRows = table.Column<int>(type: "int", nullable: false),
                    CommittedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportReceipt", x => x.ImportJobId);
                    table.CheckConstraint("CK_ImportReceipt_AppliedRows", "[AppliedRows] >= 0");
                    table.CheckConstraint("CK_ImportReceipt_CommitMode", "[CommitMode] IN ('ValidOnly', 'AllOrNothing')");
                    table.CheckConstraint("CK_ImportReceipt_Kind", "[Kind] IN ('Employees', 'VacationBalances', 'ScheduleAssignments')");
                });

            migrationBuilder.CreateTable(
                name: "ImportJobRow",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BusinessKeySha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    ErrorsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NormalizedJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportJobRow", x => new { x.TenantId, x.ImportJobId, x.RowNumber });
                    table.CheckConstraint("CK_ImportJobRow_ErrorsJson", "[ErrorsJson] IS NULL OR ISJSON([ErrorsJson]) = 1");
                    table.CheckConstraint("CK_ImportJobRow_NormalizedJson", "[NormalizedJson] IS NULL OR ISJSON([NormalizedJson]) = 1");
                    table.CheckConstraint("CK_ImportJobRow_RowNumber", "[RowNumber] >= 1");
                    table.CheckConstraint("CK_ImportJobRow_Status", "[Status] IN ('Valid', 'Error', 'Applied', 'Isolated')");
                    table.ForeignKey(
                        name: "FK_ImportJobRow_ImportJob",
                        column: x => x.ImportJobId,
                        principalSchema: "org",
                        principalTable: "ImportJob",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ImportUpload",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BlobPath = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    LeaseUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ImportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FileDeletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    FileCleanupAttempts = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportUpload", x => x.Id);
                    table.CheckConstraint("CK_ImportUpload_BlobPath", "DATALENGTH([BlobPath]) = 73 AND [BlobPath] LIKE LOWER(CONVERT(char(36), [TenantId])) + '/' + REPLICATE('[0-9a-f]', 8) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 4) + '-' + REPLICATE('[0-9a-f]', 12)");
                    table.CheckConstraint("CK_ImportUpload_FileCleanupAttempts", "[FileCleanupAttempts] >= 0");
                    table.CheckConstraint("CK_ImportUpload_ImportJobId", "([Status] = 'Completed' AND [ImportJobId] IS NOT NULL) OR ([Status] <> 'Completed' AND [ImportJobId] IS NULL)");
                    table.CheckConstraint("CK_ImportUpload_Lease", "[LeaseUntilUtc] > [StartedAtUtc]");
                    table.CheckConstraint("CK_ImportUpload_Status", "[Status] IN ('Streaming', 'Completed', 'Aborted')");
                    table.ForeignKey(
                        name: "FK_ImportUpload_ImportJob",
                        column: x => x.ImportJobId,
                        principalSchema: "org",
                        principalTable: "ImportJob",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImportJob_TenantId_AdmissionSequence_NeverTaken",
                schema: "org",
                table: "ImportJob",
                columns: new[] { "TenantId", "AdmissionSequence" },
                filter: "[Status] = 'Committing' AND [HaltedAtUtc] IS NULL AND [AttemptId] IS NULL AND [CommitResumedByUserId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ImportJob_TenantId_Status_QueuedAtUtc",
                schema: "org",
                table: "ImportJob",
                columns: new[] { "TenantId", "Status", "QueuedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_ImportJob_TenantId_AdmissionSequence",
                schema: "org",
                table: "ImportJob",
                columns: new[] { "TenantId", "AdmissionSequence" },
                unique: true,
                filter: "[AdmissionSequence] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_ImportJob_TenantId_Kind_FileSha256_Live",
                schema: "org",
                table: "ImportJob",
                columns: new[] { "TenantId", "Kind", "FileSha256" },
                unique: true,
                filter: "[Status] IN ('Uploaded', 'Validating', 'Validated', 'Committing', 'Committed')");

            migrationBuilder.CreateIndex(
                name: "IX_ImportJobRow_ImportJobId",
                schema: "org",
                table: "ImportJobRow",
                column: "ImportJobId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportJobRow_TenantId_BusinessKeySha256",
                schema: "org",
                table: "ImportJobRow",
                columns: new[] { "TenantId", "BusinessKeySha256" })
                .Annotation("SqlServer:Include", new[] { "ImportJobId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UQ_ImportReceipt_TenantId_Kind_FileSha256",
                schema: "org",
                table: "ImportReceipt",
                columns: new[] { "TenantId", "Kind", "FileSha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportUpload_ImportJobId",
                schema: "org",
                table: "ImportUpload",
                column: "ImportJobId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportUpload_TenantId_ImportJobId",
                schema: "org",
                table: "ImportUpload",
                columns: new[] { "TenantId", "ImportJobId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportUpload_TenantId_StartedAtUtc",
                schema: "org",
                table: "ImportUpload",
                columns: new[] { "TenantId", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportUpload_TenantId_Status_LeaseUntilUtc",
                schema: "org",
                table: "ImportUpload",
                columns: new[] { "TenantId", "Status", "LeaseUntilUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ImportAdmissionCounter",
                schema: "org");

            migrationBuilder.DropTable(
                name: "ImportJobRow",
                schema: "org");

            migrationBuilder.DropTable(
                name: "ImportReceipt",
                schema: "org");

            migrationBuilder.DropTable(
                name: "ImportUpload",
                schema: "org");

            migrationBuilder.DropTable(
                name: "ImportJob",
                schema: "org");
        }
    }
}
