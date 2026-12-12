using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PunchCorrection",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TargetPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProposedPunchType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ProposedOccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ProposedWorkdayDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReasonCode = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ReasonNoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Origin = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ParentCorrectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ObjectionCaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsExtemporaneous = table.Column<bool>(type: "bit", nullable: false),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    StatusChangedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ResponseDueAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    AppliedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedPunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchCorrection", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchCorrection_Applied", "([Status] IN ('Accepted', 'EmployerResolved') AND [AppliedAtUtc] IS NOT NULL) OR ([Status] NOT IN ('Accepted', 'EmployerResolved') AND [AppliedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_PunchCorrection_CreatedPunch", "[CreatedPunchId] IS NULL OR ([Kind] = 'AddPunch' AND [Status] IN ('Accepted', 'EmployerResolved'))");
                    table.CheckConstraint("CK_PunchCorrection_Kind", "[Kind] IN ('AddPunch', 'ChangeTime', 'ChangeType', 'InvalidatePunch', 'ReassignWorkdayDate')");
                    table.CheckConstraint("CK_PunchCorrection_Objection", "([Origin] = 'Objection' AND [ObjectionCaseId] IS NOT NULL) OR ([Origin] <> 'Objection' AND [ObjectionCaseId] IS NULL)");
                    table.CheckConstraint("CK_PunchCorrection_Origin", "[Origin] IN ('Employee', 'Manager', 'Hr', 'Objection')");
                    table.CheckConstraint("CK_PunchCorrection_OriginStatus", "([Origin] = 'Employee' AND [Status] IN ('PendingApproval', 'Accepted', 'Withdrawn', 'Rejected')) OR ([Origin] = 'Manager' AND [Status] IN ('PendingEmployee', 'Accepted', 'Rejected', 'NoResponse', 'Withdrawn', 'EmployerResolved')) OR ([Origin] = 'Hr' AND [Status] IN ('PendingEmployee', 'Accepted', 'Rejected', 'NoResponse', 'Withdrawn', 'EmployerResolved')) OR ([Origin] = 'Objection' AND [Status] IN ('PendingEmployee', 'Accepted', 'Rejected', 'NoResponse', 'Withdrawn', 'EmployerResolved'))");
                    table.CheckConstraint("CK_PunchCorrection_Parent", "[ParentCorrectionId] IS NULL OR [ParentCorrectionId] <> [Id]");
                    table.CheckConstraint("CK_PunchCorrection_ProposedNotFuture", "[ProposedOccurredAtUtc] IS NULL OR [ProposedOccurredAtUtc] <= [ProposedAtUtc]");
                    table.CheckConstraint("CK_PunchCorrection_ProposedPunchType", "[ProposedPunchType] IS NULL OR [ProposedPunchType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_PunchCorrection_ReasonCode", "DATALENGTH([ReasonCode]) > 0");
                    table.CheckConstraint("CK_PunchCorrection_Shape", "([Kind] = 'AddPunch' AND [TargetPunchId] IS NULL AND [ProposedPunchType] IS NOT NULL AND [ProposedOccurredAtUtc] IS NOT NULL AND [ProposedWorkdayDate] IS NULL) OR ([Kind] = 'ChangeTime' AND [TargetPunchId] IS NOT NULL AND [ProposedPunchType] IS NULL AND [ProposedOccurredAtUtc] IS NOT NULL AND [ProposedWorkdayDate] IS NULL) OR ([Kind] = 'ChangeType' AND [TargetPunchId] IS NOT NULL AND [ProposedPunchType] IS NOT NULL AND [ProposedOccurredAtUtc] IS NULL AND [ProposedWorkdayDate] IS NULL) OR ([Kind] = 'InvalidatePunch' AND [TargetPunchId] IS NOT NULL AND [ProposedPunchType] IS NULL AND [ProposedOccurredAtUtc] IS NULL AND [ProposedWorkdayDate] IS NULL) OR ([Kind] = 'ReassignWorkdayDate' AND [TargetPunchId] IS NOT NULL AND [ProposedPunchType] IS NULL AND [ProposedOccurredAtUtc] IS NULL AND [ProposedWorkdayDate] IS NOT NULL AND ABS(DATEDIFF(day, [WorkdayDate], [ProposedWorkdayDate])) = 1)");
                    table.CheckConstraint("CK_PunchCorrection_Status", "[Status] IN ('PendingEmployee', 'PendingApproval', 'Accepted', 'Rejected', 'NoResponse', 'EmployerResolved', 'Withdrawn')");
                    table.CheckConstraint("CK_PunchCorrection_StatusChangedAtUtc", "[StatusChangedAtUtc] >= [ProposedAtUtc]");
                    table.ForeignKey(
                        name: "FK_PunchCorrection_CreatedPunch",
                        column: x => x.CreatedPunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PunchCorrection_Parent",
                        column: x => x.ParentCorrectionId,
                        principalSchema: "time",
                        principalTable: "PunchCorrection",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PunchCorrection_ReasonNote",
                        column: x => x.ReasonNoteId,
                        principalSchema: "time",
                        principalTable: "PunchNote",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PunchCorrection_TargetPunch",
                        column: x => x.TargetPunchId,
                        principalSchema: "time",
                        principalTable: "Punch",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PunchCorrectionEvent",
                schema: "time",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CorrectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventType = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FromStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ToStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorRole = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IpCommitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    ReauthAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EvidenceAttachmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchCorrectionEvent", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PunchCorrectionEvent_Actor", "([ActorRole] = 'System' AND [ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL) OR ([ActorRole] <> 'System' AND [ActorKind] = 'User' AND [ActorUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_PunchCorrectionEvent_EventType", "[EventType] IN ('Proposed', 'Requested', 'ApprovedAsIs', 'ApprovedWithChanges', 'Accepted', 'Rejected', 'CounterProposed', 'NoResponse', 'Withdrawn', 'EmployerResolved')");
                    table.CheckConstraint("CK_PunchCorrectionEvent_Evidence", "[EventType] <> 'EmployerResolved' OR [EvidenceAttachmentId] IS NOT NULL");
                    table.CheckConstraint("CK_PunchCorrectionEvent_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_PunchCorrectionEvent_Note", "[EventType] NOT IN ('Rejected', 'EmployerResolved') OR [NoteId] IS NOT NULL");
                    table.CheckConstraint("CK_PunchCorrectionEvent_ReauthAtUtc", "[ReauthAtUtc] IS NULL OR [ReauthAtUtc] <= [RecordedAtUtc]");
                    table.CheckConstraint("CK_PunchCorrectionEvent_Transition", "([FromStatus] IS NULL AND [EventType] = 'Requested' AND [ToStatus] = 'PendingApproval' AND [ActorRole] = 'Proposer') OR ([FromStatus] IS NULL AND [EventType] = 'CounterProposed' AND [ToStatus] = 'PendingApproval' AND [ActorRole] = 'Proposer') OR ([FromStatus] IS NULL AND [EventType] = 'Proposed' AND [ToStatus] = 'PendingEmployee' AND [ActorRole] = 'Proposer') OR ([FromStatus] IS NULL AND [EventType] = 'CounterProposed' AND [ToStatus] = 'PendingEmployee' AND [ActorRole] = 'Proposer') OR ([FromStatus] = 'PendingApproval' AND [EventType] = 'ApprovedAsIs' AND [ToStatus] = 'Accepted' AND [ActorRole] = 'Approver') OR ([FromStatus] = 'PendingApproval' AND [EventType] = 'ApprovedWithChanges' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Approver') OR ([FromStatus] = 'PendingApproval' AND [EventType] = 'Rejected' AND [ToStatus] = 'Rejected' AND [ActorRole] = 'Approver') OR ([FromStatus] = 'PendingEmployee' AND [EventType] = 'Accepted' AND [ToStatus] = 'Accepted' AND [ActorRole] = 'AffectedEmployee') OR ([FromStatus] = 'PendingEmployee' AND [EventType] = 'Rejected' AND [ToStatus] = 'Rejected' AND [ActorRole] = 'AffectedEmployee') OR ([FromStatus] = 'PendingEmployee' AND [EventType] = 'NoResponse' AND [ToStatus] = 'NoResponse' AND [ActorRole] = 'System') OR ([FromStatus] = 'PendingEmployee' AND [EventType] = 'Withdrawn' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Proposer') OR ([FromStatus] = 'Rejected' AND [EventType] = 'EmployerResolved' AND [ToStatus] = 'EmployerResolved' AND [ActorRole] = 'Hr') OR ([FromStatus] = 'NoResponse' AND [EventType] = 'EmployerResolved' AND [ToStatus] = 'EmployerResolved' AND [ActorRole] = 'Hr') OR ([FromStatus] = 'Rejected' AND [EventType] = 'Withdrawn' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Hr') OR ([FromStatus] = 'NoResponse' AND [EventType] = 'Withdrawn' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Hr') OR ([FromStatus] = 'PendingEmployee' AND [EventType] = 'Withdrawn' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Hr') OR ([FromStatus] = 'PendingApproval' AND [EventType] = 'Withdrawn' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Proposer') OR ([FromStatus] = 'PendingApproval' AND [EventType] = 'Withdrawn' AND [ToStatus] = 'Withdrawn' AND [ActorRole] = 'Hr')");
                    table.ForeignKey(
                        name: "FK_PunchCorrectionEvent_PunchCorrection",
                        column: x => x.CorrectionId,
                        principalSchema: "time",
                        principalTable: "PunchCorrection",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PunchCorrectionEvent_PunchNote",
                        column: x => x.NoteId,
                        principalSchema: "time",
                        principalTable: "PunchNote",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "CIX_PunchCorrection",
                schema: "time",
                table: "PunchCorrection",
                columns: new[] { "TenantId", "EmployeeId", "WorkdayDate", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PunchCorrection_ParentCorrectionId",
                schema: "time",
                table: "PunchCorrection",
                column: "ParentCorrectionId");

            migrationBuilder.CreateIndex(
                name: "IX_PunchCorrection_PendingEmployeeDue",
                schema: "time",
                table: "PunchCorrection",
                columns: new[] { "TenantId", "ResponseDueAtUtc" },
                filter: "[Status] = 'PendingEmployee'")
                .Annotation("SqlServer:Include", new[] { "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PunchCorrection_TargetPunchId",
                schema: "time",
                table: "PunchCorrection",
                column: "TargetPunchId");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrection_CreatedPunchId",
                schema: "time",
                table: "PunchCorrection",
                column: "CreatedPunchId",
                unique: true,
                filter: "[CreatedPunchId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrection_OpenPerPunch",
                schema: "time",
                table: "PunchCorrection",
                columns: new[] { "TenantId", "TargetPunchId" },
                unique: true,
                filter: "[Status] IN ('PendingEmployee', 'PendingApproval') AND [TargetPunchId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrection_ReasonNoteId",
                schema: "time",
                table: "PunchCorrection",
                column: "ReasonNoteId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "CIX_PunchCorrectionEvent",
                schema: "time",
                table: "PunchCorrectionEvent",
                columns: new[] { "TenantId", "CorrectionId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_PunchCorrectionEvent_CorrectionId",
                schema: "time",
                table: "PunchCorrectionEvent",
                column: "CorrectionId");

            migrationBuilder.CreateIndex(
                name: "UQ_PunchCorrectionEvent_NoteId",
                schema: "time",
                table: "PunchCorrectionEvent",
                column: "NoteId",
                unique: true,
                filter: "[NoteId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PunchCorrectionEvent",
                schema: "time");

            migrationBuilder.DropTable(
                name: "PunchCorrection",
                schema: "time");
        }
    }
}
