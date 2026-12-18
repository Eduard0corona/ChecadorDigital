using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ApprovalDelegationsAndEscalations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "UQ_ApprovalStep_TenantId_Id",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.CreateTable(
                name: "ApprovalDelegation",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DelegatorEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DelegateEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SubjectKindsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReassignPending = table.Column<bool>(type: "bit", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalDelegation", x => x.Id);
                    table.CheckConstraint("CK_ApprovalDelegation_Dates", "[EndDate] >= [StartDate]");
                    table.CheckConstraint("CK_ApprovalDelegation_NotSelf", "[DelegatorEmployeeId] <> [DelegateEmployeeId]");
                    table.CheckConstraint("CK_ApprovalDelegation_Status", "[Status] IN ('Active', 'Ended')");
                    table.CheckConstraint("CK_ApprovalDelegation_SubjectKindsJson", "ISJSON([SubjectKindsJson]) = 1 AND [SubjectKindsJson] LIKE N'[[]\"%\"]'");
                });

            migrationBuilder.CreateTable(
                name: "ApprovalEscalation",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovalStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EscalationLevel = table.Column<byte>(type: "tinyint", nullable: false),
                    EscalatedToEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EscalatedToUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalEscalation", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_ApprovalEscalation_Actor", "[ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL");
                    table.CheckConstraint("CK_ApprovalEscalation_EscalationLevel", "[EscalationLevel] >= 1");
                    table.ForeignKey(
                        name: "FK_ApprovalEscalation_ApprovalStep",
                        columns: x => new { x.TenantId, x.ApprovalStepId },
                        principalSchema: "req",
                        principalTable: "ApprovalStep",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalDelegation_Delegate",
                schema: "req",
                table: "ApprovalDelegation",
                columns: new[] { "TenantId", "DelegateEmployeeId", "StartDate" })
                .Annotation("SqlServer:Include", new[] { "EndDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalDelegation_Delegator",
                schema: "req",
                table: "ApprovalDelegation",
                columns: new[] { "TenantId", "DelegatorEmployeeId", "StartDate" })
                .Annotation("SqlServer:Include", new[] { "EndDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "CIX_ApprovalEscalation",
                schema: "req",
                table: "ApprovalEscalation",
                columns: new[] { "TenantId", "ApprovalStepId", "EscalationLevel" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApprovalDelegation",
                schema: "req");

            migrationBuilder.DropTable(
                name: "ApprovalEscalation",
                schema: "req");

            migrationBuilder.DropUniqueConstraint(
                name: "UQ_ApprovalStep_TenantId_Id",
                schema: "req",
                table: "ApprovalStep");
        }
    }
}
