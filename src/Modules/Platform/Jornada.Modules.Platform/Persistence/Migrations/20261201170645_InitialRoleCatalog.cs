using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class InitialRoleCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "plat");

            migrationBuilder.CreateTable(
                name: "Role",
                schema: "plat",
                columns: table => new
                {
                    Code = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RequiresMfa = table.Column<bool>(type: "bit", nullable: false),
                    IsDerived = table.Column<bool>(type: "bit", nullable: false),
                    AggregatesOnly = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Role", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "RolePermission",
                schema: "plat",
                columns: table => new
                {
                    RoleCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Permission = table.Column<string>(type: "varchar(96)", unicode: false, maxLength: 96, nullable: false),
                    DefaultScope = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermission", x => new { x.RoleCode, x.Permission });
                    table.ForeignKey(
                        name: "FK_RolePermission_Role_RoleCode",
                        column: x => x.RoleCode,
                        principalSchema: "plat",
                        principalTable: "Role",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RolePermission",
                schema: "plat");

            migrationBuilder.DropTable(
                name: "Role",
                schema: "plat");
        }
    }
}
