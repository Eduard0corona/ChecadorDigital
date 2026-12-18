using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Requests.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class RequestEventApproverRows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestEvent_DelegatedFrom",
                schema: "req",
                table: "RequestEvent");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestEvent_Level",
                schema: "req",
                table: "RequestEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestEvent_DelegatedFrom",
                schema: "req",
                table: "RequestEvent",
                sql: "[DelegatedFromEmployeeId] IS NULL OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded')) OR ([FromStatus] IS NOT NULL AND (([EventType] = 'LevelApproved' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'Approved' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'Rejected' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'CounterProposed' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'CancellationApproved' AND [FromStatus] IN ('CancellationRequested')) OR ([EventType] = 'CancellationRejected' AND [FromStatus] IN ('CancellationRequested'))))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestEvent_Level",
                schema: "req",
                table: "RequestEvent",
                sql: "[Level] IS NULL OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ('Pending', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CancellationRequested', 'PendingValidation', 'Validated', 'Superseded')) OR ([Level] >= 1 AND ([FromStatus] IS NOT NULL AND (([EventType] = 'LevelApproved' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'Approved' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'Rejected' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'CounterProposed' AND [FromStatus] IN ('Pending')) OR ([EventType] = 'CancellationApproved' AND [FromStatus] IN ('CancellationRequested')) OR ([EventType] = 'CancellationRejected' AND [FromStatus] IN ('CancellationRequested')))))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestEvent_DelegatedFrom",
                schema: "req",
                table: "RequestEvent");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestEvent_Level",
                schema: "req",
                table: "RequestEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestEvent_DelegatedFrom",
                schema: "req",
                table: "RequestEvent",
                sql: "[DelegatedFromEmployeeId] IS NULL OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR [EventType] IN ('LevelApproved', 'Approved', 'Rejected', 'CounterProposed', 'CancellationApproved', 'CancellationRejected')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestEvent_Level",
                schema: "req",
                table: "RequestEvent",
                sql: "[Level] IS NULL OR [EventType] NOT IN ('Submitted', 'LevelApproved', 'Approved', 'Rejected', 'Cancelled', 'Expired', 'CounterProposed', 'CounterProposalAccepted', 'CounterProposalRejected', 'CancellationRequested', 'CancellationApproved', 'CancellationRejected', 'Revoked', 'Validated', 'Superseded') OR ([Level] >= 1 AND [EventType] IN ('LevelApproved', 'Approved', 'Rejected', 'CounterProposed', 'CancellationApproved', 'CancellationRejected'))");
        }
    }
}
