using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class RiskSignals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RiskSignal",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SignalCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Severity = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Weight = table.Column<short>(type: "smallint", nullable: false),
                    DetectedBy = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DetailJson = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RiskSignal", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_RiskSignal_Actor", "[ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL");
                    table.CheckConstraint("CK_RiskSignal_DetailJson", "[DetailJson] IS NULL OR ISJSON([DetailJson]) = 1");
                    table.CheckConstraint("CK_RiskSignal_DetectedBy", "[DetectedBy] IN ('Sync', 'Async')");
                    table.CheckConstraint("CK_RiskSignal_LedgerSeq", "([DetectedBy] = 'Sync' AND [LedgerSeq] IS NULL) OR ([DetectedBy] = 'Async' AND [LedgerSeq] IS NOT NULL AND [LedgerSeq] >= 1)");
                    table.CheckConstraint("CK_RiskSignal_Severity", "[Severity] IN ('Info', 'Low', 'Medium', 'High')");
                    table.CheckConstraint("CK_RiskSignal_SignalCode", "[SignalCode] IN ('NearDuplicate', 'OffTripDestination', 'OutsideScheduleWork', 'EvidenceReencoded', 'ClockSkewExceeded', 'PunchDuringAbsence', 'LowLocationAccuracy', 'ApproximateLocationOnly', 'SelfieQualityLow', 'SequenceGap', 'ForeignSite', 'KioskBurstPunches', 'NewDeviceLogin', 'IpLocationMismatch', 'WeakKeyStorage', 'TimeUnverifiable', 'OfflineDelayExceeded', 'OutOfSequence', 'ImpossibleTravel', 'SharedDevice', 'DeviceMismatch', 'QrTokenExpired', 'AnonymizerIp', 'DeviceIntegrityFailed', 'DeviceRevokedAfterCapture', 'KioskRevokedAfterCapture', 'NewDevice', 'EvidenceNotReceived', 'MockLocationDetected', 'QrTokenReplayed', 'KioskPinMismatch', 'FaceMismatch', 'LivenessFailed', 'KioskUnmanaged')");
                    table.CheckConstraint("CK_RiskSignal_Weight", "[Weight] >= 0");
                    table.ForeignKey(
                        name: "FK_RiskSignal_Punch",
                        column: x => x.PunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_RiskSignal",
                schema: "time",
                table: "RiskSignal",
                columns: new[] { "TenantId", "EmployeeId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_RiskSignal_PunchId",
                schema: "time",
                table: "RiskSignal",
                column: "PunchId");

            migrationBuilder.CreateIndex(
                name: "UQ_RiskSignal_PunchId_SignalCode",
                schema: "time",
                table: "RiskSignal",
                columns: new[] { "TenantId", "PunchId", "SignalCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RiskSignal",
                schema: "time");
        }
    }
}
