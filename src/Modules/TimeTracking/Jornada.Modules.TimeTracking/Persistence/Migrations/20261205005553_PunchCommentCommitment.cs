using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchCommentCommitment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "CommentCommitment",
                schema: "time",
                table: "Punch",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Punch_CommentCommitment",
                schema: "time",
                table: "Punch",
                sql: "[CommentCommitment] IS NULL OR [LedgerSeq] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Punch_CommentCommitment",
                schema: "time",
                table: "Punch");

            migrationBuilder.DropColumn(
                name: "CommentCommitment",
                schema: "time",
                table: "Punch");
        }
    }
}
