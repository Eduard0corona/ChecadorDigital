using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Notifications.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-021 part 21g-2 (expand): <c>notif.MissingPunchReconciliation</c> (06 ENT-MissingPunchReconciliation), the state of the reconciliation of the
    /// notices of escalated missing punches of each tenant: its cutoff, the checkpoints of its three parts as <c>{escalatedAt, occurrenceId}</c> and how its
    /// last run ended. It only adds a table: the code before it neither reads nor writes it.
    /// </summary>
    internal partial class NotificationReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MissingPunchReconciliation",
                schema: "notif",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CutoffUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    InitialCheckpointJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    InitialCompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    PeriodicCheckpointJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    BackupCheckpointJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    BackupPassCompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    LastRunAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    Attempts = table.Column<short>(type: "smallint", nullable: false),
                    LastErrorCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MissingPunchReconciliation", x => x.TenantId)
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_MissingPunchReconciliation_Attempts", "[Attempts] >= 0 AND (([Attempts] = 0 AND [LastErrorCode] IS NULL) OR ([Attempts] > 0 AND [LastErrorCode] IS NOT NULL))");
                    table.CheckConstraint("CK_MissingPunchReconciliation_BackupCheckpointJson", "[BackupCheckpointJson] IS NULL OR (LEN([BackupCheckpointJson]) <= 128 AND ISJSON([BackupCheckpointJson], OBJECT) = 1 AND TRY_CONVERT(datetimeoffset(7), JSON_VALUE([BackupCheckpointJson], '$.escalatedAt'), 127) IS NOT NULL AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([BackupCheckpointJson], '$.occurrenceId')) IS NOT NULL AND [BackupCheckpointJson] = CONCAT(N'{\"escalatedAt\":\"', JSON_VALUE([BackupCheckpointJson], '$.escalatedAt'), N'\",\"occurrenceId\":\"', JSON_VALUE([BackupCheckpointJson], '$.occurrenceId'), N'\"}') AND RIGHT([BackupCheckpointJson], 1) = N'}')");
                    table.CheckConstraint("CK_MissingPunchReconciliation_InitialCheckpointJson", "[InitialCheckpointJson] IS NULL OR (LEN([InitialCheckpointJson]) <= 128 AND ISJSON([InitialCheckpointJson], OBJECT) = 1 AND TRY_CONVERT(datetimeoffset(7), JSON_VALUE([InitialCheckpointJson], '$.escalatedAt'), 127) IS NOT NULL AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([InitialCheckpointJson], '$.occurrenceId')) IS NOT NULL AND [InitialCheckpointJson] = CONCAT(N'{\"escalatedAt\":\"', JSON_VALUE([InitialCheckpointJson], '$.escalatedAt'), N'\",\"occurrenceId\":\"', JSON_VALUE([InitialCheckpointJson], '$.occurrenceId'), N'\"}') AND RIGHT([InitialCheckpointJson], 1) = N'}')");
                    table.CheckConstraint("CK_MissingPunchReconciliation_InitialCompleted", "[InitialCompletedAtUtc] IS NULL OR [InitialCheckpointJson] IS NULL");
                    table.CheckConstraint("CK_MissingPunchReconciliation_LastErrorCode", "[LastErrorCode] IS NULL OR (LEN([LastErrorCode]) > 0 AND [LastErrorCode] NOT LIKE '%[^A-Za-z0-9]%')");
                    table.CheckConstraint("CK_MissingPunchReconciliation_PeriodicCheckpointJson", "[PeriodicCheckpointJson] IS NULL OR (LEN([PeriodicCheckpointJson]) <= 128 AND ISJSON([PeriodicCheckpointJson], OBJECT) = 1 AND TRY_CONVERT(datetimeoffset(7), JSON_VALUE([PeriodicCheckpointJson], '$.escalatedAt'), 127) IS NOT NULL AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([PeriodicCheckpointJson], '$.occurrenceId')) IS NOT NULL AND [PeriodicCheckpointJson] = CONCAT(N'{\"escalatedAt\":\"', JSON_VALUE([PeriodicCheckpointJson], '$.escalatedAt'), N'\",\"occurrenceId\":\"', JSON_VALUE([PeriodicCheckpointJson], '$.occurrenceId'), N'\"}') AND RIGHT([PeriodicCheckpointJson], 1) = N'}')");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MissingPunchReconciliation",
                schema: "notif");
        }
    }
}
