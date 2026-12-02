using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class InitialProvisionalPunch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "time");

            migrationBuilder.CreateTable(
                name: "Punch",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BreakType = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Channel = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CapturedOffline = table.Column<bool>(type: "bit", nullable: false),
                    TrustedOccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    TrustedTimeSource = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeviceWallClock = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    TimeEvidenceStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CaptureTimeZone = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AppVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Punch", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_Punch_BreakType", "[BreakType] IS NULL OR ([PunchType] = 'BreakStart' AND [BreakType] IN ('Meal', 'Rest', 'Personal', 'Lactation', 'UncountedTravel'))");
                    table.CheckConstraint("CK_Punch_Channel", "[Channel] = 'Web'");
                    table.CheckConstraint("CK_Punch_Online", "[CapturedOffline] = 0");
                    table.CheckConstraint("CK_Punch_PunchType", "[PunchType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_Punch_ServerReceipt", "[TrustedOccurredAtUtc] = [ReceivedAtUtc]");
                    table.CheckConstraint("CK_Punch_TimeEvidenceStatus", "[TimeEvidenceStatus] = 'ServerObserved'");
                    table.CheckConstraint("CK_Punch_TrustedTimeSource", "[TrustedTimeSource] = 'ServerReceipt'");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_Punch",
                schema: "time",
                table: "Punch",
                columns: new[] { "TenantId", "EmployeeId", "TrustedOccurredAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true)
                .Annotation("SqlServer:FillFactor", 90);

            migrationBuilder.CreateIndex(
                name: "UQ_Punch_TenantId_ClientPunchId",
                schema: "time",
                table: "Punch",
                columns: new[] { "TenantId", "ClientPunchId" },
                unique: true)
                .Annotation("SqlServer:FillFactor", 90);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Punch",
                schema: "time");
        }
    }
}
