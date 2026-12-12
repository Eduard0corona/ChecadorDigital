using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "LocationCommitment",
                schema: "time",
                table: "Punch",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MunicipalityCode",
                schema: "time",
                table: "Punch",
                type: "char(5)",
                unicode: false,
                fixedLength: true,
                maxLength: 5,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "PunchLocation",
                schema: "time",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CapturedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CoordinatesCipher = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    Salt = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    KeyVersion = table.Column<int>(type: "int", nullable: true),
                    AccuracyM = table.Column<int>(type: "int", nullable: true),
                    IsMocked = table.Column<bool>(type: "bit", nullable: false),
                    IsApproximate = table.Column<bool>(type: "bit", nullable: false),
                    DistanceToGeofenceM = table.Column<int>(type: "int", nullable: true),
                    RetainUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    SuppressedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchLocation", x => new { x.TenantId, x.PunchId })
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchLocation_Accuracy", "[AccuracyM] IS NULL OR [AccuracyM] >= 0");
                    table.CheckConstraint("CK_PunchLocation_DistanceToGeofence", "[DistanceToGeofenceM] IS NULL OR [DistanceToGeofenceM] >= 0");
                    table.CheckConstraint("CK_PunchLocation_Retention", "[RetainUntilUtc] > [CapturedAtUtc]");
                    table.CheckConstraint("CK_PunchLocation_Salt", "[CoordinatesCipher] IS NULL OR ([Salt] IS NOT NULL AND [KeyVersion] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_PunchLocation_Punch",
                        column: x => x.PunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_LocationCommitment",
                schema: "time",
                table: "Punch",
                sql: "[LocationCommitment] IS NULL OR [LedgerSeq] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_MunicipalityCode",
                schema: "time",
                table: "Punch",
                sql: "[MunicipalityCode] IS NULL OR ([LocationCommitment] IS NOT NULL AND [MunicipalityCode] LIKE '[0-9][0-9][0-9][0-9][0-9]')");

            migrationBuilder.CreateIndex(
                name: "CIX_PunchLocation",
                schema: "time",
                table: "PunchLocation",
                columns: new[] { "TenantId", "CapturedAtUtc", "PunchId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PunchLocation_TenantId_RetainUntilUtc",
                schema: "time",
                table: "PunchLocation",
                columns: new[] { "TenantId", "RetainUntilUtc" },
                filter: "[CoordinatesCipher] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchLocation_PunchId",
                schema: "time",
                table: "PunchLocation",
                column: "PunchId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PunchLocation",
                schema: "time");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_LocationCommitment",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_MunicipalityCode",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "LocationCommitment",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "MunicipalityCode",
                schema: "time",
                table: "Punch");
        }
    }
}
