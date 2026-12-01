using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Infrastructure.Identity.Migrations
{
    /// <inheritdoc />
    public partial class UniquePhoneNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "PhoneNumberIndex",
                schema: "identity",
                table: "User",
                column: "PhoneNumber",
                unique: true,
                filter: "[PhoneNumber] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_User_PhoneNumber",
                schema: "identity",
                table: "User",
                sql: "[PhoneNumber] IS NULL OR (LEN([PhoneNumber]) BETWEEN 9 AND 16 AND [PhoneNumber] COLLATE Latin1_General_100_BIN2 LIKE '+[1-9]%' AND SUBSTRING([PhoneNumber], 2, 15) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "PhoneNumberIndex",
                schema: "identity",
                table: "User");

            migrationBuilder.DropCheckConstraint(
                name: "CK_User_PhoneNumber",
                schema: "identity",
                table: "User");
        }
    }
}
