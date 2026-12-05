using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchNotesAndAnnotations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PunchNote",
                schema: "time",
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
                    table.PrimaryKey("PK_PunchNote", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchNote_Kind", "[Kind] IN ('PunchComment', 'PunchAnnotation', 'CorrectionReason', 'CorrectionResponse', 'ReviewComment', 'EmployerResolution')");
                    table.CheckConstraint("CK_PunchNote_Suppression", "([Text] IS NOT NULL AND [Salt] IS NOT NULL AND [SuppressedAtUtc] IS NULL) OR ([Text] IS NULL AND [Salt] IS NULL AND [SuppressedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_PunchNote_Text", "[Text] IS NULL OR DATALENGTH([Text]) > 0");
                });

            migrationBuilder.CreateTable(
                name: "PunchAnnotation",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Commitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchAnnotation", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchAnnotation_ActorKind", "[ActorKind] IN ('User', 'System', 'Kiosk', 'Support')");
                    table.CheckConstraint("CK_PunchAnnotation_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_PunchAnnotation_User", "[ActorKind] <> 'User' OR [ActorUserId] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_PunchAnnotation_Punch",
                        column: x => x.PunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PunchAnnotation_PunchNote",
                        column: x => x.NoteId,
                        principalSchema: "time",
                        principalTable: "PunchNote",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_PunchAnnotation",
                schema: "time",
                table: "PunchAnnotation",
                columns: new[] { "TenantId", "PunchId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PunchAnnotation_PunchId",
                schema: "time",
                table: "PunchAnnotation",
                column: "PunchId");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchAnnotation_NoteId",
                schema: "time",
                table: "PunchAnnotation",
                column: "NoteId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "CIX_PunchNote",
                schema: "time",
                table: "PunchNote",
                columns: new[] { "TenantId", "SubjectId", "CreatedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PunchAnnotation",
                schema: "time");

            migrationBuilder.DropTable(
                name: "PunchNote",
                schema: "time");
        }
    }
}
