using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AuditEntryNetworkOfItsTenant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuditEntryNetwork_AuditEntry",
                schema: "compl",
                table: "AuditEntryNetwork");

            migrationBuilder.AddUniqueConstraint(
                name: "UQ_AuditEntry_TenantId_Id",
                schema: "compl",
                table: "AuditEntry",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_AuditEntryNetwork_AuditEntry",
                schema: "compl",
                table: "AuditEntryNetwork",
                columns: new[] { "TenantId", "AuditEntryId" },
                principalSchema: "compl",
                principalTable: "AuditEntry",
                principalColumns: new[] { "TenantId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuditEntryNetwork_AuditEntry",
                schema: "compl",
                table: "AuditEntryNetwork");

            migrationBuilder.DropUniqueConstraint(
                name: "UQ_AuditEntry_TenantId_Id",
                schema: "compl",
                table: "AuditEntry");

            migrationBuilder.AddForeignKey(
                name: "FK_AuditEntryNetwork_AuditEntry",
                schema: "compl",
                table: "AuditEntryNetwork",
                column: "AuditEntryId",
                principalSchema: "compl",
                principalTable: "AuditEntry",
                principalColumn: "Id");
        }
    }
}
