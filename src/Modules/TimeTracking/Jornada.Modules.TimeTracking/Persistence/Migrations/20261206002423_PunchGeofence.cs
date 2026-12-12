using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchGeofence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GeofenceDistanceM",
                schema: "time",
                table: "Punch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GeofenceResult",
                schema: "time",
                table: "Punch",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<Guid>(
                name: "GeofenceVersionId",
                schema: "time",
                table: "Punch",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_Geofence",
                schema: "time",
                table: "Punch",
                sql: "([GeofenceResult] IS NULL AND [GeofenceVersionId] IS NULL AND [GeofenceDistanceM] IS NULL) OR ([LedgerSeq] IS NOT NULL AND (([GeofenceVersionId] IS NULL AND [GeofenceDistanceM] IS NULL AND [GeofenceResult] = 'Indeterminate') OR ([GeofenceResult] IS NOT NULL AND [GeofenceVersionId] IS NOT NULL AND [GeofenceDistanceM] IS NOT NULL AND ([GeofenceResult] <> 'Inside' OR [GeofenceDistanceM] = 0))))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_GeofenceDistance",
                schema: "time",
                table: "Punch",
                sql: "[GeofenceDistanceM] IS NULL OR ([GeofenceDistanceM] >= 0 AND [GeofenceDistanceM] % 100 = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_GeofenceResult",
                schema: "time",
                table: "Punch",
                sql: "[GeofenceResult] IS NULL OR [GeofenceResult] IN ('Inside', 'Outside', 'Indeterminate')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_Geofence",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_GeofenceDistance",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_GeofenceResult",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "GeofenceDistanceM",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "GeofenceResult",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "GeofenceVersionId",
                schema: "time",
                table: "Punch");
        }
    }
}
