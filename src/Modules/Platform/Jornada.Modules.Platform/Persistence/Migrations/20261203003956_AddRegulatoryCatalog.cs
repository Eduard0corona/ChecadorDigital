using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddRegulatoryCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RegulatoryParameterSet",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Description = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    SourceRef = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FirstApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SecondApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegulatoryParameterSet", x => x.Id);
                    table.CheckConstraint("CK_RegulatoryParameterSet_DistinctApprovers", "[SecondApprovedByUserId] IS NULL OR [SecondApprovedByUserId] <> [FirstApprovedByUserId]");
                    table.CheckConstraint("CK_RegulatoryParameterSet_Published", "[Status] <> 'Published' OR [PublishedAtUtc] IS NOT NULL");
                    table.CheckConstraint("CK_RegulatoryParameterSet_SecondAfterFirst", "[SecondApprovedByUserId] IS NULL OR [FirstApprovedByUserId] IS NOT NULL");
                    table.CheckConstraint("CK_RegulatoryParameterSet_Status", "[Status] IN ('Draft', 'PendingSecondApproval', 'Published', 'Withdrawn')");
                });

            migrationBuilder.CreateTable(
                name: "AuthorityExportTemplate",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<int>(type: "int", nullable: false),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ParameterSetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthorityExportTemplate", x => x.Id);
                    table.CheckConstraint("CK_AuthorityExportTemplate_DefinitionJson", "ISJSON([DefinitionJson]) = 1");
                    table.CheckConstraint("CK_AuthorityExportTemplate_Status", "[Status] IN ('Draft', 'Published', 'Retired')");
                    table.CheckConstraint("CK_AuthorityExportTemplate_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_AuthorityExportTemplate_RegulatoryParameterSet_ParameterSetId",
                        column: x => x.ParameterSetId,
                        principalSchema: "plat",
                        principalTable: "RegulatoryParameterSet",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RegulatoryParameter",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParameterSetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "varchar(96)", unicode: false, maxLength: 96, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ValueJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Level = table.Column<string>(type: "varchar(1)", unicode: false, maxLength: 1, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ImprovementDirection = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    LegalBasis = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SourceRef = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegulatoryParameter", x => x.Id);
                    table.CheckConstraint("CK_RegulatoryParameter_ImprovementDirection", "[ImprovementDirection] IS NULL OR [ImprovementDirection] IN ('Lower', 'Higher', 'None')");
                    table.CheckConstraint("CK_RegulatoryParameter_Level", "[Level] IN ('F', 'M', 'S', 'I')");
                    table.CheckConstraint("CK_RegulatoryParameter_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.CheckConstraint("CK_RegulatoryParameter_ValueJson", "ISJSON([ValueJson], VALUE) = 1");
                    table.ForeignKey(
                        name: "FK_RegulatoryParameter_RegulatoryParameterSet_ParameterSetId",
                        column: x => x.ParameterSetId,
                        principalSchema: "plat",
                        principalTable: "RegulatoryParameterSet",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StatutoryHoliday",
                schema: "plat",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HolidayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Key = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Scope = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    StateCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true, collation: "Latin1_General_100_BIN2"),
                    IsElection = table.Column<bool>(type: "bit", nullable: false),
                    LegalBasis = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ParameterSetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatutoryHoliday", x => x.Id);
                    table.CheckConstraint("CK_StatutoryHoliday_Scope", "([Scope] = 'National' AND [StateCode] IS NULL) OR ([Scope] = 'State' AND [StateCode] IS NOT NULL)");
                    table.CheckConstraint("CK_StatutoryHoliday_StateOnlyForElections", "[StateCode] IS NULL OR [IsElection] = 1");
                    table.ForeignKey(
                        name: "FK_StatutoryHoliday_RegulatoryParameterSet_ParameterSetId",
                        column: x => x.ParameterSetId,
                        principalSchema: "plat",
                        principalTable: "RegulatoryParameterSet",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthorityExportTemplate_ParameterSetId",
                schema: "plat",
                table: "AuthorityExportTemplate",
                column: "ParameterSetId");

            migrationBuilder.CreateIndex(
                name: "UQ_AuthorityExportTemplate_Code_Version",
                schema: "plat",
                table: "AuthorityExportTemplate",
                columns: new[] { "Code", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RegulatoryParameter_Key_ValidFrom",
                schema: "plat",
                table: "RegulatoryParameter",
                columns: new[] { "Key", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "ValidTo", "ValueJson", "Level" });

            migrationBuilder.CreateIndex(
                name: "UQ_RegulatoryParameter_Set_Key_ValidFrom",
                schema: "plat",
                table: "RegulatoryParameter",
                columns: new[] { "ParameterSetId", "Key", "ValidFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UQ_RegulatoryParameterSet_Code",
                schema: "plat",
                table: "RegulatoryParameterSet",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StatutoryHoliday_ParameterSetId",
                schema: "plat",
                table: "StatutoryHoliday",
                column: "ParameterSetId");

            migrationBuilder.CreateIndex(
                name: "UQ_StatutoryHoliday_Date_Key_State",
                schema: "plat",
                table: "StatutoryHoliday",
                columns: new[] { "HolidayDate", "Key", "StateCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthorityExportTemplate",
                schema: "plat");

            migrationBuilder.DropTable(
                name: "RegulatoryParameter",
                schema: "plat");

            migrationBuilder.DropTable(
                name: "StatutoryHoliday",
                schema: "plat");

            migrationBuilder.DropTable(
                name: "RegulatoryParameterSet",
                schema: "plat");
        }
    }
}
