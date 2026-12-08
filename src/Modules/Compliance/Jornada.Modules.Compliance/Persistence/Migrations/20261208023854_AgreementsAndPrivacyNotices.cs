using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AgreementsAndPrivacyNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DpaAcceptance",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DpaVersion = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    AcceptedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SignatoryName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SignatoryRole = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DpaAcceptance", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_DpaAcceptance_Actor", "[ActorKind] = 'User' AND [ActorUserId] = [AcceptedByUserId]");
                    table.CheckConstraint("CK_DpaAcceptance_DpaVersion", "LEN([DpaVersion]) > 0");
                    table.CheckConstraint("CK_DpaAcceptance_SignatoryName", "LEN([SignatoryName]) > 0");
                    table.CheckConstraint("CK_DpaAcceptance_SignatoryRole", "LEN([SignatoryRole]) > 0");
                });

            migrationBuilder.CreateTable(
                name: "PrivacyNotice",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataContact = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    FullDraftMarkdown = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SimplifiedDraftMarkdown = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyNotice", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_PrivacyNotice_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_PrivacyNotice_DataContact", "[DataContact] IS NULL OR LEN([DataContact]) > 0");
                    table.CheckConstraint("CK_PrivacyNotice_FullDraftMarkdown", "[FullDraftMarkdown] IS NULL OR LEN([FullDraftMarkdown]) <= 200000");
                    table.CheckConstraint("CK_PrivacyNotice_SimplifiedDraftMarkdown", "[SimplifiedDraftMarkdown] IS NULL OR LEN([SimplifiedDraftMarkdown]) <= 200000");
                });

            migrationBuilder.CreateTable(
                name: "TimeRecordingAgreement",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DraftMarkdown = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimeRecordingAgreement", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_TimeRecordingAgreement_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_TimeRecordingAgreement_DraftMarkdown", "[DraftMarkdown] IS NULL OR LEN([DraftMarkdown]) <= 200000");
                    table.CheckConstraint("CK_TimeRecordingAgreement_Title", "LEN([Title]) > 0");
                });

            migrationBuilder.CreateTable(
                name: "PrivacyNoticeVersion",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrivacyNoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentMarkdown = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    SectionsChecklistJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    IsSubstantial = table.Column<bool>(type: "bit", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PublishedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyNoticeVersion", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_PrivacyNoticeVersion_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_PrivacyNoticeVersion_ContentMarkdown", "DATALENGTH([ContentMarkdown]) > 0");
                    table.CheckConstraint("CK_PrivacyNoticeVersion_FirstSubstantial", "[VersionNumber] > 1 OR [IsSubstantial] = 1");
                    table.CheckConstraint("CK_PrivacyNoticeVersion_Kind", "[Kind] IN ('Full', 'Simplified')");
                    table.CheckConstraint("CK_PrivacyNoticeVersion_SectionsChecklistJson", "ISJSON([SectionsChecklistJson], ARRAY) = 1");
                    table.CheckConstraint("CK_PrivacyNoticeVersion_Status", "[Status] IN ('Published', 'Superseded', 'Retired')");
                    table.CheckConstraint("CK_PrivacyNoticeVersion_VersionNumber", "[VersionNumber] >= 1");
                    table.ForeignKey(
                        name: "FK_PrivacyNoticeVersion_PrivacyNotice",
                        columns: x => new { x.TenantId, x.PrivacyNoticeId },
                        principalSchema: "compl",
                        principalTable: "PrivacyNotice",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "TimeRecordingAgreementVersion",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgreementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentMarkdown = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    SectionsChecklistJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    IsSubstantial = table.Column<bool>(type: "bit", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PublishedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimeRecordingAgreementVersion", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("UQ_TimeRecordingAgreementVersion_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_TimeRecordingAgreementVersion_ContentMarkdown", "DATALENGTH([ContentMarkdown]) > 0");
                    table.CheckConstraint("CK_TimeRecordingAgreementVersion_FirstSubstantial", "[VersionNumber] > 1 OR [IsSubstantial] = 1");
                    table.CheckConstraint("CK_TimeRecordingAgreementVersion_SectionsChecklistJson", "ISJSON([SectionsChecklistJson], ARRAY) = 1");
                    table.CheckConstraint("CK_TimeRecordingAgreementVersion_Status", "[Status] IN ('Published', 'Superseded', 'Retired')");
                    table.CheckConstraint("CK_TimeRecordingAgreementVersion_VersionNumber", "[VersionNumber] >= 1");
                    table.ForeignKey(
                        name: "FK_TimeRecordingAgreementVersion_Agreement",
                        columns: x => new { x.TenantId, x.AgreementId },
                        principalSchema: "compl",
                        principalTable: "TimeRecordingAgreement",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ConsentEvent",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Purpose = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Action = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PrivacyNoticeVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsentEvent", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_ConsentEvent_Action", "[Action] IN ('Shown', 'Granted', 'Revoked')");
                    table.CheckConstraint("CK_ConsentEvent_Actor", "([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL) OR ([ActorKind] = 'Kiosk' AND [Purpose] = 'PrivacyNoticeShown' AND [DeviceId] IS NOT NULL)");
                    table.CheckConstraint("CK_ConsentEvent_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_ConsentEvent_Purpose", "[Purpose] IN ('PrivacyNoticeShown', 'Location', 'Biometric', 'Communications')");
                    table.CheckConstraint("CK_ConsentEvent_Shape", "([Purpose] = 'PrivacyNoticeShown' AND [Action] = 'Shown' AND [PrivacyNoticeVersionId] IS NOT NULL) OR ([Purpose] <> 'PrivacyNoticeShown' AND [Action] <> 'Shown')");
                    table.ForeignKey(
                        name: "FK_ConsentEvent_PrivacyNoticeVersion",
                        columns: x => new { x.TenantId, x.PrivacyNoticeVersionId },
                        principalSchema: "compl",
                        principalTable: "PrivacyNoticeVersion",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "AgreementAcceptance",
                schema: "compl",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgreementVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Channel = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ContentSha256 = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IpCommitment = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    ReauthAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    EvidenceAttachmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExternalReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LedgerSeq = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OnBehalfOfUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgreementAcceptance", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_AgreementAcceptance_Action", "[Action] IN ('Accepted', 'Declined')");
                    table.CheckConstraint("CK_AgreementAcceptance_Actor", "[ActorKind] = 'User' AND [ActorUserId] IS NOT NULL");
                    table.CheckConstraint("CK_AgreementAcceptance_Channel", "[Channel] IN ('App', 'Web', 'Paper', 'Cct', 'InternalRegulation')");
                    table.CheckConstraint("CK_AgreementAcceptance_Declined", "[Action] = 'Accepted' OR [Channel] IN ('App', 'Web')");
                    table.CheckConstraint("CK_AgreementAcceptance_DeviceId", "[DeviceId] IS NULL OR [Channel] = 'App'");
                    table.CheckConstraint("CK_AgreementAcceptance_Evidence", "([Channel] IN ('App', 'Web') AND [ExternalReference] IS NULL AND [EvidenceAttachmentId] IS NULL) OR ([Channel] = 'Paper' AND ([ExternalReference] IS NOT NULL OR [EvidenceAttachmentId] IS NOT NULL)) OR ([Channel] IN ('Cct', 'InternalRegulation') AND [ExternalReference] IS NOT NULL)");
                    table.CheckConstraint("CK_AgreementAcceptance_ExternalReference", "[ExternalReference] IS NULL OR LEN([ExternalReference]) > 0");
                    table.CheckConstraint("CK_AgreementAcceptance_LedgerSeq", "[LedgerSeq] >= 1");
                    table.CheckConstraint("CK_AgreementAcceptance_ReauthAtUtc", "[ReauthAtUtc] IS NULL OR [ReauthAtUtc] <= [RecordedAtUtc]");
                    table.ForeignKey(
                        name: "FK_AgreementAcceptance_Version",
                        columns: x => new { x.TenantId, x.AgreementVersionId },
                        principalSchema: "compl",
                        principalTable: "TimeRecordingAgreementVersion",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "EmployeeAgreementStatus",
                schema: "compl",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AcceptedVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PendingVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAgreementStatus", x => new { x.TenantId, x.EmployeeId, x.EmployerId });
                    table.CheckConstraint("CK_EmployeeAgreementStatus_Shape", "([Status] = 'WithoutAgreement' AND [AcceptedVersionId] IS NULL) OR ([Status] = 'Accepted' AND [AcceptedVersionId] IS NOT NULL AND [PendingVersionId] IS NULL) OR ([Status] = 'PendingReacceptance' AND [AcceptedVersionId] IS NOT NULL AND [PendingVersionId] IS NOT NULL) OR ([Status] = 'Declined' AND [PendingVersionId] IS NOT NULL)");
                    table.CheckConstraint("CK_EmployeeAgreementStatus_Status", "[Status] IN ('WithoutAgreement', 'Accepted', 'PendingReacceptance', 'Declined')");
                    table.CheckConstraint("CK_EmployeeAgreementStatus_Versions", "[AcceptedVersionId] IS NULL OR [PendingVersionId] IS NULL OR [AcceptedVersionId] <> [PendingVersionId]");
                    table.ForeignKey(
                        name: "FK_EmployeeAgreementStatus_AcceptedVersion",
                        columns: x => new { x.TenantId, x.AcceptedVersionId },
                        principalSchema: "compl",
                        principalTable: "TimeRecordingAgreementVersion",
                        principalColumns: new[] { "TenantId", "Id" });
                    table.ForeignKey(
                        name: "FK_EmployeeAgreementStatus_PendingVersion",
                        columns: x => new { x.TenantId, x.PendingVersionId },
                        principalSchema: "compl",
                        principalTable: "TimeRecordingAgreementVersion",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "CIX_AgreementAcceptance",
                schema: "compl",
                table: "AgreementAcceptance",
                columns: new[] { "TenantId", "EmployeeId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_AgreementAcceptance_TenantId_AgreementVersionId",
                schema: "compl",
                table: "AgreementAcceptance",
                columns: new[] { "TenantId", "AgreementVersionId" });

            migrationBuilder.CreateIndex(
                name: "CIX_ConsentEvent",
                schema: "compl",
                table: "ConsentEvent",
                columns: new[] { "TenantId", "EmployeeId", "RecordedAtUtc", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_ConsentEvent_TenantId_PrivacyNoticeVersionId",
                schema: "compl",
                table: "ConsentEvent",
                columns: new[] { "TenantId", "PrivacyNoticeVersionId" });

            migrationBuilder.CreateIndex(
                name: "CIX_DpaAcceptance",
                schema: "compl",
                table: "DpaAcceptance",
                columns: new[] { "TenantId", "DpaVersion" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAgreementStatus_TenantId_AcceptedVersionId",
                schema: "compl",
                table: "EmployeeAgreementStatus",
                columns: new[] { "TenantId", "AcceptedVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAgreementStatus_TenantId_EmployerId_Status",
                schema: "compl",
                table: "EmployeeAgreementStatus",
                columns: new[] { "TenantId", "EmployerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAgreementStatus_TenantId_PendingVersionId",
                schema: "compl",
                table: "EmployeeAgreementStatus",
                columns: new[] { "TenantId", "PendingVersionId" });

            migrationBuilder.CreateIndex(
                name: "CIX_PrivacyNotice",
                schema: "compl",
                table: "PrivacyNotice",
                columns: new[] { "TenantId", "EmployerId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "CIX_PrivacyNoticeVersion",
                schema: "compl",
                table: "PrivacyNoticeVersion",
                columns: new[] { "TenantId", "PrivacyNoticeId", "Kind", "VersionNumber" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UQ_PrivacyNoticeVersion_InForce",
                schema: "compl",
                table: "PrivacyNoticeVersion",
                columns: new[] { "TenantId", "PrivacyNoticeId", "Kind" },
                unique: true,
                filter: "[Status] = 'Published'");

            migrationBuilder.CreateIndex(
                name: "CIX_TimeRecordingAgreement",
                schema: "compl",
                table: "TimeRecordingAgreement",
                columns: new[] { "TenantId", "EmployerId" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "CIX_TimeRecordingAgreementVersion",
                schema: "compl",
                table: "TimeRecordingAgreementVersion",
                columns: new[] { "TenantId", "AgreementId", "VersionNumber" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UQ_TimeRecordingAgreementVersion_InForce",
                schema: "compl",
                table: "TimeRecordingAgreementVersion",
                columns: new[] { "TenantId", "AgreementId" },
                unique: true,
                filter: "[Status] = 'Published'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgreementAcceptance",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "ConsentEvent",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "DpaAcceptance",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "EmployeeAgreementStatus",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "PrivacyNoticeVersion",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "TimeRecordingAgreementVersion",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "PrivacyNotice",
                schema: "compl");

            migrationBuilder.DropTable(
                name: "TimeRecordingAgreement",
                schema: "compl");
        }
    }
}
