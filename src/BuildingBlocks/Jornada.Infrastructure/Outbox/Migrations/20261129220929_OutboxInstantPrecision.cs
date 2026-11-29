using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Infrastructure.Outbox.Migrations
{
    /// <inheritdoc />
    public partial class OutboxInstantPrecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The filtered index of pending messages depends on AvailableAtUtc and ProcessedAtUtc: SQL Server refuses to alter them while it exists.
            migrationBuilder.DropIndex(
                name: "IX_OutboxMessage_Pending",
                schema: "outbox",
                table: "OutboxMessage");

            migrationBuilder.AlterColumn<DateTime>(
                name: "ProcessedAtUtc",
                schema: "outbox",
                table: "OutboxMessage",
                type: "datetime2(3)",
                precision: 3,
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "datetime2",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "OccurredAtUtc",
                schema: "outbox",
                table: "OutboxMessage",
                type: "datetime2(3)",
                precision: 3,
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2");

            migrationBuilder.AlterColumn<DateTime>(
                name: "AvailableAtUtc",
                schema: "outbox",
                table: "OutboxMessage",
                type: "datetime2(3)",
                precision: 3,
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2");

            migrationBuilder.AlterColumn<DateTime>(
                name: "ProcessedAtUtc",
                schema: "outbox",
                table: "InboxMessage",
                type: "datetime2(3)",
                precision: 3,
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_Pending",
                schema: "outbox",
                table: "OutboxMessage",
                columns: new[] { "AvailableAtUtc", "Id" },
                filter: "[ProcessedAtUtc] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The filtered index of pending messages depends on AvailableAtUtc and ProcessedAtUtc: SQL Server refuses to alter them while it exists.
            migrationBuilder.DropIndex(
                name: "IX_OutboxMessage_Pending",
                schema: "outbox",
                table: "OutboxMessage");

            migrationBuilder.AlterColumn<DateTime>(
                name: "ProcessedAtUtc",
                schema: "outbox",
                table: "OutboxMessage",
                type: "datetime2",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "datetime2(3)",
                oldPrecision: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "OccurredAtUtc",
                schema: "outbox",
                table: "OutboxMessage",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2(3)",
                oldPrecision: 3);

            migrationBuilder.AlterColumn<DateTime>(
                name: "AvailableAtUtc",
                schema: "outbox",
                table: "OutboxMessage",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2(3)",
                oldPrecision: 3);

            migrationBuilder.AlterColumn<DateTime>(
                name: "ProcessedAtUtc",
                schema: "outbox",
                table: "InboxMessage",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2(3)",
                oldPrecision: 3);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_Pending",
                schema: "outbox",
                table: "OutboxMessage",
                columns: new[] { "AvailableAtUtc", "Id" },
                filter: "[ProcessedAtUtc] IS NULL");
        }
    }
}
