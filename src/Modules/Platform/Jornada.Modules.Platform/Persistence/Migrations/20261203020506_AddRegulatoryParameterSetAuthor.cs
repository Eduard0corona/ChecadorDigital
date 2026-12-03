using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AddRegulatoryParameterSetAuthor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                schema: "plat",
                table: "RegulatoryParameterSet",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegulatoryParameterSet_AuthorIsNotApprover",
                schema: "plat",
                table: "RegulatoryParameterSet",
                sql: "[CreatedByUserId] IS NULL OR (([FirstApprovedByUserId] IS NULL OR [FirstApprovedByUserId] <> [CreatedByUserId]) AND ([SecondApprovedByUserId] IS NULL OR [SecondApprovedByUserId] <> [CreatedByUserId]))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RegulatoryParameterSet_AuthorIsNotApprover",
                schema: "plat",
                table: "RegulatoryParameterSet");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                schema: "plat",
                table: "RegulatoryParameterSet");
        }
    }
}
