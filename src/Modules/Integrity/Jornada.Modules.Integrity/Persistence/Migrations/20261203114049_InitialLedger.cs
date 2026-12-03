using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Integrity.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class InitialLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "integ");

            migrationBuilder.CreateTable(
                name: "ChainHead",
                schema: "integ",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastSeq = table.Column<long>(type: "bigint", nullable: false),
                    LastEntryHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    GenesisHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChainHead", x => new { x.TenantId, x.EmployeeId })
                        .Annotation("SqlServer:Clustered", true)
                        .Annotation("SqlServer:FillFactor", 90);
                    table.CheckConstraint("CK_ChainHead_LastSeq", "[LastSeq] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "LedgerEntry",
                schema: "integ",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Seq = table.Column<long>(type: "bigint", nullable: false),
                    EntryType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CanonicalBytes = table.Column<byte[]>(type: "varbinary(4000)", maxLength: 4000, nullable: false),
                    PrevHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    EntryHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerEntry", x => new { x.TenantId, x.EmployeeId, x.Seq })
                        .Annotation("SqlServer:Clustered", true)
                        .Annotation("SqlServer:FillFactor", 90);
                    table.CheckConstraint("CK_LedgerEntry_Bytes", "DATALENGTH([CanonicalBytes]) BETWEEN 2 AND 4000");
                    table.CheckConstraint("CK_LedgerEntry_EntryType", "[EntryType] IN ('PunchRecorded', 'PunchAttemptRecorded', 'PunchStatusChanged', 'PunchSignalAdded', 'PunchAnnotationAdded', 'CorrectionProposed', 'CorrectionResponded', 'CorrectionResolved', 'TimesheetAcknowledged', 'AgreementAccepted', 'ConsentRecorded')");
                    table.CheckConstraint("CK_LedgerEntry_Seq", "[Seq] >= 1");
                    table.ForeignKey(
                        name: "FK_LedgerEntry_ChainHead",
                        columns: x => new { x.TenantId, x.EmployeeId },
                        principalSchema: "integ",
                        principalTable: "ChainHead",
                        principalColumns: new[] { "TenantId", "EmployeeId" });
                });

            // 06 §10.3: the clustered key of the entries with PAGE compression. EF has no API for the compression of a key; the table is empty here.
            migrationBuilder.Sql("ALTER INDEX [PK_LedgerEntry] ON [integ].[LedgerEntry] REBUILD WITH (DATA_COMPRESSION = PAGE, FILLFACTOR = 90);");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntry_TenantId_RecordedAtUtc",
                schema: "integ",
                table: "LedgerEntry",
                columns: new[] { "TenantId", "RecordedAtUtc" })
                .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "EmployerId", "Seq", "EntryHash" });

            // 06 §10.3: the index of the leaves of the daily anchor grows with the instant; the option relieves the contention of its last page. EF has no API for it.
            migrationBuilder.Sql("ALTER INDEX [IX_LedgerEntry_TenantId_RecordedAtUtc] ON [integ].[LedgerEntry] SET (OPTIMIZE_FOR_SEQUENTIAL_KEY = ON);");

            migrationBuilder.CreateIndex(
                name: "UQ_LedgerEntry_TenantId_EntryType_SourceId",
                schema: "integ",
                table: "LedgerEntry",
                columns: new[] { "TenantId", "EntryType", "SourceId" },
                unique: true)
                .Annotation("SqlServer:DataCompression", DataCompressionType.Page);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LedgerEntry",
                schema: "integ");

            migrationBuilder.DropTable(
                name: "ChainHead",
                schema: "integ");
        }
    }
}
