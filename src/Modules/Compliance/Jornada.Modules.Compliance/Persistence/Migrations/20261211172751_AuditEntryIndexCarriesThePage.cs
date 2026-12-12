using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AuditEntryIndexCarriesThePage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AuditEntry_TenantId_EntityType_EntityId",
                schema: "compl",
                table: "AuditEntry");

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntry_TenantId_EntityType_EntityId",
                schema: "compl",
                table: "AuditEntry",
                columns: new[] { "TenantId", "EntityType", "EntityId" })
                .Annotation("SqlServer:Include", new[] { "Seq", "OccurredAtUtc", "ActorUserId", "Action" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AuditEntry_TenantId_EntityType_EntityId",
                schema: "compl",
                table: "AuditEntry");

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntry_TenantId_EntityType_EntityId",
                schema: "compl",
                table: "AuditEntry",
                columns: new[] { "TenantId", "EntityType", "EntityId" });
        }
    }
}
