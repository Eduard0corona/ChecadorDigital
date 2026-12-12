using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddMunicipality : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Municipality",
                schema: "plat",
                columns: table => new
                {
                    Code = table.Column<string>(type: "char(5)", unicode: false, fixedLength: true, maxLength: 5, nullable: false, collation: "Latin1_General_100_BIN2"),
                    StateCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    StateAbbrev = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    TimeZone = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Boundary = table.Column<Geometry>(type: "geography", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Municipality", x => x.Code);
                    table.CheckConstraint("CK_Municipality_Code", "[Code] LIKE '[0-3][0-9][0-9][0-9][0-9]'");
                    table.CheckConstraint("CK_Municipality_StateCode", "[StateCode] = LEFT([Code], 2) AND [StateCode] BETWEEN '01' AND '32'");
                });

            // 06 ENT-Municipality: "Boundary geography (índice espacial)", for the STIntersects of the locator. EF Core does not model spatial indexes; the
            // clustered primary key it needs is PK_Municipality.
            migrationBuilder.Sql("CREATE SPATIAL INDEX [SIX_Municipality_Boundary] ON [plat].[Municipality] ([Boundary]) USING GEOGRAPHY_AUTO_GRID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Municipality",
                schema: "plat");
        }
    }
}
