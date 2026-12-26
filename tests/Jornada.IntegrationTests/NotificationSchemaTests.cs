using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Notifications;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Escalation;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The notifications of the schema <c>notif</c> as the migrator leaves them (06 ENT-Notification, ENT-NotificationDelivery; BLK-F1-021 part 21b): a
/// notification keeps an event of the catalog of part 21a with the key of its in-app text, its criticality and the subject it points to, a deep link inside
/// the app and its 90 days; a delivery is one per channel (push or e-mail), and its status says whether it was sent, failed or skipped and why. Both are
/// isolated by tenant (06 §4.1); the application reads, inserts and moves only the read mark and the status of a delivery, and the retention role has
/// no direct DML on them (class <c>Suppressible</c>; since BLK-F1-033 part 33g-1f-2b their suppression goes only by the signed boundary, which refuses it). The notice of an escalated missing punch (06 ENT-MissingPunchEscalationNotice; part 21g-1) is one per occurrence and
/// channel, its status says whether it waits, was delivered or was closed, and the application moves only its status. The state of its reconciliation
/// (06 ENT-MissingPunchReconciliation; part 21g-2) is one row per tenant whose checkpoints are only an instant and an occurrence, and whose cutoff the
/// application never moves.
/// </summary>
public sealed class NotificationSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Recipient = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");
    private static readonly Guid Subject = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");
    private static readonly DateTime CreatedAt = new(2027, 7, 15, 18, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_notification_keeps_an_event_of_the_catalog_with_its_key_criticality_and_subject_a_link_inside_the_app_and_its_90_days()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var definition in NotificationCatalog.All)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(
                Guid.CreateVersion7(),
                ("EventCode", $"'{definition.EventCode}'"),
                ("TitleKey", $"'{definition.TitleKey}'"),
                ("IsCritical", definition.IsCritical ? "1" : "0"),
                ("SubjectType", $"'{NotificationSubjects.Of(definition.Code)}'")))).ShouldBe(1, definition.EventCode);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(Guid.CreateVersion7(), ("DeliverAfterUtc", "'2027-07-16T14:00:00'"))))
            .ShouldBe(1, "held for the disconnection of its recipient (06: RN-150)");
        (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(Guid.CreateVersion7(), ("ReadAtUtc", "'2027-07-15T18:00:00'"))))
            .ShouldBe(1, "read in the instant it was created");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (NotificationOf(Guid.CreateVersion7(), ("EventCode", "'correctionProposed'")), "CK_Notification_EventCode", "case-sensitive"),
            (NotificationOf(Guid.CreateVersion7(), ("EventCode", "'CorrectionApproved'")), "CK_Notification_EventCode", "an event outside the catalog"),
            (NotificationOf(Guid.CreateVersion7(), ("TitleKey", "'CorrectionProposed.v2'")), "CK_Notification_TitleKey", "a version the catalog does not have"),
            (NotificationOf(Guid.CreateVersion7(), ("TitleKey", "'PunchReviewed.v1'")), "CK_Notification_TitleKey", "the key of another event"),
            (NotificationOf(Guid.CreateVersion7(), ("TitleKey", "''")), "CK_Notification_TitleKey", ""),
            (NotificationOf(Guid.CreateVersion7(), ("IsCritical", "1")), "CK_Notification_IsCritical", "the criticality is that of its event (D58)"),
            (NotificationOf(Guid.CreateVersion7(), ("SubjectType", "'Punch'")), "CK_Notification_Subject", "the subject of another event"),
            (NotificationOf(Guid.CreateVersion7(), ("SubjectType", "'punchCorrection'")), "CK_Notification_Subject", "case-sensitive"),
            (NotificationOf(Guid.CreateVersion7(), ("PayloadJson", "N'[]'")), "CK_Notification_PayloadJson", "an object"),
            (NotificationOf(Guid.CreateVersion7(), ("PayloadJson", "N'no'")), "CK_Notification_PayloadJson", ""),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", "'https://example.com/correcciones'")), "CK_Notification_DeepLink", "an absolute URL"),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", "'//example.com/correcciones'")), "CK_Notification_DeepLink", "a URL relative to the scheme"),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", @"'/\example.com'")), "CK_Notification_DeepLink", "a backslash, which a browser reads as a slash"),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", "'correcciones'")), "CK_Notification_DeepLink", "a path relative to the current one"),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", "'/correcciones/ 1'")), "CK_Notification_DeepLink", "a blank"),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", "'/correcciones' + CHAR(10)")), "CK_Notification_DeepLink", "a control character"),
            (NotificationOf(Guid.CreateVersion7(), ("DeepLink", "''")), "CK_Notification_DeepLink", ""),
            (NotificationOf(Guid.CreateVersion7(), ("DeliverAfterUtc", "'2027-07-15T17:59:59'")), "CK_Notification_DeliverAfterUtc", "before it was created"),
            (NotificationOf(Guid.CreateVersion7(), ("ReadAtUtc", "'2027-07-15T17:59:59'")), "CK_Notification_ReadAtUtc", "read before it was created"),
            (NotificationOf(Guid.CreateVersion7(), ("ExpiresAtUtc", "'2027-10-12T18:00:00'")), "CK_Notification_ExpiresAtUtc", "89 days"),
            (NotificationOf(Guid.CreateVersion7(), ("ExpiresAtUtc", "'2027-10-13T18:00:00.001'")), "CK_Notification_ExpiresAtUtc", "90 days and 1 ms"),
        ])
        {
            // SQL Server names the CHECK constraint that rejected the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(id))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NotificationOf(
            id, ("CreatedAtUtc", "'2027-07-15T18:30:00'"), ("DeliverAfterUtc", "'2027-07-15T18:30:00'"), ("ExpiresAtUtc", "'2027-10-13T18:30:00'"))))).Number
            .ShouldBe(2627, "one row per notification");

        // 06: IX (TenantId, RecipientUserId, CreatedAtUtc DESC) INCLUDE (ReadAtUtc), here the clustered index (which carries every column) with the id
        // for a stable order newest first (07 GET /me/notifications); the key with the tenant is what a delivery refers to.
        (await KeyColumnsAsync(connection, "notif.Notification", "CIX_Notification")).ShouldBe("CLUSTERED,1:TenantId,RecipientUserId,CreatedAtUtc DESC,Id DESC");
        (await KeyColumnsAsync(connection, "notif.Notification", "PK_Notification")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "notif.Notification", "UQ_Notification_TenantId_Id")).ShouldBe("NONCLUSTERED,1:TenantId,Id");
        (await KeyColumnsAsync(connection, "notif.NotificationDelivery", "PK_NotificationDelivery")).ShouldBe("CLUSTERED,1:TenantId,NotificationId,Channel");
    }

    [Fact]
    public async Task A_delivery_is_one_per_channel_of_a_notification_and_its_status_says_whether_it_was_sent_failed_or_skipped_and_why()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        async Task<Guid> NotifiedAsync()
        {
            var id = Guid.CreateVersion7();
            (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(id))).ShouldBe(1, "control");
            return id;
        }

        foreach (var (channel, overrides, reason) in (IEnumerable<(string, (string, string)[], string)>)[
            ("Push", [], "waiting for its first attempt"),
            ("Email", [], "waiting for its first attempt"),
            ("Push", [("Attempts", "1"), ("LastErrorCode", "'Unavailable'")], "waiting for its retry, with the error of its last attempt"),
            ("Push", Sent, "sent"),
            ("Email", Sent, "sent"),
            ("Push", [("Status", "'Failed'"), ("Attempts", "3"), ("LastErrorCode", "'Unavailable'")], "failed after its 3 attempts (part 21a)"),
            ("Push", [("Status", "'Skipped'"), ("Attempts", "2"), ("LastErrorCode", "'NoPushToken'")], "left without tokens before its second attempt (part 21b)"),
        ])
        {
            (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(await NotifiedAsync(), channel, overrides))).ShouldBe(1, $"{channel}: {reason}");
        }

        foreach (var (channel, reasons) in NotificationsVocabulary.SkipReasons)
        {
            foreach (var skip in reasons)
            {
                (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(await NotifiedAsync(), channel.ToString(), ("Status", "'Skipped'"), ("LastErrorCode", $"'{skip}'"))))
                    .ShouldBe(1, $"{channel} skipped: {skip}");
            }
        }

        var notification = await NotifiedAsync();
        (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(notification, "Push"))).ShouldBe(1, "control: the push of a notification");
        (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(notification, "Email"))).ShouldBe(1, "and its e-mail");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(notification, "Push", Sent)))).Number
            .ShouldBe(2627, "PK_NotificationDelivery: one delivery per channel of a notification");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (DeliveryOf(await NotifiedAsync(), "InApp"), "CK_NotificationDelivery_Channel", "the in-app notification is the row itself, not a delivery"),
            (DeliveryOf(await NotifiedAsync(), "Sms"), "CK_NotificationDelivery_Channel", "no SMS in the MVP (part 21a)"),
            (DeliveryOf(await NotifiedAsync(), "push"), "CK_NotificationDelivery_Channel", "case-sensitive"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'Done'")), "CK_NotificationDelivery_Status", ""),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'sent'"), ("Attempts", "1")), "CK_NotificationDelivery_Status", "case-sensitive"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Attempts", "-1")), "CK_NotificationDelivery_Attempts", ""),
            (DeliveryOf(await NotifiedAsync(), "Push", [.. Sent, ("SentAtUtc", "NULL")]), "CK_NotificationDelivery_Sent", "sent without its instant"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("SentAtUtc", "'2027-07-15T18:00:01'")), "CK_NotificationDelivery_Sent", "an instant of sending while it waits"),
            (DeliveryOf(await NotifiedAsync(), "Push", [.. Sent, ("Attempts", "0"), ("ProviderMessageId", "NULL")]), "CK_NotificationDelivery_Attempted",
                "sent without an attempt"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'Failed'"), ("LastErrorCode", "'Unavailable'")), "CK_NotificationDelivery_Attempted",
                "failed without an attempt"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'Skipped'")), "CK_NotificationDelivery_Skipped", "skipped without saying why"),
            (DeliveryOf(await NotifiedAsync(), "Email", ("Status", "'Skipped'"), ("LastErrorCode", "'NoPushToken'")), "CK_NotificationDelivery_Skipped",
                "the reason of the other channel"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'Skipped'"), ("LastErrorCode", "'NoEmailAddress'")), "CK_NotificationDelivery_Skipped",
                "the reason of the other channel"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'Skipped'"), ("LastErrorCode", "'Unavailable'")), "CK_NotificationDelivery_Skipped",
                "an error is not a reason to skip"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Status", "'Failed'"), ("Attempts", "1"), ("LastErrorCode", "'ChannelDisabled'")),
                "CK_NotificationDelivery_Skipped", "a reason to skip on a delivery that was attempted"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Attempts", "1"), ("LastErrorCode", "'Not registered'")), "CK_NotificationDelivery_LastErrorCode",
                "a code, never the text of the provider, which could carry personal data"),
            (DeliveryOf(await NotifiedAsync(), "Push", ("Attempts", "1"), ("LastErrorCode", "''")), "CK_NotificationDelivery_LastErrorCode", ""),
            (DeliveryOf(await NotifiedAsync(), "Push", ("ProviderMessageId", "'abc-123'")), "CK_NotificationDelivery_ProviderMessageId",
                "an id of the provider without an attempt"),
            (DeliveryOf(await NotifiedAsync(), "Push", [.. Sent, ("ProviderMessageId", "''")]), "CK_NotificationDelivery_ProviderMessageId", ""),
            (DeliveryOf(await NotifiedAsync(), "Push", [.. Sent, ("ProviderMessageId", "'abc 123'")]), "CK_NotificationDelivery_ProviderMessageId", "a blank"),
        ])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(Guid.CreateVersion7(), "Push")));
        orphan.Number.ShouldBe(547, "a delivery of no notification");
        orphan.Message.ShouldContain("\"FK_NotificationDelivery_Notification\"", Case.Sensitive);
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_notifications_and_deliveries_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        var notification = Guid.CreateVersion7();
        var alone = Guid.CreateVersion7();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(notification))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(notification, "Push"))).ShouldBe(1, "control");
            (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(alone))).ShouldBe(1, "control: a notification without deliveries");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, NotificationOf(Guid.CreateVersion7(), ("TenantId", Literal(TestDatabase.TenantB)))))).Number
                .ShouldBe(33504, "A does not write a notification of B");

            // Without deliveries, so that no foreign key can refuse the move before the block predicate does.
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, $"UPDATE notif.Notification SET TenantId = {Literal(TestDatabase.TenantB)} WHERE Id = '{alone}';"))).Number
                .ShouldBe(33504, "A does not move its notification to B");
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await ScalarAsync(other, "SELECT COUNT(*) FROM notif.Notification;")).ShouldBe(0, "the filter predicate of TenantIsolation");
            (await ScalarAsync(other, "SELECT COUNT(*) FROM notif.NotificationDelivery;")).ShouldBe(0, "the filter predicate of TenantIsolation");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, NotificationOf(Guid.CreateVersion7())))).Number
                .ShouldBe(33504, "the block predicate: a notification of tenant A written from tenant B");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, DeliveryOf(notification, "Email")))).Number
                .ShouldBe(33504, "the block predicate: a delivery of tenant A written from tenant B");

            // A foreign key is checked without row-level security: a delivery of tenant B cannot hang from the notification of tenant A, because the key
            // includes the tenant.
            var crossed = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                other, DeliveryOf(notification, "Email", ("TenantId", Literal(TestDatabase.TenantB)))));
            crossed.Number.ShouldBe(547, "a delivery of tenant B on the notification of tenant A");
            crossed.Message.ShouldContain("\"FK_NotificationDelivery_Notification\"", Case.Sensitive);

            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE notif.Notification SET ReadAtUtc = '2027-07-16T09:00:00';")).ShouldBe(0, "an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE notif.NotificationDelivery SET Status = 'Skipped', LastErrorCode = 'ChannelDisabled';"))
                .ShouldBe(0, "an update from tenant B");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM notif.NotificationDelivery;")).ShouldBe(0, "a delete from tenant B");
        }

        await using (var none = await database.OpenAsync())
        {
            (await ScalarAsync(none, "SELECT COUNT(*) FROM notif.Notification;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
            (await ScalarAsync(none, "SELECT COUNT(*) FROM notif.NotificationDelivery;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await ScalarAsync(owner, $"""
            SELECT COUNT(*) FROM notif.Notification n JOIN notif.NotificationDelivery d ON d.TenantId = n.TenantId AND d.NotificationId = n.Id
            WHERE n.Id = '{notification}' AND n.ReadAtUtc IS NULL AND d.Status = 'Pending';
            """)).ShouldBe(1, "control, the notification of A and its delivery are still there unchanged");
    }

    [Fact]
    public async Task SEC_005_of_a_notification_only_its_read_mark_and_the_status_of_its_deliveries_change_and_the_retention_role_has_no_direct_dml_on_them()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var notifications = new List<Guid>();
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var notification = Guid.CreateVersion7();
            notifications.Add(notification);
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, NotificationOf(notification))).ShouldBe(1, $"control: {role} notifies");
                (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(notification, "Push"))).ShouldBe(1, $"control: {role} plans its push");
                (await AppendOnlyTests.ExecuteAsync(connection, DeliveryOf(notification, "Email"))).ShouldBe(1, $"control: {role} plans its e-mail");

                // The life of a delivery (part 21a): an attempt that fails and waits for its retry, then sent; the e-mail skipped because it was switched off;
                // and the read mark of the recipient (07 POST /me/notifications/{id}/read).
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE notif.NotificationDelivery SET Attempts = 1, LastErrorCode = 'Unavailable'
                    WHERE NotificationId = '{notification}' AND Channel = 'Push';
                    """)).ShouldBe(1, $"control: {role} records a failed attempt");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE notif.NotificationDelivery SET Status = 'Sent', Attempts = 2, ProviderMessageId = 'abc-123', LastErrorCode = NULL,
                        SentAtUtc = '2027-07-15T18:00:30'
                    WHERE NotificationId = '{notification}' AND Channel = 'Push';
                    """)).ShouldBe(1, $"control: {role} sends it");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE notif.NotificationDelivery SET Status = 'Skipped', LastErrorCode = 'ChannelDisabled'
                    WHERE NotificationId = '{notification}' AND Channel = 'Email';
                    """)).ShouldBe(1, $"control: {role} skips the e-mail");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE notif.Notification SET ReadAtUtc = '2027-07-16T09:00:00', UpdatedAtUtc = '2027-07-16T09:00:00', UpdatedByUserId = '{Recipient}'
                    WHERE Id = '{notification}';
                    """)).ShouldBe(1, $"control: {role} marks it read");

                foreach (var column in new[]
                {
                    "Id", "TenantId", "RecipientUserId", "EventCode", "IsCritical", "TitleKey", "PayloadJson", "DeepLink", "SubjectType", "SubjectId",
                    "DeliverAfterUtc", "ExpiresAtUtc", "CreatedAtUtc", "CreatedByUserId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE notif.Notification SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: what a notification says is not a column the application may update: {column}");
                }

                foreach (var column in new[] { "TenantId", "NotificationId", "Channel" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE notif.NotificationDelivery SET {column} = {column};")))
                        .Number.ShouldBe(230, $"{role}: the key of a delivery is not a column the application may update: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM notif.NotificationDelivery;"))).Number
                    .ShouldBe(229, $"{role} does not delete a delivery, and the retention role has no direct DML either");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM notif.Notification;"))).Number
                    .ShouldBe(229, $"{role} does not delete a notification, and the retention role has no direct DML either");
            }
        }

        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM notif.NotificationDelivery
            WHERE (Channel = 'Push' AND Status = 'Sent' AND Attempts = 2) OR (Channel = 'Email' AND Status = 'Skipped' AND LastErrorCode = 'ChannelDisabled');
            """)).ShouldBe(4, "control: what both roles wrote");

        // BLK-F1-033 part 33g-1f-2b (open question 120, #527): the transitional grant that the deletion past the 90 days would have used is retired; the
        // suppression goes only by the signed boundary retention.usp_SuppressNotifications, which refuses it (D28; BLK-F2-001). The retention role gets 229
        // on reading, updating and deleting both tables, with or without the Retention mode; the foreign key that orders the deletion is still there.
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        foreach (var purge in new[] { false, true })
        {
            if (purge)
            {
                await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
            }

            await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
            {
                foreach (var statement in new[]
                {
                    "SELECT COUNT(*) FROM notif.Notification;", "UPDATE notif.Notification SET ReadAtUtc = ReadAtUtc;", "DELETE FROM notif.Notification;",
                    "SELECT COUNT(*) FROM notif.NotificationDelivery;", "UPDATE notif.NotificationDelivery SET Attempts = Attempts;", "DELETE FROM notif.NotificationDelivery;",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, $"{statement} (purge mode {purge})");
                }
            }
        }

        var first = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM notif.Notification WHERE Id = '{notifications[0]}';"));
        first.Number.ShouldBe(547, "control, as the owner: a notification with its deliveries");
        first.Message.ShouldContain("\"FK_NotificationDelivery_Notification\"", Case.Sensitive);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM notif.NotificationDelivery;")).ShouldBe(4, "nothing was deleted");
    }

    [Fact]
    public async Task The_notice_of_an_escalated_missing_punch_is_one_per_occurrence_and_channel_and_its_status_says_whether_it_waits_was_delivered_or_closed()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var (overrides, reason) in (IEnumerable<((string, string)[], string)>)[
            ([], "created, before its first attempt"),
            ([("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'")], "waiting after an attempt that did not decide"),
            ([("Status", "'Unroutable'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'")], "without an authorized recipient"),
            (Delivered, "delivered"),
            ([("Status", "'Closed'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'"), ("ClosedReason", "'Resolved'")],
                "closed because the occurrence was no longer open"),
            ([("MissingType", "'BreakStart'"), ("RecipientCategory", "'Hr'")], "another type and the category HR"),
        ])
        {
            (await AppendOnlyTests.ExecuteAsync(connection, NoticeOf(Guid.CreateVersion7(), overrides))).ShouldBe(1, reason);
        }

        var occurrence = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, NoticeOf(occurrence))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NoticeOf(occurrence, Delivered)))).Number
            .ShouldBe(2627, "PK_MissingPunchEscalationNotice: one notice per occurrence and channel, whatever its status");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NoticeOf(occurrence, ("MissingPunchId", $"'{Guid.CreateVersion7()}'"))))).Number
            .ShouldBe(2627, "another row of the same occurrence (06: the row of the missing punch may move)");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (NoticeOf(Guid.CreateVersion7(), ("Channel", "'Email'")), "CK_MissingPunchEscalationNotice_Channel", "only the web in part 21g-1"),
            (NoticeOf(Guid.CreateVersion7(), ("Channel", "'web'")), "CK_MissingPunchEscalationNotice_Channel", "case-sensitive"),
            (NoticeOf(Guid.CreateVersion7(), ("Status", "'Sent'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'")),
                "CK_MissingPunchEscalationNotice_Status", ""),
            (NoticeOf(Guid.CreateVersion7(), ("Status", "'pending'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'")),
                "CK_MissingPunchEscalationNotice_Status", "case-sensitive"),
            (NoticeOf(Guid.CreateVersion7(), ("Attempts", "-1")), "CK_MissingPunchEscalationNotice_Attempts", ""),
            (NoticeOf(Guid.CreateVersion7(), ("Status", "'Unroutable'")), "CK_MissingPunchEscalationNotice_Attempts", "unroutable without an attempt"),
            (NoticeOf(Guid.CreateVersion7(), [.. Delivered, ("LastAttemptAtUtc", "NULL")]), "CK_MissingPunchEscalationNotice_Attempts",
                "delivered without the instant of its attempt"),
            (NoticeOf(Guid.CreateVersion7(), [.. Delivered, ("DeliveredAtUtc", "NULL")]), "CK_MissingPunchEscalationNotice_Delivered", "delivered without its instant"),
            (NoticeOf(Guid.CreateVersion7(), ("DeliveredAtUtc", "'2027-07-15T18:00:00'")), "CK_MissingPunchEscalationNotice_Delivered",
                "an instant of delivery while it waits"),
            (NoticeOf(Guid.CreateVersion7(), ("Status", "'Closed'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'")),
                "CK_MissingPunchEscalationNotice_Closed", "closed without saying why"),
            (NoticeOf(Guid.CreateVersion7(), ("Status", "'Closed'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'"), ("ClosedReason", "'Expired'")),
                "CK_MissingPunchEscalationNotice_Closed", "a reason outside the vocabulary"),
            (NoticeOf(Guid.CreateVersion7(), [.. Delivered, ("ClosedReason", "'Resolved'")]), "CK_MissingPunchEscalationNotice_Closed",
                "a reason to close on a notice that is not closed"),
            (NoticeOf(Guid.CreateVersion7(), ("MissingType", "'Break'")), "CK_MissingPunchEscalationNotice_MissingType", ""),
            (NoticeOf(Guid.CreateVersion7(), ("RecipientCategory", "'HR'")), "CK_MissingPunchEscalationNotice_RecipientCategory", "case-sensitive"),
            (NoticeOf(Guid.CreateVersion7(), ("RecipientCategory", "'Admin'")), "CK_MissingPunchEscalationNotice_RecipientCategory", "never the administrator"),
        ])
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        // 06: PK (TenantId, OccurrenceId, Channel); the filtered index of the notices the reconciliation of part 21g-2 retries.
        (await KeyColumnsAsync(connection, "notif.MissingPunchEscalationNotice", "PK_MissingPunchEscalationNotice"))
            .ShouldBe("CLUSTERED,1:TenantId,OccurrenceId,Channel");
        (await KeyColumnsAsync(connection, "notif.MissingPunchEscalationNotice", "IX_MissingPunchEscalationNotice_Retry"))
            .ShouldBe("NONCLUSTERED,0:TenantId,Status,LastAttemptAtUtc");
        await using var filter = connection.CreateCommand();
        filter.CommandText = """
            SELECT filter_definition FROM sys.indexes
            WHERE object_id = OBJECT_ID('notif.MissingPunchEscalationNotice') AND name = 'IX_MissingPunchEscalationNotice_Retry';
            """;
        ((string)(await filter.ExecuteScalarAsync(Token))!).ShouldBe("([Status] IN ('Pending', 'Unroutable'))");
    }

    [Fact]
    public async Task Of_the_notice_of_an_escalated_missing_punch_only_its_status_changes_and_the_retention_role_has_no_direct_dml_on_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var occurrence = Guid.CreateVersion7();
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, NoticeOf(occurrence))).ShouldBe(1, $"control: {role} creates the notice");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE notif.MissingPunchEscalationNotice SET Status = 'Unroutable', Attempts = 1, LastAttemptAtUtc = '2027-07-15T18:00:00',
                        UpdatedAtUtc = '2027-07-15T18:00:00'
                    WHERE OccurrenceId = '{occurrence}';
                    """)).ShouldBe(1, $"control: {role} finds no recipient");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE notif.MissingPunchEscalationNotice SET Status = 'Delivered', Attempts = 2, LastAttemptAtUtc = '2027-07-15T19:00:00',
                        DeliveredAtUtc = '2027-07-15T19:00:00', UpdatedAtUtc = '2027-07-15T19:00:00', UpdatedByUserId = '{Recipient}'
                    WHERE OccurrenceId = '{occurrence}';
                    """)).ShouldBe(1, $"control: {role} delivers it on the retry");

                foreach (var column in new[]
                {
                    "TenantId", "OccurrenceId", "Channel", "MissingPunchId", "EmployeeId", "WorkdayDate", "MissingType", "RecipientCategory", "CreatedAtUtc",
                    "CreatedByUserId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                        connection, $"UPDATE notif.MissingPunchEscalationNotice SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: what the notice is about is not a column the application may update: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM notif.MissingPunchEscalationNotice;"))).Number
                    .ShouldBe(229, $"{role} does not delete it, and the retention role has no direct DML either");
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM notif.MissingPunchEscalationNotice WHERE Status = 'Delivered' AND Attempts = 2;"))
            .ShouldBe(2, "control: what both roles wrote");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            // Nothing deletes a notice (its suppression does not apply and R-LAB dissociates it touching nothing), so the transitional grant left it in part
            // 33g-1f-2a (PA-107): a deletion would go through a signed procedure of retention.
            foreach (var statement in new[] { "SELECT TOP (1) OccurrenceId FROM notif.MissingPunchEscalationNotice;", "UPDATE notif.MissingPunchEscalationNotice SET Attempts = 0;", "DELETE FROM notif.MissingPunchEscalationNotice;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM notif.MissingPunchEscalationNotice;")).ShouldBe(2, "nothing deleted");
    }

    [Fact]
    public async Task The_state_of_the_reconciliation_is_one_row_per_tenant_whose_checkpoints_are_only_an_instant_and_an_occurrence()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        const string Checkpoint = """'{"escalatedAt":"2027-07-15T17:59:59.123Z","occurrenceId":"0199c000-0000-7000-8000-0000000000e3"}'""";
        var occurrence = Guid.Parse("0199c000-0000-7000-8000-0000000000e3");
        var written = ReconciliationCheckpoint.Write(new EscalatedOccurrenceCursor(Instant.FromUtc(2027, 7, 15, 17, 59, 59) + Duration.FromMilliseconds(123), occurrence));
        $"'{written}'".ShouldBe(Checkpoint, "the form of the control is the one ReconciliationCheckpoint writes");
        (await AppendOnlyTests.ExecuteAsync(connection, ReconciliationOf(
                ("InitialCheckpointJson", $"'{ReconciliationCheckpoint.Write(new EscalatedOccurrenceCursor(Instant.FromUtc(2027, 7, 15, 17, 59, 59), occurrence))}'"),
                ("PeriodicCheckpointJson", Checkpoint), ("BackupCheckpointJson", Checkpoint), ("Attempts", "2"), ("LastErrorCode", "'SqlException'"))))
            .ShouldBe(1, "control: the three checkpoints as ReconciliationCheckpoint writes them (an instant with and without fraction), after two runs that failed");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ReconciliationOf()))).Number
            .ShouldBe(2627, "PK_MissingPunchReconciliation: one row per tenant");

        foreach (var (statement, constraint, reason) in (IEnumerable<(string, string, string)>)[
            (ReconciliationOf(("InitialCheckpointJson", "'[]'")), "CK_MissingPunchReconciliation_InitialCheckpointJson", "an array, not an object"),
            (ReconciliationOf(("InitialCheckpointJson", "'{\"escalatedAt\":\"2027-07-15T17:59:59Z\"}'")), "CK_MissingPunchReconciliation_InitialCheckpointJson",
                "without the occurrence"),
            (ReconciliationOf(("PeriodicCheckpointJson", "'{\"escalatedAt\":\"yesterday\",\"occurrenceId\":\"0199c000-0000-7000-8000-0000000000e3\"}'")),
                "CK_MissingPunchReconciliation_PeriodicCheckpointJson", "not an instant"),
            (ReconciliationOf(("PeriodicCheckpointJson", "'{\"escalatedAt\":\"2027-07-15T17:59:59Z\",\"occurrenceId\":\"Ana\"}'")),
                "CK_MissingPunchReconciliation_PeriodicCheckpointJson", "not an id"),
            (ReconciliationOf(("BackupCheckpointJson", $"'{{\"escalatedAt\":\"2027-07-15T17:59:59Z\",\"occurrenceId\":\"0199c000-0000-7000-8000-0000000000e3\",\"name\":\"{new string('x', 40)}\"}}'")),
                "CK_MissingPunchReconciliation_BackupCheckpointJson", "longer than 128 characters"),
            (ReconciliationOf(("BackupCheckpointJson", "'{\"escalatedAt\":\"2027-07-15T17:59:59Z\",\"occurrenceId\":\"0199c000-0000-7000-8000-0000000000e3\",\"n\":\"Ana\"}'")),
                "CK_MissingPunchReconciliation_BackupCheckpointJson", "a third key, short"),
            (ReconciliationOf(("InitialCheckpointJson", "'{\"occurrenceId\":\"0199c000-0000-7000-8000-0000000000e3\",\"escalatedAt\":\"2027-07-15T17:59:59Z\"}'")),
                "CK_MissingPunchReconciliation_InitialCheckpointJson", "the two keys in another order"),
            (ReconciliationOf(("PeriodicCheckpointJson", "'{\"escalatedAt\": \"2027-07-15T17:59:59Z\", \"occurrenceId\": \"0199c000-0000-7000-8000-0000000000e3\"}'")),
                "CK_MissingPunchReconciliation_PeriodicCheckpointJson", "spaces between the keys and the values"),
            (ReconciliationOf(("PeriodicCheckpointJson", "'{\"escalatedAt\":\"2027-07-15T17:59:59Z\",\"occurrenceId\":\"0199c000-0000-7000-8000-0000000000e3\"} '")),
                "CK_MissingPunchReconciliation_PeriodicCheckpointJson", "a space after the object"),
            (ReconciliationOf(("BackupCheckpointJson", "'not json'")), "CK_MissingPunchReconciliation_BackupCheckpointJson", ""),
            (ReconciliationOf(("InitialCheckpointJson", Checkpoint), ("InitialCompletedAtUtc", "'2027-07-15T18:00:00'")),
                "CK_MissingPunchReconciliation_InitialCompleted", "a completed initial part keeps no checkpoint"),
            (ReconciliationOf(("Attempts", "-1"), ("LastErrorCode", "'SqlException'")), "CK_MissingPunchReconciliation_Attempts", ""),
            (ReconciliationOf(("Attempts", "1")), "CK_MissingPunchReconciliation_Attempts", "a failed run without its code"),
            (ReconciliationOf(("LastErrorCode", "'SqlException'")), "CK_MissingPunchReconciliation_Attempts", "a code after a run that succeeded"),
            (ReconciliationOf(("Attempts", "1"), ("LastErrorCode", "'Timeout expired on server sql-1'")), "CK_MissingPunchReconciliation_LastErrorCode",
                "a message, not a code"),
            (ReconciliationOf(("Attempts", "1"), ("LastErrorCode", "''")), "CK_MissingPunchReconciliation_LastErrorCode", "empty"),
        ])
        {
            await using var other = await database.OpenAsync(TestDatabase.TenantB);
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement.Replace("@tenant", Literal(TestDatabase.TenantB))));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        // 06: PK TenantId; json as nvarchar(max); the code a varchar(64).
        (await KeyColumnsAsync(connection, "notif.MissingPunchReconciliation", "PK_MissingPunchReconciliation")).ShouldBe("CLUSTERED,1:TenantId");
        await using var columns = connection.CreateCommand();
        columns.CommandText = """
            SELECT STRING_AGG(c.name COLLATE DATABASE_DEFAULT + ':' + t.name COLLATE DATABASE_DEFAULT + '('
                    + CAST(CASE WHEN t.name = 'datetime2' THEN c.scale ELSE c.max_length END AS varchar(8)) + ')' + CASE WHEN c.is_nullable = 1 THEN '?' ELSE '' END, ',')
                WITHIN GROUP (ORDER BY c.column_id)
            FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
            WHERE c.object_id = OBJECT_ID('notif.MissingPunchReconciliation') AND c.name IN ('CutoffUtc', 'InitialCheckpointJson', 'Attempts', 'LastErrorCode');
            """;
        ((string)(await columns.ExecuteScalarAsync(Token))!).ShouldBe("CutoffUtc:datetime2(3),InitialCheckpointJson:nvarchar(-1)?,Attempts:smallint(2),LastErrorCode:varchar(64)?");
    }

    [Fact]
    [Trait("SEC", "SEC-002")]
    public async Task Of_the_state_of_the_reconciliation_the_application_never_moves_the_cutoff_another_tenant_sees_nothing_and_the_retention_role_has_no_direct_dml_on_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withNotifications: true);

        // Both roles of the application, each in a tenant of its own: the row is the tenant's, one per tenant.
        foreach (var (user, role, tenant) in new[]
        {
            ("test_worker", "jornada_worker_role", TestDatabase.TenantA), ("test_api", "jornada_app_role", TestDatabase.TenantB),
        })
        {
            await using var session = await database.OpenAsync(tenant);
            await DatabasePermissionsTests.CreateUserInRoleAsync(session, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(session, user))
            {
                (await AppendOnlyTests.ExecuteAsync(session, ReconciliationOf().Replace("@tenant", Literal(tenant), StringComparison.Ordinal)))
                    .ShouldBe(1, $"control: {role} starts the reconciliation of the tenant");
                (await AppendOnlyTests.ExecuteAsync(session, """
                    UPDATE notif.MissingPunchReconciliation SET InitialCheckpointJson = NULL, InitialCompletedAtUtc = '2027-07-15T18:05:00',
                        PeriodicCheckpointJson = '{"escalatedAt":"2027-07-15T17:45:00Z","occurrenceId":"0199c000-0000-7000-8000-0000000000e3"}',
                        BackupCheckpointJson = NULL, BackupPassCompletedAtUtc = '2027-07-15T18:06:00', LastRunAtUtc = '2027-07-15T18:06:00', Attempts = 1,
                        LastErrorCode = 'SqlException', UpdatedAtUtc = '2027-07-15T18:06:00', UpdatedByUserId = NULL;
                    """)).ShouldBe(1, $"control: {role} moves its parts and records its runs");

                foreach (var column in new[] { "TenantId", "CutoffUtc", "CreatedAtUtc", "CreatedByUserId" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                        session, $"UPDATE notif.MissingPunchReconciliation SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: the cutoff does not change once it is persisted (RN-025), nor what the row is: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(session, "DELETE FROM notif.MissingPunchReconciliation;"))).Number
                    .ShouldBe(229, $"{role} does not delete it, and the retention role has no direct DML either");
            }
        }

        await using (var other = await database.OpenAsync(TenantId.From(Guid.CreateVersion7())))
        {
            (await ScalarAsync(other, "SELECT COUNT(*) FROM notif.MissingPunchReconciliation;")).ShouldBe(0, "the filter predicate of TenantIsolation");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE notif.MissingPunchReconciliation SET Attempts = 0, LastErrorCode = NULL;"))
                .ShouldBe(0, "an update from another tenant");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, ReconciliationOf(("TenantId", $"'{Guid.CreateVersion7()}'"))))).Number
                .ShouldBe(33504, "the block predicate: the row of a tenant written from another one");
        }

        await using (var none = await database.OpenAsync())
        {
            (await ScalarAsync(none, "SELECT COUNT(*) FROM notif.MissingPunchReconciliation;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM notif.MissingPunchReconciliation WHERE CutoffUtc = '2027-07-15T18:00:00' AND Attempts = 1;"))
            .ShouldBe(1, "control: the cutoff it was created with");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            // The purge of the tenant (retention.usp_PurgeTenant, PA-021-33) does not exist yet and nothing else deletes the row, so the transitional grant left
            // it in part 33g-1f-2a (PA-107): that purge is to be a signed procedure of retention.
            foreach (var statement in new[] { "SELECT TOP (1) CutoffUtc FROM notif.MissingPunchReconciliation;", "UPDATE notif.MissingPunchReconciliation SET Attempts = 0;", "DELETE FROM notif.MissingPunchReconciliation;" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM notif.MissingPunchReconciliation;")).ShouldBe(1, "nothing deleted");
    }

    [Fact]
    public async Task EF_Core_writes_a_notification_with_its_deliveries_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withNotifications: true, configure: static services => services.AddTenantDbContext<NotificationsDbContext>(NotificationsModule.Schema));
        var definition = NotificationCatalog.CorrectionProposed;
        var notification = new Notification
        {
            Id = Guid.CreateVersion7(),
            RecipientUserId = UserId.From(Recipient),
            EventCode = definition.EventCode,
            IsCritical = definition.IsCritical,
            TitleKey = definition.TitleKey,
            PayloadJson = """{"fecha_jornada":"2027-07-14"}""",
            DeepLink = $"/correcciones/{Subject}",
            SubjectType = NotificationSubjects.Of(definition.Code).ToString(),
            SubjectId = Subject,
            DeliverAfterUtc = CreatedAt,
            ExpiresAtUtc = CreatedAt.AddDays(NotificationsVocabulary.LifetimeDays),
            CreatedAtUtc = CreatedAt,
        };

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            context.Notifications.Add(notification);
            context.Deliveries.AddRange(
                new NotificationDelivery { NotificationId = notification.Id, Channel = nameof(NotificationChannel.Push), Status = nameof(DeliveryStatus.Pending) },
                new NotificationDelivery
                {
                    NotificationId = notification.Id,
                    Channel = nameof(NotificationChannel.Email),
                    Status = nameof(DeliveryStatus.Skipped),
                    LastErrorCode = nameof(SkipReason.NoEmailAddress),
                });
            await context.SaveChangesAsync(Token);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var stored = await context.Notifications.AsNoTracking().SingleAsync(Token);
            (stored.TenantId, stored.RecipientUserId, stored.TitleKey, stored.SubjectType, stored.ExpiresAtUtc)
                .ShouldBe((TestDatabase.TenantA, UserId.From(Recipient), "CorrectionProposed.v1", "PunchCorrection", new DateTime(2027, 10, 13, 18, 0, 0)));
            (await context.Deliveries.AsNoTracking().OrderBy(static delivery => delivery.Channel).Select(static delivery => delivery.Channel + ":" + delivery.Status)
                .ToListAsync(Token)).ShouldBe(["Email:Skipped", "Push:Pending"], "the tenant of the scope, stamped on both rows");
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            (await context.Notifications.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.Deliveries.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
        }
    }

    /// <summary>The columns of a delivery sent on its first attempt, 30 s after its notification.</summary>
    private static readonly (string Column, string Value)[] Sent =
        [("Status", "'Sent'"), ("Attempts", "1"), ("ProviderMessageId", "'abc-123'"), ("SentAtUtc", "'2027-07-15T18:00:30'")];

    // A correction proposed to a worker of tenant A (@tenant, which AppendOnlyTests.ExecuteAsync binds), created on July 15, 2027 at 18:00 UTC, with its 90
    // days. Each override replaces the value of a column.
    private static string NotificationOf(Guid id, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{id}'",
            ["TenantId"] = "@tenant",
            ["RecipientUserId"] = $"'{Recipient}'",
            ["EventCode"] = "'CorrectionProposed'",
            ["IsCritical"] = "0",
            ["TitleKey"] = "'CorrectionProposed.v1'",
            ["PayloadJson"] = "N'{\"fecha_jornada\":\"2027-07-14\"}'",
            ["DeepLink"] = $"'/correcciones/{Subject}'",
            ["SubjectType"] = "'PunchCorrection'",
            ["SubjectId"] = $"'{Subject}'",
            ["DeliverAfterUtc"] = "'2027-07-15T18:00:00'",
            ["ReadAtUtc"] = "NULL",
            ["ExpiresAtUtc"] = "'2027-10-13T18:00:00'",
            ["CreatedAtUtc"] = "'2027-07-15T18:00:00'",
            ["CreatedByUserId"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO notif.Notification ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    // A delivery of the notification on the channel, waiting for its first attempt.
    private static string DeliveryOf(Guid notification, string channel, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["NotificationId"] = $"'{notification}'",
            ["Channel"] = $"'{channel}'",
            ["Status"] = "'Pending'",
            ["Attempts"] = "0",
            ["ProviderMessageId"] = "NULL",
            ["LastErrorCode"] = "NULL",
            ["SentAtUtc"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO notif.NotificationDelivery ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    /// <summary>The columns of a notice delivered on its first attempt.</summary>
    private static readonly (string Column, string Value)[] Delivered =
        [("Status", "'Delivered'"), ("Attempts", "1"), ("LastAttemptAtUtc", "'2027-07-15T18:00:00'"), ("DeliveredAtUtc", "'2027-07-15T18:00:00'")];

    // The notice on the web of an occurrence of a missing exit of tenant A (@tenant), escalated to the manager, before its first attempt.
    private static string NoticeOf(Guid occurrence, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["OccurrenceId"] = $"'{occurrence}'",
            ["Channel"] = "'Web'",
            ["MissingPunchId"] = $"'{Subject}'",
            ["EmployeeId"] = $"'{Recipient}'",
            ["WorkdayDate"] = "'2027-07-14'",
            ["MissingType"] = "'ClockOut'",
            ["RecipientCategory"] = "'Manager'",
            ["Status"] = "'Pending'",
            ["Attempts"] = "0",
            ["LastAttemptAtUtc"] = "NULL",
            ["DeliveredAtUtc"] = "NULL",
            ["ClosedReason"] = "NULL",
            ["CreatedAtUtc"] = "'2027-07-15T18:00:00'",
            ["CreatedByUserId"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO notif.MissingPunchEscalationNotice ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    // The state of the reconciliation of tenant A (@tenant), started at its cutoff and before any page.
    private static string ReconciliationOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TenantId"] = "@tenant",
            ["CutoffUtc"] = "'2027-07-15T18:00:00'",
            ["InitialCheckpointJson"] = "NULL",
            ["InitialCompletedAtUtc"] = "NULL",
            ["PeriodicCheckpointJson"] = "NULL",
            ["BackupCheckpointJson"] = "NULL",
            ["BackupPassCompletedAtUtc"] = "NULL",
            ["LastRunAtUtc"] = "NULL",
            ["Attempts"] = "0",
            ["LastErrorCode"] = "NULL",
            ["CreatedAtUtc"] = "'2027-07-15T18:00:00'",
            ["CreatedByUserId"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO notif.MissingPunchReconciliation ({string.Join(", ", values.Keys.Select(static column => $"[{column}]"))}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static string Literal(TenantId tenant) => $"'{tenant.Value}'";

    // The type of the index, whether it is unique (1) or not (0) and its key columns in order, with DESC on the descending ones.
    private static async Task<string> KeyColumnsAsync(SqlConnection connection, string table, string index)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.type_desc COLLATE DATABASE_DEFAULT + ',' + CAST(i.is_unique AS varchar(1)) + ':'
                + STRING_AGG(c.name COLLATE DATABASE_DEFAULT + CASE WHEN ic.is_descending_key = 1 THEN ' DESC' ELSE '' END, ',')
                    WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(@table) AND i.name = @index
            GROUP BY i.type_desc, i.is_unique;
            """;
        command.Parameters.AddWithValue("@table", table);
        command.Parameters.AddWithValue("@index", index);
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
