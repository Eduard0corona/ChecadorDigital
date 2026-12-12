using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class RejectedSubmissionLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RejectedSubmission",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Reason = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ClaimedEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClientPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EnvelopeSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RejectedSubmission", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_RejectedSubmission_Reason", "[Reason] IN ('SignatureInvalid', 'UnknownDevice', 'MalformedEnvelope', 'EmployeeDeviceMismatch', 'KioskTokenInvalid', 'ClientPunchIdConflict')");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_RejectedSubmission",
                schema: "time",
                table: "RejectedSubmission",
                columns: new[] { "TenantId", "ReceivedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RejectedSubmission",
                schema: "time");
        }
    }
}
