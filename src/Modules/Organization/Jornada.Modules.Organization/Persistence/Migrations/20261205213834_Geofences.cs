using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class Geofences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Geofence",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Geofence", x => x.Id);
                    table.CheckConstraint("CK_Geofence_Status", "[Status] IN ('Active', 'Inactive')");
                    table.ForeignKey(
                        name: "FK_Geofence_WorkSite",
                        column: x => x.WorkSiteId,
                        principalSchema: "org",
                        principalTable: "WorkSite",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "GeofenceVersion",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GeofenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Shape = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CenterLatitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    CenterLongitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                    RadiusM = table.Column<int>(type: "int", nullable: true),
                    Area = table.Column<Geometry>(type: "geography", nullable: false),
                    GeoJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidFromUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ValidToUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeofenceVersion", x => x.Id);
                    table.CheckConstraint("CK_GeofenceVersion_Center", "[CenterLatitude] IS NULL OR ([CenterLatitude] BETWEEN -90 AND 90 AND [CenterLongitude] BETWEEN -180 AND 180)");
                    table.CheckConstraint("CK_GeofenceVersion_Circle", "([Shape] = 'Circle' AND [CenterLatitude] IS NOT NULL AND [CenterLongitude] IS NOT NULL AND [RadiusM] IS NOT NULL) OR ([Shape] = 'Polygon' AND [CenterLatitude] IS NULL AND [CenterLongitude] IS NULL AND [RadiusM] IS NULL)");
                    table.CheckConstraint("CK_GeofenceVersion_GeoJson", "ISJSON([GeoJson], OBJECT) = 1");
                    table.CheckConstraint("CK_GeofenceVersion_RadiusM", "[RadiusM] IS NULL OR [RadiusM] >= 30");
                    table.CheckConstraint("CK_GeofenceVersion_Shape", "[Shape] IN ('Circle', 'Polygon')");
                    table.CheckConstraint("CK_GeofenceVersion_Validity", "[ValidToUtc] IS NULL OR [ValidToUtc] >= [ValidFromUtc]");
                    table.ForeignKey(
                        name: "FK_GeofenceVersion_Geofence",
                        column: x => x.GeofenceId,
                        principalSchema: "org",
                        principalTable: "Geofence",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Geofence_TenantId_WorkSiteId_Name",
                schema: "org",
                table: "Geofence",
                columns: new[] { "TenantId", "WorkSiteId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_Geofence_WorkSiteId",
                schema: "org",
                table: "Geofence",
                column: "WorkSiteId");

            migrationBuilder.CreateIndex(
                name: "UQ_Geofence_TenantId_WorkSiteId_Name_Active",
                schema: "org",
                table: "Geofence",
                columns: new[] { "TenantId", "WorkSiteId", "Name" },
                unique: true,
                filter: "[Status] = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_GeofenceVersion_GeofenceId",
                schema: "org",
                table: "GeofenceVersion",
                column: "GeofenceId");

            migrationBuilder.CreateIndex(
                name: "IX_GeofenceVersion_TenantId_GeofenceId_ValidFromUtc",
                schema: "org",
                table: "GeofenceVersion",
                columns: new[] { "TenantId", "GeofenceId", "ValidFromUtc" })
                .Annotation("SqlServer:Include", new[] { "ValidToUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_GeofenceVersion_TenantId_GeofenceId_Open",
                schema: "org",
                table: "GeofenceVersion",
                columns: new[] { "TenantId", "GeofenceId" },
                unique: true,
                filter: "[ValidToUtc] IS NULL");

            // 06 ENT-GeofenceVersion: "índice espacial para consultas administrativas". EF Core does not model spatial indexes; the clustered primary
            // key it needs is PK_GeofenceVersion.
            migrationBuilder.Sql("CREATE SPATIAL INDEX [SIX_GeofenceVersion_Area] ON [org].[GeofenceVersion] ([Area]) USING GEOGRAPHY_AUTO_GRID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GeofenceVersion",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Geofence",
                schema: "org");
        }
    }
}
