using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ArcoRequestsEventsResolutionsAndCommandRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ArcoRequest",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FolioNumber = table.Column<long>(type: "bigint", nullable: false),
                    Folio = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Controller = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Intake = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Channel = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubjectEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequesterIsSubject = table.Column<bool>(type: "bit", nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReceivedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ForwardDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ForwardedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    PreventiveAlertDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ResponseDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExtendedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ExtensionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AnsweredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    OutcomeCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    EffectDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RejectionReasonCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ClosedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RequestNoteText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ResponseExportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArcoRequest", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_ArcoRequest_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_ArcoRequest_Answer", "[Status] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn') OR ([Status] IN ('Answered', 'Effected') AND [AnsweredAtUtc] IS NOT NULL AND [OutcomeCode] IS NOT NULL AND [EffectDueDate] IS NOT NULL) OR ([Status] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Rejected', 'Withdrawn') AND [AnsweredAtUtc] IS NULL AND [OutcomeCode] IS NULL AND [EffectDueDate] IS NULL)");
                    table.CheckConstraint("CK_ArcoRequest_Channel", "[Channel] IN ('App', 'Web', 'Email', 'Paper')");
                    table.CheckConstraint("CK_ArcoRequest_ChannelOfIntake", "[Intake] NOT IN ('SubjectPortal', 'HumanResources', 'ReceivedByJornada') OR [Channel] NOT IN ('App', 'Web', 'Email', 'Paper') OR ([Intake] = 'SubjectPortal' AND [Channel] IN ('App', 'Web')) OR ([Intake] = 'HumanResources' AND [Channel] IN ('Email', 'Paper')) OR ([Intake] = 'ReceivedByJornada' AND [Channel] IN ('Email', 'Paper'))");
                    table.CheckConstraint("CK_ArcoRequest_Closed", "[Status] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn') OR ([Status] IN ('Effected', 'Rejected', 'Withdrawn') AND [ClosedAtUtc] IS NOT NULL) OR ([Status] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered') AND [ClosedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_ArcoRequest_Controller", "[Controller] IN ('Employer')");
                    table.CheckConstraint("CK_ArcoRequest_Deadlines", "[PreventiveAlertDate] > [ReceivedDate] AND [ResponseDueDate] > [PreventiveAlertDate] AND ([ForwardDueDate] IS NULL OR ([ForwardDueDate] > [ReceivedDate] AND [ForwardDueDate] < [ResponseDueDate])) AND ([EffectDueDate] IS NULL OR [EffectDueDate] > [ReceivedDate])");
                    table.CheckConstraint("CK_ArcoRequest_Extension", "[Status] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn') OR [Status] IN ('Answered', 'Effected', 'Rejected', 'Withdrawn') OR ([Status] IN ('Extended') AND [ExtendedAtUtc] IS NOT NULL) OR ([Status] IN ('Received', 'IdentityVerified', 'InProgress') AND [ExtendedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_ArcoRequest_ExtensionReason", "[ExtensionReason] IS NULL OR ([ExtendedAtUtc] IS NOT NULL AND LEN([ExtensionReason]) > 0)");
                    table.CheckConstraint("CK_ArcoRequest_Folio", "[Folio] = 'A-' + CASE WHEN [FolioNumber] < 10000 THEN RIGHT('000' + CAST([FolioNumber] AS varchar(14)), 4) ELSE CAST([FolioNumber] AS varchar(14)) END AND DATALENGTH([Folio]) = LEN([Folio])");
                    table.CheckConstraint("CK_ArcoRequest_FolioNumber", "[FolioNumber] BETWEEN 1 AND 99999999999999");
                    table.CheckConstraint("CK_ArcoRequest_Forward", "[Intake] NOT IN ('SubjectPortal', 'HumanResources', 'ReceivedByJornada') OR [Controller] NOT IN ('Employer') OR [Status] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn') OR (([Intake] = 'ReceivedByJornada' AND [Controller] = 'Employer') AND [ForwardDueDate] IS NOT NULL AND ([ForwardedAtUtc] IS NOT NULL OR [Status] IN ('Received', 'Withdrawn'))) OR (NOT ([Intake] = 'ReceivedByJornada' AND [Controller] = 'Employer') AND [ForwardDueDate] IS NULL AND [ForwardedAtUtc] IS NULL)");
                    table.CheckConstraint("CK_ArcoRequest_Intake", "[Intake] IN ('SubjectPortal', 'HumanResources', 'ReceivedByJornada')");
                    table.CheckConstraint("CK_ArcoRequest_Kind", "[Kind] IN ('Access', 'Rectification', 'Cancellation', 'Opposition')");
                    table.CheckConstraint("CK_ArcoRequest_Order", "[ForwardedAtUtc] >= [ReceivedAtUtc] AND [ExtendedAtUtc] >= [ReceivedAtUtc] AND [ExtendedAtUtc] >= [ForwardedAtUtc] AND [AnsweredAtUtc] >= [ReceivedAtUtc] AND [AnsweredAtUtc] >= [ForwardedAtUtc] AND [AnsweredAtUtc] >= [ExtendedAtUtc] AND [ClosedAtUtc] >= [ReceivedAtUtc] AND [ClosedAtUtc] >= [ForwardedAtUtc] AND [ClosedAtUtc] >= [ExtendedAtUtc] AND [ClosedAtUtc] >= [AnsweredAtUtc]");
                    table.CheckConstraint("CK_ArcoRequest_OutcomeCode", "[OutcomeCode] IS NULL OR [OutcomeCode] IN ('Granted', 'PartiallyGranted', 'Denied')");
                    table.CheckConstraint("CK_ArcoRequest_Portal", "[Intake] <> 'SubjectPortal' OR ([SubjectEmployeeId] IS NOT NULL AND [RequesterIsSubject] = 1 AND [Status] <> 'Received')");
                    table.CheckConstraint("CK_ArcoRequest_ReceivedDate", "[ReceivedDate] BETWEEN DATEADD(day, -1, CAST([ReceivedAtUtc] AS date)) AND DATEADD(day, 1, CAST([ReceivedAtUtc] AS date))");
                    table.CheckConstraint("CK_ArcoRequest_Rejection", "[Status] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn') OR ([Status] IN ('Rejected') AND [RejectionReasonCode] IS NOT NULL) OR ([Status] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Withdrawn') AND [RejectionReasonCode] IS NULL)");
                    table.CheckConstraint("CK_ArcoRequest_RejectionReasonCode", "[RejectionReasonCode] IS NULL OR [RejectionReasonCode] IN ('IdentityNotVerified', 'RequesterNotEntitled', 'RequirementsNotMet')");
                    table.CheckConstraint("CK_ArcoRequest_RequestNoteText", "[RequestNoteText] IS NULL OR LEN([RequestNoteText]) > 0");
                    table.CheckConstraint("CK_ArcoRequest_Status", "[Status] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn')");
                });

            migrationBuilder.CreateTable(
                name: "ArcoRequestEvent",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArcoRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Act = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FromStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ToStatus = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActedAs = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArcoRequestEvent", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_ArcoRequestEvent_Act", "[Act] IN ('Receive', 'Forward', 'VerifyIdentity', 'BeginAnalysis', 'Extend', 'Respond', 'Reject', 'MarkEffected', 'Withdraw')");
                    table.CheckConstraint("CK_ArcoRequestEvent_ActedAs", "[ActedAs] IN ('Subject', 'EmployerResponsible', 'JornadaProcessor')");
                    table.CheckConstraint("CK_ArcoRequestEvent_Actor", "[ActorKind] NOT IN ('User', 'System', 'Kiosk', 'Support') OR ([ActorKind] IN ('User', 'Support') AND [ActorUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_ArcoRequestEvent_ActorKind", "[ActorKind] IN ('User', 'System', 'Kiosk', 'Support')");
                    table.CheckConstraint("CK_ArcoRequestEvent_FromStatus", "[FromStatus] IS NULL OR [FromStatus] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn')");
                    table.CheckConstraint("CK_ArcoRequestEvent_ToStatus", "[ToStatus] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn')");
                    table.CheckConstraint("CK_ArcoRequestEvent_Transition", "[Act] NOT IN ('Receive', 'Forward', 'VerifyIdentity', 'BeginAnalysis', 'Extend', 'Respond', 'Reject', 'MarkEffected', 'Withdraw') OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn')) OR [ToStatus] NOT IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn') OR [ActedAs] NOT IN ('Subject', 'EmployerResponsible', 'JornadaProcessor') OR ([FromStatus] IS NULL AND (([Act] = 'Receive' AND [ToStatus] = 'IdentityVerified' AND [ActedAs] IN ('Subject')) OR ([Act] = 'Receive' AND [ToStatus] = 'Received' AND [ActedAs] IN ('EmployerResponsible', 'JornadaProcessor')))) OR ([FromStatus] IS NOT NULL AND (([Act] = 'Forward' AND [FromStatus] = 'Received' AND [ToStatus] = 'Received' AND [ActedAs] IN ('JornadaProcessor')) OR ([Act] = 'VerifyIdentity' AND [FromStatus] = 'Received' AND [ToStatus] = 'IdentityVerified' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Reject' AND [FromStatus] = 'Received' AND [ToStatus] = 'Rejected' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Withdraw' AND [FromStatus] = 'Received' AND [ToStatus] = 'Withdrawn' AND [ActedAs] IN ('Subject', 'EmployerResponsible')) OR ([Act] = 'BeginAnalysis' AND [FromStatus] = 'IdentityVerified' AND [ToStatus] = 'InProgress' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Reject' AND [FromStatus] = 'IdentityVerified' AND [ToStatus] = 'Rejected' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Withdraw' AND [FromStatus] = 'IdentityVerified' AND [ToStatus] = 'Withdrawn' AND [ActedAs] IN ('Subject', 'EmployerResponsible')) OR ([Act] = 'Extend' AND [FromStatus] = 'InProgress' AND [ToStatus] = 'Extended' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Respond' AND [FromStatus] = 'InProgress' AND [ToStatus] = 'Answered' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Reject' AND [FromStatus] = 'InProgress' AND [ToStatus] = 'Rejected' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Withdraw' AND [FromStatus] = 'InProgress' AND [ToStatus] = 'Withdrawn' AND [ActedAs] IN ('Subject', 'EmployerResponsible')) OR ([Act] = 'Respond' AND [FromStatus] = 'Extended' AND [ToStatus] = 'Answered' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Reject' AND [FromStatus] = 'Extended' AND [ToStatus] = 'Rejected' AND [ActedAs] IN ('EmployerResponsible')) OR ([Act] = 'Withdraw' AND [FromStatus] = 'Extended' AND [ToStatus] = 'Withdrawn' AND [ActedAs] IN ('Subject', 'EmployerResponsible')) OR ([Act] = 'MarkEffected' AND [FromStatus] = 'Answered' AND [ToStatus] = 'Effected' AND [ActedAs] IN ('EmployerResponsible'))))");
                    table.ForeignKey(
                        name: "FK_ArcoRequestEvent_ArcoRequest",
                        columns: x => new { x.TenantId, x.ArcoRequestId },
                        principalSchema: "compl",
                        principalTable: "ArcoRequest",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ArcoResolution",
                schema: "compl",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArcoRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CanonicalVersion = table.Column<int>(type: "int", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    OutcomeCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CanonicalJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResolutionSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArcoResolution", x => new { x.TenantId, x.ArcoRequestId })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("UQ_ArcoResolution_TenantId_ArcoRequestId_ResolutionSha256", x => new { x.TenantId, x.ArcoRequestId, x.ResolutionSha256 });
                    table.CheckConstraint("CK_ArcoResolution_CanonicalJson", "ISJSON([CanonicalJson], OBJECT) = 1");
                    table.CheckConstraint("CK_ArcoResolution_CanonicalVersion", "[CanonicalVersion] BETWEEN 1 AND 1");
                    table.CheckConstraint("CK_ArcoResolution_OutcomeCode", "[OutcomeCode] IN ('Granted', 'PartiallyGranted', 'Denied')");
                    table.ForeignKey(
                        name: "FK_ArcoResolution_ArcoRequest",
                        columns: x => new { x.TenantId, x.ArcoRequestId },
                        principalSchema: "compl",
                        principalTable: "ArcoRequest",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ArcoCommandRun",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArcoRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResolutionSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    Measure = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DataCategory = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsDryRun = table.Column<bool>(type: "bit", nullable: false),
                    OperatorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ItemCount = table.Column<int>(type: "int", nullable: false),
                    HeldCount = table.Column<int>(type: "int", nullable: false),
                    OutputSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArcoCommandRun", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_ArcoCommandRun_Completed", "[CompletedAtUtc] >= [StartedAtUtc]");
                    table.CheckConstraint("CK_ArcoCommandRun_Counts", "[ItemCount] >= 0 AND [HeldCount] >= 0");
                    table.CheckConstraint("CK_ArcoCommandRun_DataCategory", "[DataCategory] IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications')");
                    table.CheckConstraint("CK_ArcoCommandRun_Measure", "[Measure] IN ('Deliver', 'ProposeCorrection', 'EditWithAudit', 'Block', 'Suppress', 'AssignAlternativeMethod', 'ChangePreferences')");
                    table.CheckConstraint("CK_ArcoCommandRun_MeasureOfCategory", "[Measure] NOT IN ('Deliver', 'ProposeCorrection', 'EditWithAudit', 'Block', 'Suppress', 'AssignAlternativeMethod', 'ChangePreferences') OR [DataCategory] NOT IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications') OR ([DataCategory] IN ('TimeRecord') AND [Measure] IN ('Deliver', 'ProposeCorrection', 'Block')) OR ([DataCategory] IN ('Requests') AND [Measure] IN ('Deliver', 'ProposeCorrection', 'EditWithAudit', 'Block')) OR ([DataCategory] IN ('Location', 'Selfie', 'Network') AND [Measure] IN ('Deliver', 'Suppress', 'AssignAlternativeMethod')) OR ([DataCategory] IN ('RiskSignals', 'Audit') AND [Measure] IN ('Deliver')) OR ([DataCategory] IN ('HealthDocuments') AND [Measure] IN ('Deliver', 'EditWithAudit', 'Block')) OR ([DataCategory] IN ('Account') AND [Measure] IN ('Deliver', 'EditWithAudit', 'Block', 'ChangePreferences')) OR ([DataCategory] IN ('Notifications') AND [Measure] IN ('Deliver', 'Suppress', 'ChangePreferences'))");
                    table.ForeignKey(
                        name: "FK_ArcoCommandRun_ArcoResolution",
                        columns: x => new { x.TenantId, x.ArcoRequestId, x.ResolutionSha256 },
                        principalSchema: "compl",
                        principalTable: "ArcoResolution",
                        principalColumns: new[] { "TenantId", "ArcoRequestId", "ResolutionSha256" });
                });

            migrationBuilder.CreateIndex(
                name: "CIX_ArcoCommandRun",
                schema: "compl",
                table: "ArcoCommandRun",
                columns: new[] { "TenantId", "ArcoRequestId", "StartedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_ArcoCommandRun_TenantId_ArcoRequestId_ResolutionSha256",
                schema: "compl",
                table: "ArcoCommandRun",
                columns: new[] { "TenantId", "ArcoRequestId", "ResolutionSha256" });

            migrationBuilder.CreateIndex(
                name: "UQ_ArcoCommandRun_Execution",
                schema: "compl",
                table: "ArcoCommandRun",
                columns: new[] { "TenantId", "ArcoRequestId", "Measure", "DataCategory" },
                unique: true,
                filter: "[IsDryRun] = 0");

            migrationBuilder.CreateIndex(
                name: "CIX_ArcoRequest",
                schema: "compl",
                table: "ArcoRequest",
                columns: new[] { "TenantId", "FolioNumber" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_ArcoRequest_TenantId_Status_ResponseDueDate",
                schema: "compl",
                table: "ArcoRequest",
                columns: new[] { "TenantId", "Status", "ResponseDueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ArcoRequest_TenantId_SubjectEmployeeId",
                schema: "compl",
                table: "ArcoRequest",
                columns: new[] { "TenantId", "SubjectEmployeeId" },
                filter: "[SubjectEmployeeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_ArcoRequest_TenantId_Folio",
                schema: "compl",
                table: "ArcoRequest",
                columns: new[] { "TenantId", "Folio" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "CIX_ArcoRequestEvent",
                schema: "compl",
                table: "ArcoRequestEvent",
                columns: new[] { "TenantId", "ArcoRequestId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UQ_ArcoRequestEvent_TenantId_ArcoRequestId_Act",
                schema: "compl",
                table: "ArcoRequestEvent",
                columns: new[] { "TenantId", "ArcoRequestId", "Act" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_PurgeLogEntry_ArcoRequest",
                schema: "compl",
                table: "PurgeLogEntry",
                columns: new[] { "TenantId", "ArcoRequestId" },
                principalSchema: "compl",
                principalTable: "ArcoRequest",
                principalColumns: new[] { "TenantId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PurgeLogEntry_ArcoRequest",
                schema: "compl",
                table: "PurgeLogEntry");

            migrationBuilder.DropTable(
                name: "ArcoCommandRun",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "ArcoRequestEvent",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "ArcoResolution",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "ArcoRequest",
                schema: "compl");
        }
    }
}
