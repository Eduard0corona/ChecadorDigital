using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <summary>
    /// Adds <c>plat.FeatureFlag</c> (06 ENT-FeatureFlag; BLK-F2-004 part 4i-3b-1, decision of the owner of 31 December 2026, option (a)): the table of
    /// BLK-F3-007 brought forward without its API, with the unique index <c>(Key, ScopeType, ScopeId)</c> of 06 without a filter (one row per key and
    /// scope, a null <c>ScopeId</c> included), the closed vocabulary of the scope and the value as any JSON value. Expand only: a new table, which no code
    /// of N-1 reads; no seed and no writer (the deployment registers the global row of the mark of the cutover, 06 «Corte de 19h a 4i»). Its permissions
    /// live with the security scripts (db/security/060_platform.sql).
    /// </summary>
    internal partial class AddFeatureFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FeatureFlag",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    ValueJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeatureFlag", x => x.Id);
                    table.CheckConstraint("CK_FeatureFlag_ScopeType", "[ScopeType] IN ('Global', 'Ring', 'Plan', 'Tenant')");
                    table.CheckConstraint("CK_FeatureFlag_ValueJson", "[ValueJson] IS NULL OR ISJSON([ValueJson], VALUE) = 1");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_FeatureFlag_Key_ScopeType_ScopeId",
                schema: "plat",
                table: "FeatureFlag",
                columns: new[] { "Key", "ScopeType", "ScopeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FeatureFlag",
                schema: "plat");
        }
    }
}
