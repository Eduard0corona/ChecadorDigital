using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddAuditLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditEntry",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Seq = table.Column<long>(type: "bigint", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorRole = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SupportGrantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EntityType = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EntityId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ChangesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    IpCommitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    PrevHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    EntryHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntry", x => x.Id)
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_AuditEntry_ActorKind", "[ActorKind] IN ('User', 'System', 'Kiosk', 'Support')");
                    table.CheckConstraint("CK_AuditEntry_ChangesJson", "[ChangesJson] IS NULL OR ISJSON([ChangesJson]) = 1");
                    table.CheckConstraint("CK_AuditEntry_ScopeJson", "[ScopeJson] IS NULL OR ISJSON([ScopeJson]) = 1");
                    table.CheckConstraint("CK_AuditEntry_Seq", "[Seq] >= 1");
                    table.CheckConstraint("CK_AuditEntry_SupportGrant", "([ActorKind] = 'Support' AND [SupportGrantId] IS NOT NULL) OR ([ActorKind] <> 'Support' AND [SupportGrantId] IS NULL)");
                });

            // 05 §13.2: the clustered identity grows at the end; EF has no API for the option of a key.
            migrationBuilder.Sql("ALTER INDEX [PK_AuditEntry] ON [compl].[AuditEntry] SET (OPTIMIZE_FOR_SEQUENTIAL_KEY = ON);");

            migrationBuilder.CreateTable(
                name: "AuditEntryNetwork",
                schema: "compl",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuditEntryId = table.Column<long>(type: "bigint", nullable: false),
                    IpAddress = table.Column<byte[]>(type: "varbinary(16)", maxLength: 16, nullable: false),
                    IpSalt = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    UserAgent = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RetainUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntryNetwork", x => new { x.TenantId, x.AuditEntryId });
                    table.CheckConstraint("CK_AuditEntryNetwork_IpAddress", "DATALENGTH([IpAddress]) IN (4, 16)");
                    table.CheckConstraint("CK_AuditEntryNetwork_IpSalt", "DATALENGTH([IpSalt]) = 32");
                    table.ForeignKey(
                        name: "FK_AuditEntryNetwork_AuditEntry",
                        column: x => x.AuditEntryId,
                        principalSchema: "compl",
                        principalTable: "AuditEntry",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntry_TenantId_EntityType_EntityId",
                schema: "compl",
                table: "AuditEntry",
                columns: new[] { "TenantId", "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntry_TenantId_OccurredAtUtc",
                schema: "compl",
                table: "AuditEntry",
                columns: new[] { "TenantId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_AuditEntry_TenantId_Seq",
                schema: "compl",
                table: "AuditEntry",
                columns: new[] { "TenantId", "Seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntryNetwork_TenantId_RetainUntilUtc",
                schema: "compl",
                table: "AuditEntryNetwork",
                columns: new[] { "TenantId", "RetainUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_AuditEntryNetwork_AuditEntryId",
                schema: "compl",
                table: "AuditEntryNetwork",
                column: "AuditEntryId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditEntryNetwork",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "AuditEntry",
                schema: "compl");
        }
    }
}
