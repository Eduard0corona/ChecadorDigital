using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class CanonicalPunchAndItsProjections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClockSkewSeconds",
                schema: "time",
                table: "Punch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "EnvelopeSha256",
                schema: "time",
                table: "Punch",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Folio",
                schema: "time",
                table: "Punch",
                type: "varchar(13)",
                unicode: false,
                maxLength: 13,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<short>(
                name: "InitialRiskScore",
                schema: "time",
                table: "Punch",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InitialStatus",
                schema: "time",
                table: "Punch",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<bool>(
                name: "IsCaptureTimeZoneInferred",
                schema: "time",
                table: "Punch",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "JustificationRequired",
                schema: "time",
                table: "Punch",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LedgerSeq",
                schema: "time",
                table: "Punch",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MethodResultsJson",
                schema: "time",
                table: "Punch",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReferenceTimeZone",
                schema: "time",
                table: "Punch",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<int>(
                name: "SyncDelaySeconds",
                schema: "time",
                table: "Punch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationOutcome",
                schema: "time",
                table: "Punch",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "WorkMode",
                schema: "time",
                table: "Punch",
                type: "varchar(8)",
                unicode: false,
                maxLength: 8,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "EmployeePunchState",
                schema: "time",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastPunchType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LastTrustedOccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    WorkState = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OpenWorkdayExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeePunchState", x => new { x.TenantId, x.EmployeeId })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_EmployeePunchState_LastPunchType", "[LastPunchType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_EmployeePunchState_OpenWorkday", "([WorkState] = 'Off' AND [OpenWorkdayExpiresAtUtc] IS NULL) OR ([WorkState] <> 'Off' AND [OpenWorkdayExpiresAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_EmployeePunchState_WorkState", "[WorkState] IN ('Off', 'Working', 'OnBreak')");
                });

            migrationBuilder.CreateTable(
                name: "PunchAttempt",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Channel = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TrustedOccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Reason = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EnvelopeSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchAttempt", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchAttempt_ActorKind", "[ActorKind] IN ('User', 'System', 'Kiosk', 'Support')");
                    table.CheckConstraint("CK_PunchAttempt_Channel", "[Channel] = 'Web'");
                    table.CheckConstraint("CK_PunchAttempt_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_PunchAttempt_PunchType", "[PunchType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_PunchAttempt_Reason", "[Reason] IN ('InactiveEmployment', 'QrSignatureInvalid', 'DeviceRevokedBeforeCapture', 'KioskRevokedBeforeCapture', 'ChannelNotAllowed')");
                    table.CheckConstraint("CK_PunchAttempt_User", "[ActorKind] <> 'User' OR [ActorUserId] IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "PunchView",
                schema: "time",
                columns: table => new
                {
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalOccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    EffectiveOccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    EffectivePunchType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CurrentStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    StatusReasonCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RiskScore = table.Column<short>(type: "smallint", nullable: false),
                    MaxSeverity = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    IsCorrected = table.Column<bool>(type: "bit", nullable: false),
                    IsDisputed = table.Column<bool>(type: "bit", nullable: false),
                    OpenCorrectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HasEvidence = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchView", x => x.PunchId)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchView_CurrentStatus", "[CurrentStatus] IN ('Valid', 'UnderReview', 'Invalidated')");
                    table.CheckConstraint("CK_PunchView_EffectivePunchType", "[EffectivePunchType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_PunchView_MaxSeverity", "[MaxSeverity] IS NULL OR [MaxSeverity] IN ('Info', 'Low', 'Medium', 'High')");
                    table.CheckConstraint("CK_PunchView_RiskScore", "[RiskScore] >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Punch_TenantId_Folio",
                schema: "time",
                table: "Punch",
                columns: new[] { "TenantId", "Folio" })
                .Annotation("SqlServer:FillFactor", 90);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_Canonical",
                schema: "time",
                table: "Punch",
                sql: "([Folio] IS NULL AND [SyncDelaySeconds] IS NULL AND [IsCaptureTimeZoneInferred] IS NULL AND [ReferenceTimeZone] IS NULL AND [WorkMode] IS NULL AND [VerificationOutcome] IS NULL AND [MethodResultsJson] IS NULL AND [InitialStatus] IS NULL AND [InitialRiskScore] IS NULL AND [JustificationRequired] IS NULL AND [LedgerSeq] IS NULL AND [EnvelopeSha256] IS NULL AND [ClockSkewSeconds] IS NULL) OR ([Folio] IS NOT NULL AND [SyncDelaySeconds] IS NOT NULL AND [IsCaptureTimeZoneInferred] IS NOT NULL AND [ReferenceTimeZone] IS NOT NULL AND [WorkMode] IS NOT NULL AND [VerificationOutcome] IS NOT NULL AND [MethodResultsJson] IS NOT NULL AND [InitialStatus] IS NOT NULL AND [InitialRiskScore] IS NOT NULL AND [JustificationRequired] IS NOT NULL AND [LedgerSeq] IS NOT NULL AND [EnvelopeSha256] IS NOT NULL AND [EmployerId] IS NOT NULL AND [WorkSiteId] IS NOT NULL AND ([DeviceWallClock] IS NULL OR [ClockSkewSeconds] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_ClockSkew",
                schema: "time",
                table: "Punch",
                sql: "[ClockSkewSeconds] IS NULL OR [DeviceWallClock] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_Folio",
                schema: "time",
                table: "Punch",
                sql: "[Folio] IS NULL OR [Folio] LIKE 'J-[0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z]-[0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z][0-9A-HJKMNP-TV-Z]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_InitialRiskScore",
                schema: "time",
                table: "Punch",
                sql: "[InitialRiskScore] IS NULL OR [InitialRiskScore] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_InitialStatus",
                schema: "time",
                table: "Punch",
                sql: "[InitialStatus] IS NULL OR [InitialStatus] IN ('Valid', 'UnderReview')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_LedgerSeq",
                schema: "time",
                table: "Punch",
                sql: "[LedgerSeq] IS NULL OR [LedgerSeq] >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_MethodResultsJson",
                schema: "time",
                table: "Punch",
                sql: "[MethodResultsJson] IS NULL OR ISJSON([MethodResultsJson]) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_SyncDelay",
                schema: "time",
                table: "Punch",
                sql: "[SyncDelaySeconds] IS NULL OR [SyncDelaySeconds] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_VerificationOutcome",
                schema: "time",
                table: "Punch",
                sql: "[VerificationOutcome] IS NULL OR [VerificationOutcome] IN ('Pass', 'Fail', 'Indeterminate', 'Pending')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_WorkMode",
                schema: "time",
                table: "Punch",
                sql: "[WorkMode] IS NULL OR [WorkMode] IN ('OnSite', 'Remote', 'Field')");

            migrationBuilder.CreateIndex(
                name: "CIX_PunchAttempt",
                schema: "time",
                table: "PunchAttempt",
                columns: new[] { "TenantId", "EmployeeId", "TrustedOccurredAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true)
                .Annotation("SqlServer:FillFactor", 90);

            migrationBuilder.CreateIndex(
                name: "UQ_PunchAttempt_TenantId_ClientPunchId",
                schema: "time",
                table: "PunchAttempt",
                columns: new[] { "TenantId", "ClientPunchId" },
                unique: true)
                .Annotation("SqlServer:FillFactor", 90);

            migrationBuilder.CreateIndex(
                name: "CIX_PunchView",
                schema: "time",
                table: "PunchView",
                columns: new[] { "TenantId", "EmployeeId", "OriginalOccurredAtUtc", "PunchId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PunchView_UnderReview",
                schema: "time",
                table: "PunchView",
                columns: new[] { "TenantId", "CurrentStatus", "EffectiveOccurredAtUtc" },
                filter: "[CurrentStatus] = 'UnderReview'")
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "MaxSeverity", "RiskScore" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeePunchState",
                schema: "time");

            migrationBuilder.DropTable(
                name: "PunchAttempt",
                schema: "time");

            migrationBuilder.DropTable(
                name: "PunchView",
                schema: "time");

            migrationBuilder.DropIndex(
                name: "IX_Punch_TenantId_Folio",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_Canonical",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_ClockSkew",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_Folio",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_InitialRiskScore",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_InitialStatus",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_LedgerSeq",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_MethodResultsJson",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_SyncDelay",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_VerificationOutcome",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_WorkMode",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "ClockSkewSeconds",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "EnvelopeSha256",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "Folio",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "InitialRiskScore",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "InitialStatus",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "IsCaptureTimeZoneInferred",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "JustificationRequired",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "LedgerSeq",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "MethodResultsJson",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "ReferenceTimeZone",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "SyncDelaySeconds",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "VerificationOutcome",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "WorkMode",
                schema: "time",
                table: "Punch");
        }
    }
}
