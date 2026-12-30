using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <summary>
    /// BLK-F2-004 part 4i-1, only expand: the frozen routes of the subjects of the port (<c>req.ApprovalRouteSnapshot</c>, 06 ENT-ApprovalRouteSnapshot,
    /// append-only) and the two nullable columns of <c>req.ApprovalStep</c> that refer to them, with their check and their foreign key. The code N-1 neither
    /// reads nor writes them.
    /// </summary>
    internal partial class ApprovalRouteSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FlowInstanceId",
                schema: "req",
                table: "ApprovalStep",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RouteRevision",
                schema: "req",
                table: "ApprovalStep",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApprovalRouteSnapshot",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectModule = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FlowInstanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ApprovalRouteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RouteVersion = table.Column<int>(type: "int", nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Cause = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CauseMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CauseEffectiveDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RouteJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalRouteSnapshot", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_ApprovalRouteSnapshot_TenantId_FlowInstanceId_Revision", x => new { x.TenantId, x.FlowInstanceId, x.Revision })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_Actor", "[ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_Cause", "[Cause] IN ('Opened', 'Backfilled', 'ManagerChanged', 'BackfilledReassignment')");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_CauseColumns", "([Cause] IN ('Opened','Backfilled','BackfilledReassignment') AND [CauseMessageId] IS NULL AND [CauseEffectiveDate] IS NULL) OR ([Cause] = 'ManagerChanged' AND [CauseMessageId] IS NOT NULL AND [CauseEffectiveDate] IS NOT NULL)");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_Revision", "[Revision] >= 0");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_Route", "([ApprovalRouteId] IS NULL AND [RouteVersion] IS NULL) OR ([ApprovalRouteId] IS NOT NULL AND [RouteVersion] IS NOT NULL)");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_RouteJson", "ISJSON([RouteJson], OBJECT) = 1");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_SubjectKind", "[SubjectKind] IN ('LateArrivalPermission', 'EarlyDeparture', 'HourlyLeave', 'Vacation', 'Leave', 'MedicalLeave', 'Overtime', 'PunchCorrection', 'OvertimeRatification', 'Justification', 'WorkModeException', 'BusinessTrip')");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_SubjectModule", "[SubjectModule] IN ('TimeTracking')");
                    table.CheckConstraint("CK_ApprovalRouteSnapshot_SubjectType", "[SubjectType] IN ('PunchCorrection')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalStep_TenantId_FlowInstanceId_RouteRevision",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "FlowInstanceId", "RouteRevision" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApprovalStep_FlowInstance",
                schema: "req",
                table: "ApprovalStep",
                sql: "([FlowInstanceId] IS NULL AND [RouteRevision] IS NULL) OR ([FlowInstanceId] IS NOT NULL AND [RouteRevision] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalRouteSnapshot_Subject",
                schema: "req",
                table: "ApprovalRouteSnapshot",
                columns: new[] { "TenantId", "SubjectType", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "UQ_ApprovalRouteSnapshot_CauseMessage",
                schema: "req",
                table: "ApprovalRouteSnapshot",
                columns: new[] { "TenantId", "FlowInstanceId", "CauseMessageId" },
                unique: true,
                filter: "[CauseMessageId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_ApprovalRouteSnapshot_Opening",
                schema: "req",
                table: "ApprovalRouteSnapshot",
                columns: new[] { "TenantId", "FlowInstanceId" },
                unique: true,
                filter: "[Revision] = 0");

            migrationBuilder.AddForeignKey(
                name: "FK_ApprovalStep_ApprovalRouteSnapshot",
                schema: "req",
                table: "ApprovalStep",
                columns: new[] { "TenantId", "FlowInstanceId", "RouteRevision" },
                principalSchema: "req",
                principalTable: "ApprovalRouteSnapshot",
                principalColumns: new[] { "TenantId", "FlowInstanceId", "Revision" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ApprovalStep_ApprovalRouteSnapshot",
                schema: "req",
                table: "ApprovalStep");

            migrationBuilder.DropTable(
                name: "ApprovalRouteSnapshot",
                schema: "req");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalStep_TenantId_FlowInstanceId_RouteRevision",
                schema: "req",
                table: "ApprovalStep");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApprovalStep_FlowInstance",
                schema: "req",
                table: "ApprovalStep");

            migrationBuilder.DropColumn(
                name: "FlowInstanceId",
                schema: "req",
                table: "ApprovalStep");

            migrationBuilder.DropColumn(
                name: "RouteRevision",
                schema: "req",
                table: "ApprovalStep");
        }
    }
}
