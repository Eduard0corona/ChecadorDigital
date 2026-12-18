using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class RequestsAndEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Request",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Origin = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ClientRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CurrentLevel = table.Column<byte>(type: "tinyint", nullable: false),
                    RouteSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReasonCode = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: true, collation: "Latin1_General_100_BIN2"),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Request", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_Request_TenantId_Id", x => new { x.TenantId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Request_CurrentLevel", "[Status] <> 'Pending' OR [CurrentLevel] >= 1");
                    table.CheckConstraint("CK_Request_EffectiveDates", "[EffectiveTo] >= [EffectiveFrom]");
                    table.CheckConstraint("CK_Request_Origin", "[Origin] IN ('Employee', 'Manager', 'Hr', 'Collective', 'NoticeClassification')");
                    table.CheckConstraint("CK_Request_RequestType", "[RequestType] IN ('LateArrivalPermission', 'EarlyDeparture', 'HourlyLeave', 'Vacation', 'Leave', 'MedicalLeave', 'Overtime')");
                    table.CheckConstraint("CK_Request_Resolution", "[Status] NOT IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded') OR ([Status] IN ('Approved', 'Rejected', 'Cancelled', 'Expired', 'CancellationRequested', 'Validated', 'Superseded') AND [ResolvedAtUtc] IS NOT NULL) OR ([Status] IN ('Pending', 'CounterProposed', 'PendingValidation') AND [ResolvedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_Request_RouteSnapshotJson", "ISJSON([RouteSnapshotJson]) = 1");
                    table.CheckConstraint("CK_Request_Status", "[Status] IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded')");
                    table.CheckConstraint("CK_Request_StatusOfType", "[RequestType] NOT IN ('LateArrivalPermission', 'EarlyDeparture', 'HourlyLeave', 'Vacation', 'Leave', 'MedicalLeave', 'Overtime') OR [Status] NOT IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded') OR ([RequestType] IN ('LateArrivalPermission', 'EarlyDeparture', 'HourlyLeave', 'Overtime') AND [Status] IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired')) OR ([RequestType] IN ('Vacation') AND [Status] IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested')) OR ([RequestType] IN ('Leave') AND [Status] IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CancellationRequested')) OR ([RequestType] IN ('MedicalLeave') AND [Status] IN ('Rejected', 'PendingValidation', 'Validated', 'Superseded'))");
                });

            migrationBuilder.CreateTable(
                name: "RequestEvent",
                schema: "req",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FromStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ToStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Level = table.Column<byte>(type: "tinyint", nullable: true),
                    DelegatedFromEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestEvent", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_RequestEvent_Actor", "[ActorKind] NOT IN ('User', 'System') OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR ([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL AND [EventType] NOT IN ('Expired')) OR ([ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL AND [EventType] IN ('Expired'))");
                    table.CheckConstraint("CK_RequestEvent_ActorKind", "[ActorKind] IN ('User', 'System')");
                    table.CheckConstraint("CK_RequestEvent_DelegatedFrom", "[DelegatedFromEmployeeId] IS NULL OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR [EventType] IN ('LevelApproved', 'Approved', 'Rejected', 'CounterProposed', 'CancellationApproved', 'CancellationRejected')");
                    table.CheckConstraint("CK_RequestEvent_EventType", "[EventType] IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded')");
                    table.CheckConstraint("CK_RequestEvent_FromStatus", "[FromStatus] IS NULL OR [FromStatus] IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded')");
                    table.CheckConstraint("CK_RequestEvent_Level", "[Level] IS NULL OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR ([Level] >= 1 AND [EventType] IN ('LevelApproved', 'Approved', 'Rejected', 'CounterProposed', 'CancellationApproved', 'CancellationRejected'))");
                    table.CheckConstraint("CK_RequestEvent_PayloadJson", "[PayloadJson] IS NULL OR ISJSON([PayloadJson]) = 1");
                    table.CheckConstraint("CK_RequestEvent_ToStatus", "[ToStatus] IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded')");
                    table.CheckConstraint("CK_RequestEvent_Transition", "[EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded')) OR [ToStatus] NOT IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded') OR ([FromStatus] IS NULL AND (([EventType] = 'Submitted' AND ([ToStatus] = 'Pending' OR [ToStatus] = 'Approved' OR [ToStatus] = 'PendingValidation' OR [ToStatus] = 'Validated')))) OR ([FromStatus] IS NOT NULL AND (([EventType] = 'LevelApproved' AND (([FromStatus] = 'Pending' AND [ToStatus] = 'Pending'))) OR ([EventType] = 'Approved' AND (([FromStatus] = 'Pending' AND [ToStatus] = 'Approved'))) OR ([EventType] = 'Rejected' AND (([FromStatus] = 'Pending' AND [ToStatus] = 'Rejected') OR ([FromStatus] = 'PendingValidation' AND [ToStatus] = 'Rejected'))) OR ([EventType] = 'Cancelled' AND (([FromStatus] = 'Pending' AND [ToStatus] = 'Cancelled') OR ([FromStatus] = 'Approved' AND [ToStatus] = 'Cancelled'))) OR ([EventType] = 'Expired' AND (([FromStatus] = 'Pending' AND [ToStatus] = 'Expired') OR ([FromStatus] = 'CounterProposed' AND [ToStatus] = 'Expired'))) OR ([EventType] = 'CounterProposed' AND (([FromStatus] = 'Pending' AND [ToStatus] = 'CounterProposed'))) OR ([EventType] = 'CounterProposalAccepted' AND (([FromStatus] = 'CounterProposed' AND [ToStatus] = 'Approved'))) OR ([EventType] = 'CounterProposalRejected' AND (([FromStatus] = 'CounterProposed' AND [ToStatus] = 'Rejected'))) OR ([EventType] = 'Revoked' AND (([FromStatus] = 'Approved' AND [ToStatus] = 'Cancelled'))) OR ([EventType] = 'CancellationRequested' AND (([FromStatus] = 'Approved' AND [ToStatus] = 'CancellationRequested'))) OR ([EventType] = 'CancellationApproved' AND (([FromStatus] = 'CancellationRequested' AND [ToStatus] = 'Cancelled'))) OR ([EventType] = 'CancellationRejected' AND (([FromStatus] = 'CancellationRequested' AND [ToStatus] = 'Approved'))) OR ([EventType] = 'Validated' AND (([FromStatus] = 'PendingValidation' AND [ToStatus] = 'Validated'))) OR ([EventType] = 'Superseded' AND (([FromStatus] = 'Validated' AND [ToStatus] = 'Superseded')))))");
                    table.ForeignKey(
                        name: "FK_RequestEvent_Request",
                        columns: x => new { x.TenantId, x.RequestId },
                        principalSchema: "req",
                        principalTable: "Request",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Request_TenantId_EmployeeId_EffectiveFrom",
                schema: "req",
                table: "Request",
                columns: new[] { "TenantId", "EmployeeId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_Request_TenantId_Status_ExpiresAtUtc",
                schema: "req",
                table: "Request",
                columns: new[] { "TenantId", "Status", "ExpiresAtUtc" },
                filter: "[Status] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "UQ_Request_TenantId_ClientRequestId",
                schema: "req",
                table: "Request",
                columns: new[] { "TenantId", "ClientRequestId" },
                unique: true,
                filter: "[ClientRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "CIX_RequestEvent",
                schema: "req",
                table: "RequestEvent",
                columns: new[] { "TenantId", "RequestId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequestEvent",
                schema: "req");

            migrationBuilder.DropTable(
                name: "Request",
                schema: "req");
        }
    }
}
