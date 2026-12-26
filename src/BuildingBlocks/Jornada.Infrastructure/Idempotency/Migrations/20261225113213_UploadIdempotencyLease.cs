using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Infrastructure.Idempotency.Migrations
{
    /// <summary>
    /// The key of <c>POST /imports</c> (06 ENT-IdempotencyRecord, 07 §1.4; D57, BLK-F1-009 part 9f-2a), an expansion: <c>RequestHash</c> admits null while a
    /// reservation reads its file (CK: only in progress), and <c>LeaseUntilUtc</c> is the lease of a key in progress. The code before it always writes the
    /// hash and leaves the lease null, which still means <c>CreatedAtUtc</c> plus 5 minutes.
    /// </summary>
    public partial class UploadIdempotencyLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<byte[]>(
                name: "RequestHash",
                schema: "api",
                table: "IdempotencyRecord",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(byte[]),
                oldType: "binary(32)",
                oldFixedLength: true,
                oldMaxLength: 32);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeaseUntilUtc",
                schema: "api",
                table: "IdempotencyRecord",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_IdempotencyRecord_RequestHash",
                schema: "api",
                table: "IdempotencyRecord",
                sql: "[RequestHash] IS NOT NULL OR [Status] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_IdempotencyRecord_RequestHash",
                schema: "api",
                table: "IdempotencyRecord");

            migrationBuilder.DropColumn(
                name: "LeaseUntilUtc",
                schema: "api",
                table: "IdempotencyRecord");

            migrationBuilder.AlterColumn<byte[]>(
                name: "RequestHash",
                schema: "api",
                table: "IdempotencyRecord",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: false,
                defaultValue: new byte[0],
                oldClrType: typeof(byte[]),
                oldType: "binary(32)",
                oldFixedLength: true,
                oldMaxLength: 32,
                oldNullable: true);
        }
    }
}
