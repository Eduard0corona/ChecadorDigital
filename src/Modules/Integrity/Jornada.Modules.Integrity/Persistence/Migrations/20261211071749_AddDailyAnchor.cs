using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Integrity.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddDailyAnchor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyAnchor",
                schema: "integ",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AnchorSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    PrevAnchorSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    TenantRoot = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    AuditSeq = table.Column<long>(type: "bigint", nullable: false),
                    AuditEntryHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    LeafTotal = table.Column<int>(type: "int", nullable: false),
                    BlobPath = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BlobVersionId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    BlobETag = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    GeneratedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Generator = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    VerificationStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2")
                        .Annotation("Relational:DefaultConstraintName", "DF_DailyAnchor_VerificationStatus")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyAnchor", x => new { x.TenantId, x.AnchorDate })
                        .Annotation("SqlServer:Clustered", true)
                        .Annotation("SqlServer:FillFactor", 90);
                    table.CheckConstraint("CK_DailyAnchor_AuditSeq", "[AuditSeq] >= 0");
                    table.CheckConstraint("CK_DailyAnchor_BlobPath", "DATALENGTH([BlobPath]) = 70 AND [BlobPath] = 'anchors/v1/' + LOWER(CONVERT(char(36), [TenantId])) + '/' + CONVERT(char(10), [AnchorDate], 111) + '/anchor.json'");
                    table.CheckConstraint("CK_DailyAnchor_LeafTotal", "[LeafTotal] >= 0");
                    table.CheckConstraint("CK_DailyAnchor_VerificationStatus", "[VerificationStatus] IN ('Pending', 'Ok', 'Mismatch')");
                    table.CheckConstraint("CK_DailyAnchor_Verified", "([VerificationStatus] = 'Pending' AND [VerifiedAtUtc] IS NULL) OR ([VerificationStatus] <> 'Pending' AND [VerifiedAtUtc] IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "DailyMerkleRoot",
                schema: "integ",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeafCount = table.Column<int>(type: "int", nullable: false),
                    MerkleRoot = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    LeavesBlobPath = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LeavesSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyMerkleRoot", x => new { x.TenantId, x.AnchorDate, x.EmployerId })
                        .Annotation("SqlServer:Clustered", true)
                        .Annotation("SqlServer:FillFactor", 90);
                    table.CheckConstraint("CK_DailyMerkleRoot_LeafCount", "[LeafCount] >= 0");
                    table.CheckConstraint("CK_DailyMerkleRoot_LeavesBlobPath", "DATALENGTH([LeavesBlobPath]) = 111 AND [LeavesBlobPath] = 'anchors/v1/' + LOWER(CONVERT(char(36), [TenantId])) + '/' + CONVERT(char(10), [AnchorDate], 111) + '/leaves/' + LOWER(CONVERT(char(36), [EmployerId])) + '.jsonl.gz'");
                    table.ForeignKey(
                        name: "FK_DailyMerkleRoot_DailyAnchor",
                        columns: x => new { x.TenantId, x.AnchorDate },
                        principalSchema: "integ",
                        principalTable: "DailyAnchor",
                        principalColumns: new[] { "TenantId", "AnchorDate" });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyMerkleRoot",
                schema: "integ");

            migrationBuilder.DropTable(
                name: "DailyAnchor",
                schema: "integ");
        }
    }
}
