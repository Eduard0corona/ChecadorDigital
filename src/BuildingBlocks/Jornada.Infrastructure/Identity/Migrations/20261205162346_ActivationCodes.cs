using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Infrastructure.Identity.Migrations
{
    /// <summary>
    /// The table <c>identity.ActivationCode</c> (06 ENT-ActivationCode, 05 §8.4, BLK-F1-009 part 9a): the codes of one use with which the workers activate
    /// their accounts, kept only as the HMAC of the code and the employee number. Its permissions are in <c>db/security/050_identity.sql</c>: the API
    /// inserts and revokes without reading the hash. Additive (expand only).
    /// </summary>
    public partial class ActivationCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivationCode",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CodeHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    Channel = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RedeemedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    Attempts = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivationCode", x => x.Id);
                    table.CheckConstraint("CK_ActivationCode_Attempts", "[Attempts] >= 0");
                    table.CheckConstraint("CK_ActivationCode_Channel", "[Channel] COLLATE Latin1_General_100_BIN2 IN ('Email', 'Sms', 'Printed')");
                    table.CheckConstraint("CK_ActivationCode_Ended", "[RedeemedAtUtc] IS NULL OR [RevokedAtUtc] IS NULL");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActivationCode_CodeHash",
                schema: "identity",
                table: "ActivationCode",
                column: "CodeHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivationCode_TenantId_EmployeeId",
                schema: "identity",
                table: "ActivationCode",
                columns: new[] { "TenantId", "EmployeeId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivationCode",
                schema: "identity");
        }
    }
}
