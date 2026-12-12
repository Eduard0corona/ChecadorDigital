using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class RequestNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RequestNote",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Salt = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    Commitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RetainUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    SuppressedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestNote", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_RequestNote_Kind", "[Kind] IN ('DecisionComment')");
                    table.CheckConstraint("CK_RequestNote_Suppression", "([Text] IS NOT NULL AND [Salt] IS NOT NULL AND [SuppressedAtUtc] IS NULL) OR ([Text] IS NULL AND [Salt] IS NULL AND [SuppressedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_RequestNote_Text", "[Text] IS NULL OR DATALENGTH([Text]) > 0");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_RequestNote",
                schema: "req",
                table: "RequestNote",
                columns: new[] { "TenantId", "SubjectId", "CreatedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequestNote",
                schema: "req");
        }
    }
}
