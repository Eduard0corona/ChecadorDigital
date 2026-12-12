using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddAnonymizerNetwork : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnonymizerNetwork",
                schema: "plat",
                columns: table => new
                {
                    Family = table.Column<byte>(type: "tinyint", nullable: false),
                    RangeStart = table.Column<byte[]>(type: "varbinary(16)", maxLength: 16, nullable: false),
                    RangeEnd = table.Column<byte[]>(type: "varbinary(16)", maxLength: 16, nullable: false),
                    Asn = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnonymizerNetwork", x => new { x.Family, x.RangeStart });
                    table.CheckConstraint("CK_AnonymizerNetwork_Asn", "[Asn] BETWEEN 1 AND 4294967295");
                    table.CheckConstraint("CK_AnonymizerNetwork_Family", "[Family] IN (4, 6)");
                    table.CheckConstraint("CK_AnonymizerNetwork_Range", "DATALENGTH([RangeStart]) = DATALENGTH([RangeEnd]) AND DATALENGTH([RangeStart]) = CASE [Family] WHEN 4 THEN 4 WHEN 6 THEN 16 END AND [RangeEnd] >= [RangeStart]");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnonymizerNetwork",
                schema: "plat");
        }
    }
}
