using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class Kiosks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Kiosk",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Mode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ShortCode = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IdentificationMethods = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PublicKeyJwk = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PublicKeyThumbprint = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    KeyStorage = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    QrSecretCipher = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    QrSecretVersion = table.Column<int>(type: "int", nullable: true),
                    QrSecretRotatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    QrStepSeconds = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)30),
                    OidcClientId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    PairedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RevokedReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Kiosk", x => x.Id);
                    table.UniqueConstraint("UQ_Kiosk_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_Kiosk_IdentificationMethods", "[IdentificationMethods] IN ('', 'Pin', 'Card', 'Pin,Card', 'EmployeeQr', 'Pin,EmployeeQr', 'Card,EmployeeQr', 'Pin,Card,EmployeeQr')");
                    table.CheckConstraint("CK_Kiosk_KeyStorage", "[KeyStorage] IS NULL OR [KeyStorage] IN ('StrongBox', 'TEE', 'SecureEnclave', 'Software')");
                    table.CheckConstraint("CK_Kiosk_Lifecycle", "([Status] <> 'Pending' OR ([PairedAtUtc] IS NULL AND [RevokedAtUtc] IS NULL)) AND ([Status] <> 'Active' OR ([PairedAtUtc] IS NOT NULL AND [RevokedAtUtc] IS NULL)) AND ([Status] <> 'Revoked' OR [RevokedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_Kiosk_Mode", "[Mode] IN ('RotatingQr', 'PunchStation', 'Both')");
                    table.CheckConstraint("CK_Kiosk_OidcClientId", "[OidcClientId] IS NULL OR [OidcClientId] = CONCAT('kiosk:', LOWER(CONVERT(char(36), [Id])))");
                    table.CheckConstraint("CK_Kiosk_Paired", "([PairedAtUtc] IS NULL AND [PublicKeyJwk] IS NULL AND [PublicKeyThumbprint] IS NULL AND [KeyStorage] IS NULL AND [QrSecretCipher] IS NULL AND [QrSecretVersion] IS NULL AND [QrSecretRotatedAtUtc] IS NULL AND [OidcClientId] IS NULL) OR ([PairedAtUtc] IS NOT NULL AND [PublicKeyJwk] IS NOT NULL AND [PublicKeyThumbprint] IS NOT NULL AND [KeyStorage] IS NOT NULL AND [QrSecretCipher] IS NOT NULL AND [QrSecretVersion] IS NOT NULL AND [QrSecretRotatedAtUtc] IS NOT NULL AND [OidcClientId] IS NOT NULL AND [QrSecretRotatedAtUtc] >= [PairedAtUtc])");
                    table.CheckConstraint("CK_Kiosk_PublicKeyJwk", "[PublicKeyJwk] IS NULL OR ISJSON([PublicKeyJwk], OBJECT) = 1");
                    table.CheckConstraint("CK_Kiosk_QrSecretVersion", "[QrSecretVersion] IS NULL OR [QrSecretVersion] >= 1");
                    table.CheckConstraint("CK_Kiosk_QrStepSeconds", "[QrStepSeconds] BETWEEN 15 AND 120");
                    table.CheckConstraint("CK_Kiosk_RevokedAtUtc", "[RevokedAtUtc] IS NULL OR [PairedAtUtc] IS NULL OR [RevokedAtUtc] >= [PairedAtUtc]");
                    table.CheckConstraint("CK_Kiosk_RevokedReason", "[RevokedReason] IS NULL OR [RevokedAtUtc] IS NOT NULL");
                    table.CheckConstraint("CK_Kiosk_ShortCode", "DATALENGTH([ShortCode]) = 4 AND [ShortCode] NOT LIKE '%[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]%'");
                    table.CheckConstraint("CK_Kiosk_Status", "[Status] IN ('Pending', 'Active', 'Revoked')");
                    table.ForeignKey(
                        name: "FK_Kiosk_WorkSite",
                        column: x => x.WorkSiteId,
                        principalSchema: "org",
                        principalTable: "WorkSite",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "KioskPairingCode",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KioskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CodeHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    UsedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KioskPairingCode", x => x.Id);
                    table.CheckConstraint("CK_KioskPairingCode_ExpiresAtUtc", "[ExpiresAtUtc] > [CreatedAtUtc] AND [ExpiresAtUtc] <= DATEADD(MINUTE, 10, [CreatedAtUtc])");
                    table.CheckConstraint("CK_KioskPairingCode_UsedAtUtc", "[UsedAtUtc] IS NULL OR ([UsedAtUtc] >= [CreatedAtUtc] AND [UsedAtUtc] <= [ExpiresAtUtc])");
                    table.ForeignKey(
                        name: "FK_KioskPairingCode_Kiosk",
                        columns: x => new { x.TenantId, x.KioskId },
                        principalSchema: "org",
                        principalTable: "Kiosk",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "KioskStatus",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KioskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastHeartbeatAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    QueueLength = table.Column<int>(type: "int", nullable: false),
                    BatteryPct = table.Column<byte>(type: "tinyint", nullable: true),
                    AppVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    DedicatedMode = table.Column<bool>(type: "bit", nullable: false),
                    LastSyncAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KioskStatus", x => new { x.TenantId, x.KioskId });
                    table.CheckConstraint("CK_KioskStatus_BatteryPct", "[BatteryPct] IS NULL OR [BatteryPct] <= 100");
                    table.CheckConstraint("CK_KioskStatus_QueueLength", "[QueueLength] >= 0");
                    table.ForeignKey(
                        name: "FK_KioskStatus_Kiosk",
                        columns: x => new { x.TenantId, x.KioskId },
                        principalSchema: "org",
                        principalTable: "Kiosk",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Kiosk_TenantId_WorkSiteId",
                schema: "org",
                table: "Kiosk",
                columns: new[] { "TenantId", "WorkSiteId" });

            migrationBuilder.CreateIndex(
                name: "IX_Kiosk_WorkSiteId",
                schema: "org",
                table: "Kiosk",
                column: "WorkSiteId");

            migrationBuilder.CreateIndex(
                name: "UQ_Kiosk_TenantId_ShortCode",
                schema: "org",
                table: "Kiosk",
                columns: new[] { "TenantId", "ShortCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KioskPairingCode_TenantId_KioskId",
                schema: "org",
                table: "KioskPairingCode",
                columns: new[] { "TenantId", "KioskId" });

            migrationBuilder.CreateIndex(
                name: "UQ_KioskPairingCode_TenantId_CodeHash",
                schema: "org",
                table: "KioskPairingCode",
                columns: new[] { "TenantId", "CodeHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KioskPairingCode",
                schema: "org");

            migrationBuilder.DropTable(
                name: "KioskStatus",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Kiosk",
                schema: "org");
        }
    }
}
