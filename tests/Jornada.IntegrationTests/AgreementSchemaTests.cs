using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// The tables of the agreement, the privacy notice, the consents and the data processing agreement (BLK-F1-020 part 20b; 06 ENT-TimeRecordingAgreement,
/// ENT-AgreementAcceptance, ENT-EmployeeAgreementStatus, ENT-PrivacyNotice, ENT-ConsentEvent, ENT-DpaAcceptance): of a published version only its status
/// changes, the acts are append-only (TST-046), and their check constraints keep RN-168, RN-189, D15 and PRV-005 whoever writes them.
/// </summary>
public sealed class AgreementSchemaTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string TenantA => $"'{TestDatabase.TenantA.Value}'";

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_a_version_only_its_status_changes_and_the_acceptances_the_consents_and_the_dpa_are_append_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var round = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            round++;
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, AcceptanceOf(rows))).ShouldBe(1, $"control: {role} records an acceptance");
                (await AppendOnlyTests.ExecuteAsync(connection, ConsentOf(rows))).ShouldBe(1, $"control: {role} records a consent");
                (await AppendOnlyTests.ExecuteAsync(connection, DpaOf(rows, ("DpaVersion", $"'2027-0{round}'")))).ShouldBe(1, $"control: {role} records a DPA");
                (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.TimeRecordingAgreementVersion SET Status = 'Superseded';"))
                    .ShouldBe(1, $"control: {role} supersedes a version");
                (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.PrivacyNoticeVersion SET Status = 'Retired';")).ShouldBe(1, $"control: {role} retires a notice");
                (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.TimeRecordingAgreement SET DraftMarkdown = N'## Borrador';"))
                    .ShouldBe(1, $"control: {role} edits the draft of the agreement");
                (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.PrivacyNotice SET DataContact = N'Oficina de privacidad';"))
                    .ShouldBe(1, $"control: {role} edits the contact of the data");
                (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.EmployeeAgreementStatus SET UpdatedAtUtc = SYSUTCDATETIME();"))
                    .ShouldBe(1, $"control: {role} rebuilds the standing");

                foreach (var column in new[]
                {
                    "AgreementId", "VersionNumber", "ContentMarkdown", "ContentSha256", "SectionsChecklistJson", "IsSubstantial", "PublishedAtUtc",
                    "PublishedByUserId", "TenantId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                        connection, $"UPDATE compl.TimeRecordingAgreementVersion SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: the content of a version is not a column the application may update: {column}");
                }

                foreach (var column in new[] { "PrivacyNoticeId", "Kind", "VersionNumber", "ContentMarkdown", "ContentSha256", "IsSubstantial", "TenantId" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.PrivacyNoticeVersion SET {column} = {column};")))
                        .Number.ShouldBe(230, $"{role}: the content of a version of the notice: {column}");
                }

                foreach (var table in new[] { "compl.TimeRecordingAgreementVersion", "compl.PrivacyNoticeVersion" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number
                        .ShouldBe(229, $"{role}: a version is never deleted ({table})");
                }

                foreach (var (table, column) in new[] { ("compl.AgreementAcceptance", "Channel"), ("compl.ConsentEvent", "Action"), ("compl.DpaAcceptance", "SignatoryRole") })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE {table} SET {column} = {column};"))).Number
                        .ShouldBe(229, $"{role}: UPDATE of {table} is denied");
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number
                        .ShouldBe(229, $"{role}: DELETE of {table} is denied");
                }
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.TimeRecordingAgreementVersion SET ContentMarkdown = N'otro';")))
            .Number.ShouldBe(51001, "the trigger stops even the owner: the text of a published version never changes");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.PrivacyNoticeVersion SET Kind = 'Full';"))).Number
            .ShouldBe(51001, "nor the kind of a notice");
        foreach (var table in new[] { "compl.AgreementAcceptance", "compl.ConsentEvent", "compl.DpaAcceptance" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE {table} SET ActorKind = ActorKind;"))).Number
                .ShouldBe(51000, $"the trigger stops even the owner ({table})");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number.ShouldBe(51000, table);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.AgreementAcceptance;")).ShouldBe(3, "nothing changed: the one seeded and the two recorded");
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.ConsentEvent;")).ShouldBe(3);
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.DpaAcceptance;")).ShouldBe(3);
        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.TimeRecordingAgreementVersion WHERE ContentMarkdown = N'## Medio electrónico {#medio-electronico}';"))
            .ShouldBe(1);
    }

    [Fact]
    public async Task RN_189_at_most_one_version_is_in_force_per_document_the_first_one_is_substantial_and_a_version_hangs_only_from_its_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        var other = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantB);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, VersionOf(rows.Agreement))).ShouldBe(1, "control: v2 superseded beside v1 in force");
        (await AppendOnlyTests.ExecuteAsync(connection, NoticeVersionOf(rows.Notice, ("Kind", "'Full'"), ("VersionNumber", "1"), ("Status", "'Published'"), ("IsSubstantial", "1"))))
            .ShouldBe(1, "control: the full notice has its own version in force beside the simplified one");
        foreach (var (statement, index) in new[]
        {
            (VersionOf(rows.Agreement, ("VersionNumber", "3"), ("Status", "'Published'")), "UQ_TimeRecordingAgreementVersion_InForce"),
            (VersionOf(rows.Agreement), "CIX_TimeRecordingAgreementVersion: version 2 again"),
            (NoticeVersionOf(rows.Notice, ("VersionNumber", "2"), ("Status", "'Published'")), "UQ_PrivacyNoticeVersion_InForce"),
            (NoticeVersionOf(rows.Notice, ("VersionNumber", "1"), ("IsSubstantial", "1")), "CIX_PrivacyNoticeVersion: simplified version 1 again"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(2601, index);
        }

        var fresh = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES ('{fresh}', {TenantA}, NEWID(), N'Otro convenio');
            """)).ShouldBe(1, "control: an agreement of another employer");
        var freshNotice = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId) VALUES ('{freshNotice}', {TenantA}, NEWID());
            """)).ShouldBe(1, "control: a notice of another employer, still without versions");
        foreach (var (statement, constraint) in new[]
        {
            (VersionOf(fresh, ("VersionNumber", "1"), ("IsSubstantial", "0")), "CK_TimeRecordingAgreementVersion_FirstSubstantial"),
            (VersionOf(fresh, ("VersionNumber", "0")), "CK_TimeRecordingAgreementVersion_VersionNumber"),
            (VersionOf(fresh, ("Status", "'Draft'")), "CK_TimeRecordingAgreementVersion_Status: a version is born published"),
            (VersionOf(fresh, ("Status", "'published'")), "CK_TimeRecordingAgreementVersion_Status, case-sensitive"),
            (VersionOf(fresh, ("ContentMarkdown", "N''")), "CK_TimeRecordingAgreementVersion_ContentMarkdown"),
            (VersionOf(fresh, ("SectionsChecklistJson", "N'{}'")), "CK_TimeRecordingAgreementVersion_SectionsChecklistJson: an array of keys"),
            (VersionOf(fresh, ("SectionsChecklistJson", "N'medio-electronico'")), "CK_TimeRecordingAgreementVersion_SectionsChecklistJson: JSON"),
            (VersionOf(other.Agreement), "FK_TimeRecordingAgreementVersion_Agreement: the agreement of another tenant (MINOR of #120)"),
            (NoticeVersionOf(freshNotice, ("VersionNumber", "1"), ("IsSubstantial", "0")), "CK_PrivacyNoticeVersion_FirstSubstantial (MINOR of #278)"),
            (NoticeVersionOf(freshNotice, ("VersionNumber", "0"), ("IsSubstantial", "1")), "CK_PrivacyNoticeVersion_VersionNumber (MINOR of #278)"),
            (NoticeVersionOf(freshNotice, ("Status", "'Draft'")), "CK_PrivacyNoticeVersion_Status: a version is born published (MINOR of #278)"),
            (NoticeVersionOf(freshNotice, ("Status", "'published'")), "CK_PrivacyNoticeVersion_Status, case-sensitive (MINOR of #278)"),
            (NoticeVersionOf(freshNotice, ("ContentMarkdown", "N''")), "CK_PrivacyNoticeVersion_ContentMarkdown (MINOR of #278)"),
            (NoticeVersionOf(rows.Notice, ("Kind", "'Short'")), "CK_PrivacyNoticeVersion_Kind"),
            (NoticeVersionOf(rows.Notice, ("Kind", "'Full'"), ("VersionNumber", "2"), ("IsSubstantial", "1"), ("SectionsChecklistJson", "N'{\"responsable\":1}'")),
                "CK_PrivacyNoticeVersion_SectionsChecklistJson"),
            (NoticeVersionOf(other.Notice), "FK_PrivacyNoticeVersion_PrivacyNotice: the notice of another tenant"),
            ($"INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES (NEWID(), {TenantA}, '{rows.Employer}', N'Segundo');",
                "CIX_TimeRecordingAgreement: one agreement per employer"),
            ($"INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES (NEWID(), {TenantA}, NEWID(), N'');",
                "CK_TimeRecordingAgreement_Title"),
            ($"INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title, DraftMarkdown) VALUES (NEWID(), {TenantA}, NEWID(), N'Largo', REPLICATE(CONVERT(nvarchar(max), N'a'), 200001));",
                "CK_TimeRecordingAgreement_DraftMarkdown: longer than DocumentTemplate.MaxLength"),
            ($"INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, DataContact) VALUES (NEWID(), {TenantA}, NEWID(), N'');", "CK_PrivacyNotice_DataContact"),
            ($"INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, FullDraftMarkdown) VALUES (NEWID(), {TenantA}, NEWID(), REPLICATE(CONVERT(nvarchar(max), N'a'), 200001));",
                "CK_PrivacyNotice_FullDraftMarkdown: longer than DocumentTemplate.MaxLength (MINOR of #278)"),
            ($"INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, SimplifiedDraftMarkdown) VALUES (NEWID(), {TenantA}, NEWID(), REPLICATE(CONVERT(nvarchar(max), N'a'), 200001));",
                "CK_PrivacyNotice_SimplifiedDraftMarkdown: longer than DocumentTemplate.MaxLength (MINOR of #278)"),
        })
        {
            var number = (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number;
            number.ShouldBe(constraint.StartsWith("CIX_", StringComparison.Ordinal) ? 2601 : 547, constraint);
        }
    }

    [Fact]
    public async Task RN_168_D15_an_acceptance_carries_the_evidence_of_its_channel_and_only_the_person_declines()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        var other = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantB);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var (overrides, act) in new (Pair[] Overrides, string Act)[]
        {
            ([("Channel", "'App'"), ("DeviceId", "NEWID()"), ("IpCommitment", "CRYPT_GEN_RANDOM(32)"), ("ReauthAtUtc", "DATEADD(MINUTE, -1, SYSUTCDATETIME())")], "accepted in the app"),
            ([("Action", "'Declined'"), ("Channel", "'Web'")], "declined on the web"),
            ([("Action", "'Declined'"), ("Channel", "'App'"), ("DeviceId", "NEWID()")], "declined in the app"),
            ([("Channel", "'Paper'"), ("ExternalReference", "N'Convenio firmado el 4 de enero, archivo de RH'")], "on paper, described"),
            ([("Channel", "'Paper'"), ("EvidenceAttachmentId", "NEWID()")], "on paper, scanned"),
            ([("Channel", "'Cct'"), ("ExternalReference", "N'Cláusula 14 del CCT'")], "by the CCT"),
            ([("Channel", "'InternalRegulation'"), ("ExternalReference", "N'Artículo 9 del RIT'"), ("EvidenceAttachmentId", "NEWID()")], "by the regulation"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, AcceptanceOf(rows, overrides))).ShouldBe(1, act);
        }

        foreach (var (overrides, constraint) in new (Pair[] Overrides, string Constraint)[]
        {
            ([("Action", "'Declined'"), ("Channel", "'Paper'"), ("ExternalReference", "N'Hoja firmada'")], "CK_AgreementAcceptance_Declined: HR never declines for the person"),
            ([("Action", "'Declined'"), ("Channel", "'Cct'"), ("ExternalReference", "N'Cláusula 14'")], "CK_AgreementAcceptance_Declined"),
            ([("Channel", "'Paper'")], "CK_AgreementAcceptance_Evidence: paper without its scan or its description"),
            ([("Channel", "'Cct'"), ("EvidenceAttachmentId", "NEWID()")], "CK_AgreementAcceptance_Evidence: the CCT without its clause"),
            ([("Channel", "'Web'"), ("ExternalReference", "N'Cláusula'")], "CK_AgreementAcceptance_Evidence: the person carries no evidence of HR"),
            ([("Channel", "'App'"), ("EvidenceAttachmentId", "NEWID()")], "CK_AgreementAcceptance_Evidence"),
            ([("Channel", "'Web'"), ("DeviceId", "NEWID()")], "CK_AgreementAcceptance_DeviceId: only the app has a device"),
            ([("Channel", "'Paper'"), ("ExternalReference", "N'Hoja'"), ("DeviceId", "NEWID()")], "CK_AgreementAcceptance_DeviceId"),
            ([("Channel", "'Cct'"), ("ExternalReference", "N''")], "CK_AgreementAcceptance_ExternalReference"),
            ([("ActorKind", "'System'"), ("ActorUserId", "NULL")], "CK_AgreementAcceptance_Actor: the system never accepts"),
            ([("ActorUserId", "NULL")], "CK_AgreementAcceptance_Actor: a person acts with their user"),
            ([("ReauthAtUtc", "DATEADD(MINUTE, 1, SYSUTCDATETIME())")], "CK_AgreementAcceptance_ReauthAtUtc"),
            ([("LedgerSeq", "0")], "CK_AgreementAcceptance_LedgerSeq"),
            ([("Action", "'Rejected'")], "CK_AgreementAcceptance_Action"),
            ([("Channel", "'web'")], "CK_AgreementAcceptance_Channel, case-sensitive"),
            ([("AgreementVersionId", $"'{other.Version}'")], "FK_AgreementAcceptance_Version: the version of another tenant"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AcceptanceOf(rows, overrides)))).Number.ShouldBe(547, constraint);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM compl.AgreementAcceptance;")).ShouldBe(8, "the one seeded and the seven allowed");
    }

    [Fact]
    public async Task RN_168_the_standing_of_a_person_has_exactly_the_versions_its_status_has()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var v2 = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, VersionOf(rows.Agreement, ("Id", $"'{v2}'")))).ShouldBe(1, "control: a second version");
        var v1 = $"'{rows.Version}'";
        var second = $"'{v2}'";

        foreach (var (status, accepted, pending) in new[]
        {
            ("WithoutAgreement", "NULL", "NULL"), ("WithoutAgreement", "NULL", second), ("Accepted", v1, "NULL"), ("PendingReacceptance", v1, second),
            ("Declined", "NULL", second), ("Declined", v1, second),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, StandingOf(rows, status, accepted, pending))).ShouldBe(1, $"{status} ({accepted}, {pending})");
        }

        foreach (var (status, accepted, pending, constraint) in new[]
        {
            ("WithoutAgreement", v1, "NULL", "CK_EmployeeAgreementStatus_Shape: without an agreement nothing was accepted"),
            ("Accepted", "NULL", "NULL", "CK_EmployeeAgreementStatus_Shape: accepted names its version"),
            ("Accepted", v1, second, "CK_EmployeeAgreementStatus_Shape: accepted has nothing pending"),
            ("PendingReacceptance", "NULL", second, "CK_EmployeeAgreementStatus_Shape: a reacceptance follows an acceptance"),
            ("PendingReacceptance", v1, "NULL", "CK_EmployeeAgreementStatus_Shape: a reacceptance names the version pending"),
            ("Declined", v1, "NULL", "CK_EmployeeAgreementStatus_Shape: a decline names the version declined"),
            ("PendingReacceptance", second, second, "CK_EmployeeAgreementStatus_Versions"),
            ("Pending", v1, second, "CK_EmployeeAgreementStatus_Status"),
            ("Accepted", "NEWID()", "NULL", "FK_EmployeeAgreementStatus_AcceptedVersion"),
            ("Declined", "NULL", "NEWID()", "FK_EmployeeAgreementStatus_PendingVersion"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, StandingOf(rows, status, accepted, pending)))).Number
                .ShouldBe(547, constraint);
        }
    }

    [Fact]
    public async Task PRV_005_PRV_006_a_consent_event_is_the_notice_shown_with_its_version_or_a_consent_granted_or_revoked_by_the_person()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        var other = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantB);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var notice = $"'{rows.NoticeVersion}'";

        foreach (var (overrides, consent) in new (Pair[] Overrides, string Consent)[]
        {
            ([("Purpose", "'PrivacyNoticeShown'"), ("Action", "'Shown'"), ("PrivacyNoticeVersionId", notice), ("DeviceId", "NEWID()")], "the notice shown in the app"),
            ([("Purpose", "'PrivacyNoticeShown'"), ("Action", "'Shown'"), ("PrivacyNoticeVersionId", notice), ("DeviceId", "NEWID()"), ("ActorKind", "'Kiosk'"), ("ActorUserId", "NULL")],
                "the notice shown in a kiosk (UX-062)"),
            ([], "location granted"),
            ([("Purpose", "'Communications'"), ("Action", "'Revoked'"), ("PrivacyNoticeVersionId", notice)], "communications revoked, under the notice in force"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, ConsentOf(rows, overrides))).ShouldBe(1, consent);
        }

        foreach (var (overrides, constraint) in new (Pair[] Overrides, string Constraint)[]
        {
            ([("Purpose", "'PrivacyNoticeShown'"), ("Action", "'Granted'"), ("PrivacyNoticeVersionId", notice)], "CK_ConsentEvent_Shape: the notice shown is not a consent"),
            ([("Action", "'Shown'"), ("PrivacyNoticeVersionId", notice)], "CK_ConsentEvent_Shape: only the notice is shown"),
            ([("Purpose", "'PrivacyNoticeShown'"), ("Action", "'Shown'")], "CK_ConsentEvent_Shape: the notice shown names its version"),
            ([("ActorKind", "'Kiosk'"), ("ActorUserId", "NULL"), ("DeviceId", "NEWID()")], "CK_ConsentEvent_Actor: a kiosk only shows the notice"),
            ([("Purpose", "'PrivacyNoticeShown'"), ("Action", "'Shown'"), ("PrivacyNoticeVersionId", notice), ("ActorKind", "'Kiosk'"), ("ActorUserId", "NULL")],
                "CK_ConsentEvent_Actor: a kiosk names itself"),
            ([("ActorKind", "'System'"), ("ActorUserId", "NULL")], "CK_ConsentEvent_Actor: the system never consents"),
            ([("ActorUserId", "NULL")], "CK_ConsentEvent_Actor: a person acts with their user"),
            ([("LedgerSeq", "0")], "CK_ConsentEvent_LedgerSeq"),
            ([("Purpose", "'Marketing'")], "CK_ConsentEvent_Purpose"),
            ([("Action", "'granted'")], "CK_ConsentEvent_Action, case-sensitive"),
            ([("Purpose", "'PrivacyNoticeShown'"), ("Action", "'Shown'"), ("PrivacyNoticeVersionId", $"'{other.NoticeVersion}'")],
                "FK_ConsentEvent_PrivacyNoticeVersion: the notice of another tenant"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ConsentOf(rows, overrides)))).Number.ShouldBe(547, constraint);
        }
    }

    [Fact]
    public async Task PRV_001_a_tenant_accepts_each_version_of_the_dpa_once_signed_by_the_administrator_who_accepts_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        (await AppendOnlyTests.ExecuteAsync(connection, DpaOf(rows))).ShouldBe(1, "control: a later version of the DPA");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DpaOf(rows)))).Number
            .ShouldBe(2601, "CIX_DpaAcceptance: one acceptance per version");
        foreach (var (overrides, constraint) in new (Pair[] Overrides, string Constraint)[]
        {
            ([("DpaVersion", "'2027-07'"), ("ActorUserId", "NEWID()")], "CK_DpaAcceptance_Actor: the one who acts is the one who accepts"),
            ([("DpaVersion", "'2027-08'"), ("ActorKind", "'Support'"), ("ActorUserId", $"'{rows.User}'")], "CK_DpaAcceptance_Actor: support never accepts for the tenant"),
            ([("DpaVersion", "'2027-09'"), ("SignatoryName", "N''")], "CK_DpaAcceptance_SignatoryName"),
            ([("DpaVersion", "'2027-10'"), ("SignatoryRole", "N''")], "CK_DpaAcceptance_SignatoryRole"),
            ([("DpaVersion", "''")], "CK_DpaAcceptance_DpaVersion"),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DpaOf(rows, overrides)))).Number.ShouldBe(547, constraint);
        }
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_agreements_the_notices_and_the_standings_of_a_tenant_are_invisible_and_closed_to_another()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await TestDatabase.AddAgreementRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        foreach (var table in Tables)
        {
            (await CountAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: the filter predicate of TenantIsolation");
        }

        // An agreement and a notice of another employer without versions, and the standing of a person without an agreement, so moving them meets only the
        // block predicate: the key of one with versions is held by their foreign keys (547 before the predicate is evaluated).
        var loose = Guid.CreateVersion7();
        var looseEmployee = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(owner, $"""
            INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES (NEWID(), {TenantA}, '{loose}', N'Sin versiones');
            INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId) VALUES (NEWID(), {TenantA}, '{loose}');
            INSERT INTO compl.EmployeeAgreementStatus (TenantId, EmployeeId, EmployerId, Status, UpdatedAtUtc)
            VALUES ({TenantA}, '{looseEmployee}', '{loose}', 'WithoutAgreement', SYSUTCDATETIME());
            """)).ShouldBe(3, "control");

        // The application updates and deletes the agreements, the notices and the standings (06 §5.1), so neither may reach a row of another tenant (MINOR
        // 4817718508 of #235): tenant B changes and deletes nothing of A, and A cannot move its row to B.
        foreach (var (table, rows) in new[]
        {
            ("compl.TimeRecordingAgreement", $"EmployerId = '{loose}'"), ("compl.PrivacyNotice", $"EmployerId = '{loose}'"), ("compl.EmployeeAgreementStatus", $"EmployeeId = '{looseEmployee}'"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE {table} SET TenantId = TenantId;")).ShouldBe(0, $"{table}: an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, $"DELETE FROM {table};")).ShouldBe(0, $"{table}: a delete from tenant B");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                owner, $"UPDATE {table} SET TenantId = '{TestDatabase.TenantB.Value}' WHERE {rows};"))).Number
                .ShouldBe(33504, $"{table}: the block predicate after update, a row moved to another tenant");
            (await CountAsync(owner, $"SELECT COUNT(*) FROM {table} WHERE {rows};")).ShouldBe(1, $"{table}: control, the row of A is still there");
        }

        // A version changes its status: B reaches none of A.
        (await AppendOnlyTests.ExecuteAsync(other, "UPDATE compl.TimeRecordingAgreementVersion SET Status = 'Retired';")).ShouldBe(0, "a version of A from B");
        (await AppendOnlyTests.ExecuteAsync(other, "UPDATE compl.PrivacyNoticeVersion SET Status = 'Retired';")).ShouldBe(0, "a notice of A from B");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, $"""
            INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES (NEWID(), '{TestDatabase.TenantB.Value}', NEWID(), N'Ajeno');
            """))).Number.ShouldBe(33504, "the block predicate: an agreement written for another tenant");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, $"""
            INSERT INTO compl.DpaAcceptance (Id, TenantId, DpaVersion, ContentSha256, AcceptedByUserId, SignatoryName, SignatoryRole, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES (NEWID(), '{TestDatabase.TenantB.Value}', '2027-01', CRYPT_GEN_RANDOM(32), '{Guid.Empty}', N'Ajeno', N'Ajeno', SYSUTCDATETIME(), '{Guid.Empty}', 'User');
            """))).Number.ShouldBe(33504, "the block predicate: a DPA accepted for another tenant");
    }

    private static readonly string[] Tables =
    [
        "compl.TimeRecordingAgreement", "compl.TimeRecordingAgreementVersion", "compl.AgreementAcceptance", "compl.EmployeeAgreementStatus",
        "compl.PrivacyNotice", "compl.PrivacyNoticeVersion", "compl.ConsentEvent", "compl.DpaAcceptance",
    ];

    private static string AcceptanceOf(AgreementRows rows, params Pair[] overrides) => Insert(
        "AgreementAcceptance",
        [
            ("Id", "NEWID()"), ("TenantId", TenantA), ("EmployeeId", $"'{rows.Employee}'"), ("AgreementVersionId", $"'{rows.Version}'"), ("Action", "'Accepted'"),
            ("Channel", "'Web'"), ("ContentSha256", "HASHBYTES('SHA2_256', N'Convenio v1')"), ("LedgerSeq", "3"), ("RecordedAtUtc", "SYSUTCDATETIME()"),
            ("ActorUserId", $"'{rows.User}'"), ("ActorKind", "'User'"),
        ],
        overrides);

    private static string VersionOf(Guid agreement, params Pair[] overrides) => Insert(
        "TimeRecordingAgreementVersion",
        [
            ("Id", "NEWID()"), ("TenantId", TenantA), ("AgreementId", $"'{agreement}'"), ("VersionNumber", "2"), ("Status", "'Superseded'"),
            ("ContentMarkdown", "N'## Medio electrónico {#medio-electronico}'"), ("ContentSha256", "HASHBYTES('SHA2_256', N'Convenio v2')"),
            ("SectionsChecklistJson", "N'[\"medio-electronico\"]'"), ("IsSubstantial", "1"), ("PublishedAtUtc", "SYSUTCDATETIME()"), ("PublishedByUserId", "NEWID()"),
        ],
        overrides);

    private static string NoticeVersionOf(Guid notice, params Pair[] overrides) => Insert(
        "PrivacyNoticeVersion",
        [
            ("Id", "NEWID()"), ("TenantId", TenantA), ("PrivacyNoticeId", $"'{notice}'"), ("Kind", "'Simplified'"), ("VersionNumber", "2"), ("Status", "'Superseded'"),
            ("ContentMarkdown", "N'Aviso de privacidad simplificado'"), ("ContentSha256", "HASHBYTES('SHA2_256', N'Aviso v2')"), ("SectionsChecklistJson", "N'[]'"),
            ("IsSubstantial", "0"), ("PublishedAtUtc", "SYSUTCDATETIME()"), ("PublishedByUserId", "NEWID()"),
        ],
        overrides);

    private static string StandingOf(AgreementRows rows, string status, string accepted, string pending) => Insert(
        "EmployeeAgreementStatus",
        [
            ("TenantId", TenantA), ("EmployeeId", "NEWID()"), ("EmployerId", $"'{rows.Employer}'"), ("Status", $"'{status}'"), ("AcceptedVersionId", accepted),
            ("PendingVersionId", pending), ("UpdatedAtUtc", "SYSUTCDATETIME()"),
        ],
        []);

    private static string ConsentOf(AgreementRows rows, params Pair[] overrides) => Insert(
        "ConsentEvent",
        [
            ("Id", "NEWID()"), ("TenantId", TenantA), ("EmployeeId", $"'{rows.Employee}'"), ("Purpose", "'Location'"), ("Action", "'Granted'"),
            ("ContentSha256", "HASHBYTES('SHA2_256', N'Ubicación informativa')"), ("LedgerSeq", "4"), ("RecordedAtUtc", "SYSUTCDATETIME()"),
            ("ActorUserId", $"'{rows.User}'"), ("ActorKind", "'User'"),
        ],
        overrides);

    private static string DpaOf(AgreementRows rows, params Pair[] overrides) => Insert(
        "DpaAcceptance",
        [
            ("Id", "NEWID()"), ("TenantId", TenantA), ("DpaVersion", "'2027-06'"), ("ContentSha256", "HASHBYTES('SHA2_256', N'DPA 2027-06')"),
            ("AcceptedByUserId", $"'{rows.User}'"), ("SignatoryName", "N'Persona firmante'"), ("SignatoryRole", "N'Dirección general'"),
            ("RecordedAtUtc", "SYSUTCDATETIME()"), ("ActorUserId", $"'{rows.User}'"), ("ActorKind", "'User'"),
        ],
        overrides);

    // An INSERT of one row into a table of compl: its defaults, with the overrides replacing or adding columns.
    private static string Insert(string table, Pair[] defaults, Pair[] overrides)
    {
        var values = defaults.ToDictionary(static pair => pair.Column, static pair => pair.Value, StringComparer.Ordinal);
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO compl.{table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
