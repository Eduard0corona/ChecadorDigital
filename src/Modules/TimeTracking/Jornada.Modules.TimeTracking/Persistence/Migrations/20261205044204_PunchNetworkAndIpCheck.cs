using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchNetworkAndIpCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AllowedIpRangeId",
                schema: "time",
                table: "Punch",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "IpCommitment",
                schema: "time",
                table: "Punch",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PunchNetwork",
                schema: "time",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CapturedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    IpAddress = table.Column<byte[]>(type: "varbinary(16)", maxLength: 16, nullable: false),
                    IpSalt = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    UserAgent = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    IsAnonymizer = table.Column<bool>(type: "bit", nullable: false),
                    RetainUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchNetwork", x => new { x.TenantId, x.PunchId })
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchNetwork_IpAddress", "DATALENGTH([IpAddress]) IN (4, 16)");
                    table.CheckConstraint("CK_PunchNetwork_Retention", "[RetainUntilUtc] > [CapturedAtUtc]");
                    table.ForeignKey(
                        name: "FK_PunchNetwork_Punch",
                        column: x => x.PunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_AllowedIpRangeId",
                schema: "time",
                table: "Punch",
                sql: "[AllowedIpRangeId] IS NULL OR [LedgerSeq] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_IpCommitment",
                schema: "time",
                table: "Punch",
                sql: "[IpCommitment] IS NULL OR [LedgerSeq] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "CIX_PunchNetwork",
                schema: "time",
                table: "PunchNetwork",
                columns: new[] { "TenantId", "CapturedAtUtc", "PunchId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UQ_PunchNetwork_PunchId",
                schema: "time",
                table: "PunchNetwork",
                column: "PunchId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PunchNetwork",
                schema: "time");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_AllowedIpRangeId",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_IpCommitment",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "AllowedIpRangeId",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "IpCommitment",
                schema: "time",
                table: "Punch");
        }
    }
}
