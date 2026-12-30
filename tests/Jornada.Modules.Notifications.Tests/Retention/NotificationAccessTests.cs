using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Retention;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>notif</c> (BLK-F1-033 part 33i-1a; 08 §4.10, "sin datos de terceros"): the notification as its
/// recipient received it and the status of its push and its e-mail; of a notice about the record of another person, only what is the titular's; and the
/// notice of each missing punch of the titular that escalated (part 33i-1d-2a), without its recipients. What the handlers read in SQL Server, and the
/// package that carries it, is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs</c> and its partial <c>ArcoAccessExportTests.EscalationNotice.cs</c>.
/// </summary>
public sealed class NotificationAccessTests
{
    private static readonly Guid Id = Guid.Parse("0199c000-0000-7000-8000-0000000000a1");
    private static readonly Guid Subject = Guid.Parse("0199c000-0000-7000-8000-0000000000c3");
    private static readonly Guid Occurrence = Guid.Parse("0199c000-0000-7000-8000-0000000000d1");
    private static readonly Guid MissingPunch = Guid.Parse("0199c000-0000-7000-8000-0000000000d2");
    private static readonly Guid Worker = Guid.Parse("0199c000-0000-7000-8000-0000000000d3");
    private static readonly Guid TenantGuid = Guid.Parse("0199c000-0000-7000-8000-00000000f001");
    private static readonly Guid Author = Guid.Parse("0199c000-0000-7000-8000-0000000000d4");

    [Fact]
    public void Each_event_of_the_catalog_is_classified_as_about_its_recipient_or_about_another_person()
    {
        NotificationAccess.AboutTheRecipient.Keys.ShouldBe(Enum.GetValues<NotificationEventCode>(), ignoreOrder: true, "a new event is classified before it is delivered");
        NotificationAccess.AboutTheRecipient.Where(static entry => !entry.Value).Select(static entry => entry.Key)
            .ShouldBe(
                [NotificationEventCode.CorrectionResponded, NotificationEventCode.MissingPunchEscalated, NotificationEventCode.TimesheetObjectionCaseOpened],
                ignoreOrder: true,
                "N-09, the escalated N-14 and N-35 (the case of objection of a worker, to HR)");
        NotificationAccess.IsAboutTheRecipient(nameof(NotificationEventCode.CorrectionProposed)).ShouldBeTrue();
        NotificationAccess.IsAboutTheRecipient(nameof(NotificationEventCode.CorrectionResponded)).ShouldBeFalse();
        NotificationAccess.IsAboutTheRecipient("ShiftSwapped").ShouldBeFalse("an event of a later version is withheld until it is classified");
        NotificationAccess.IsAboutTheRecipient("0").ShouldBeFalse("only the name of an event");
        NotificationAccess.IsAboutTheRecipient("correctionproposed").ShouldBeFalse();
    }

    [Fact]
    public void A_notice_about_the_record_of_the_titular_is_delivered_as_they_received_it()
    {
        var record = NotificationAccess.Record(Notification(NotificationCatalog.MissingPunchDetected, """{"tipo_registro":"ClockOut","fecha_jornada":"2027-06-04"}"""));

        record.Id.ShouldBe($"{Id:D}");
        Text(record, "eventCode").ShouldBe("MissingPunchDetected");
        Text(record, "title").ShouldBe("Te falta un registro");
        Text(record, "body").ShouldBe("No registraste tu salida del vie 04/06. Puedes solicitar la corrección desde el detalle.", "as their center shows it");
        Text(record, "deepLink").ShouldBe($"/jornadas/{Subject:D}");
        Text(record, "subjectId").ShouldBe($"{Subject:D}");
        Text(record, "createdAt").ShouldBe("2027-07-01T15:00:00.250Z");
        Text(record, "deliverAfter").ShouldBe("2027-07-01T15:00:00.250Z");
        Text(record, "expiresAt").ShouldBe("2027-09-29T15:00:00.250Z");
        record.Fields["readAt"].ShouldBeSameAs(PersonalDataValue.Null);
        record.Fields["thirdPartyDataWithheld"].Written.ShouldBe(false);
        var payload = record.Fields["payload"].Written.ShouldBeAssignableTo<IReadOnlyDictionary<string, PersonalDataValue>>()!;
        payload.ToDictionary(static field => field.Key, static field => field.Value.Written)
            .ShouldBe(new Dictionary<string, object?> { ["fecha_jornada"] = "2027-06-04", ["tipo_registro"] = "ClockOut" }, ignoreOrder: true, "the stored values");
    }

    [Theory]
    [InlineData(nameof(NotificationEventCode.CorrectionResponded))]
    [InlineData(nameof(NotificationEventCode.MissingPunchEscalated))]
    [InlineData("ShiftSwapped")]
    public void A_notice_about_the_record_of_another_person_is_delivered_without_its_values_body_link_or_subject(string eventCode)
    {
        var notification = Notification(NotificationCatalog.CorrectionResponded, """{"respuesta":"Rejected","fecha_jornada":"2027-05-28"}""");
        notification.EventCode = eventCode;

        var record = NotificationAccess.Record(notification);

        record.Fields.Keys.Order(StringComparer.Ordinal).ShouldBe(
            ["createdAt", "deliverAfter", "eventCode", "expiresAt", "isCritical", "readAt", "subjectType", "thirdPartyDataWithheld", "title"]);
        record.Fields["thirdPartyDataWithheld"].Written.ShouldBe(true);
        Text(record, "title").ShouldBe("Respuesta a una corrección", "the in-app title inserts no variable");
        string.Join('|', record.Fields.Values.Select(static value => value.Written)).ShouldNotContain("28/05");
    }

    [Fact]
    public void The_push_or_the_email_of_a_notice_is_delivered_by_its_status_never_a_text_a_token_or_an_address()
    {
        var record = NotificationAccess.Record(new NotificationDelivery
        {
            NotificationId = Id,
            Channel = "Push",
            Status = "Sent",
            Attempts = 2,
            ProviderMessageId = "projects/x/messages/1",
            LastErrorCode = null,
            SentAtUtc = new DateTime(2027, 7, 1, 15, 0, 1, 5, DateTimeKind.Utc),
        });

        record.Id.ShouldBe($"{Id:D}/Push");
        record.Fields.ToDictionary(static field => field.Key, static field => field.Value.Written).ShouldBe(
            new Dictionary<string, object?>
            {
                ["notificationId"] = $"{Id:D}",
                ["channel"] = "Push",
                ["status"] = "Sent",
                ["attempts"] = 2L,
                ["providerMessageId"] = "projects/x/messages/1",
                ["lastErrorCode"] = null,
                ["sentAt"] = "2027-07-01T15:00:01.005Z",
            },
            ignoreOrder: true);
        NotificationAccess.DeliveryId(Id, "Email").ShouldBe($"{Id:D}/Email");
    }

    [Theory]
    [InlineData("""{"fecha_jornada":"2027-06-03","dias":3,"critico":true,"nota":null}""", true)]
    [InlineData("""{"fecha_jornada":{"dia":3}}""", false)]
    [InlineData("""{"fecha_jornada":["2027-06-03"]}""", false)]
    [InlineData("""{"monto":1.5}""", false)]
    [InlineData("""{"dias":9007199254740992}""", false)]
    [InlineData("""{"Fecha":"2027-06-03"}""", false)]
    [InlineData("""{"a":1,"a":2}""", false)]
    [InlineData("""["2027-06-03"]""", false)]
    [InlineData("not json", false)]
    public void The_values_of_a_notice_go_as_an_object_when_they_are_one_flat_object_and_else_as_their_text(string payload, bool flat)
    {
        var value = NotificationAccess.Payload(payload);

        if (flat)
        {
            value.Kind.ShouldBe(PersonalDataValueKind.Group);
            value.Written.ShouldBeAssignableTo<IReadOnlyDictionary<string, PersonalDataValue>>()!
                .ToDictionary(static field => field.Key, static field => field.Value.Written)
                .ShouldBe(new Dictionary<string, object?> { ["fecha_jornada"] = "2027-06-03", ["dias"] = 3L, ["critico"] = true, ["nota"] = null }, ignoreOrder: true);
        }
        else
        {
            (value.Kind, value.Written).ShouldBe((PersonalDataValueKind.Text, (object?)payload), "the stored text, never a guess");
        }
    }

    [Fact]
    public void PRV_018_the_notice_of_an_escalated_missing_punch_is_delivered_field_by_field_without_the_worker_the_tenant_or_the_authors_of_the_row()
    {
        var notice = Notice();
        notice.MarkDelivered(Instant.FromUtc(2027, 6, 5, 16, 30, 0).PlusTicks(1_234_567));

        var record = NotificationAccess.Record(notice);

        record.Id.ShouldBe($"{Occurrence:D}/Web", "its key in the tenant");
        NotificationAccess.EscalationNoticeId(Occurrence, EscalationNoticeChannel.Web).ShouldBe(record.Id);
        record.Fields.Keys.Order(StringComparer.Ordinal).ShouldBe(
        [
            "attempts", "channel", "closedReason", "createdAt", "deliveredAt", "lastAttemptAt", "missingPunchId", "missingType", "occurrenceId",
            "recipientCategory", "status", "updatedAt", "workdayDate",
        ]);
        record.Fields.Count.ShouldBe(
            typeof(MissingPunchEscalationNotice).GetProperties().Count(static property => property.CanWrite) - 5,
            "every column but the tenant, the worker, the two authors and the version of the row");
        record.Fields.ToDictionary(static field => field.Key, static field => field.Value.Written).ShouldBe(
            new Dictionary<string, object?>
            {
                ["occurrenceId"] = $"{Occurrence:D}",
                ["channel"] = "Web",
                ["missingPunchId"] = $"{MissingPunch:D}",
                ["workdayDate"] = "2027-06-04",
                ["missingType"] = "ClockOut",
                ["recipientCategory"] = "Manager",
                ["status"] = "Delivered",
                ["attempts"] = 1L,
                ["lastAttemptAt"] = "2027-06-05T16:30:00.123Z",
                ["deliveredAt"] = "2027-06-05T16:30:00.123Z",
                ["closedReason"] = null,
                ["createdAt"] = "2027-06-05T16:00:00.250Z",
                ["updatedAt"] = "2027-06-05T16:30:00.123Z",
            },
            ignoreOrder: true);
        record.Fields["workdayDate"].Kind.ShouldBe(PersonalDataValueKind.Date, "a civil date, never an instant");
        var written = string.Join('|', record.Fields.Values.Select(static value => value.Written?.ToString()));
        foreach (var other in new[] { Worker, TenantGuid, Author })
        {
            written.ShouldNotContain($"{other:D}", Case.Insensitive, "the package names the titular and the tenant; the authors are of the audit (part 33i-1e)");
        }
    }

    [Fact]
    public void PRV_018_a_notice_closed_because_the_missing_punch_was_resolved_says_so_and_was_never_delivered()
    {
        var notice = Notice();
        notice.RecipientCategory = MissingPunchRecipient.Hr;
        notice.MarkUnroutable(Instant.FromUtc(2027, 6, 5, 16, 10, 0));
        notice.Close(Instant.FromUtc(2027, 6, 5, 17, 0, 0));

        var record = NotificationAccess.Record(notice);

        (Text(record, "status"), Text(record, "closedReason"), Text(record, "recipientCategory"), record.Fields["attempts"].Written)
            .ShouldBe(("Closed", "Resolved", "Hr", (object?)2L));
        record.Fields["deliveredAt"].ShouldBeSameAs(PersonalDataValue.Null, "never delivered");
        (Text(record, "lastAttemptAt"), Text(record, "updatedAt")).ShouldBe(("2027-06-05T17:00:00.000Z", "2027-06-05T17:00:00.000Z"));
    }

    [Fact]
    public void PRV_018_a_notice_still_pending_has_no_attempt_and_no_change()
    {
        var record = NotificationAccess.Record(Notice());

        (Text(record, "status"), record.Fields["attempts"].Written).ShouldBe(("Pending", (object?)0L));
        (record.Fields["lastAttemptAt"], record.Fields["deliveredAt"], record.Fields["closedReason"], record.Fields["updatedAt"])
            .ShouldBe((PersonalDataValue.Null, PersonalDataValue.Null, PersonalDataValue.Null, PersonalDataValue.Null));
    }

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    // A notice of a missing exit of the worker, created by the system (no author) and later changed by someone (the author of its last change).
    private static MissingPunchEscalationNotice Notice() => new()
    {
        TenantId = TenantId.From(TenantGuid),
        OccurrenceId = Occurrence,
        Channel = EscalationNoticeChannel.Web,
        MissingPunchId = MissingPunch,
        EmployeeId = EmployeeId.From(Worker),
        WorkdayDate = new DateOnly(2027, 6, 4),
        MissingType = MissingPunchKind.ClockOut,
        RecipientCategory = MissingPunchRecipient.Manager,
        Status = EscalationNoticeStatus.Pending,
        CreatedAtUtc = new DateTime(2027, 6, 5, 16, 0, 0, 250, DateTimeKind.Utc),
        CreatedByUserId = UserId.From(Author),
        UpdatedByUserId = UserId.From(Author),
        RowVersion = [1, 2, 3, 4, 5, 6, 7, 8],
    };

    private static Notification Notification(NotificationEventDefinition definition, string payload) => new()
    {
        Id = Id,
        TenantId = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-00000000f001")),
        RecipientUserId = UserId.From(Guid.Parse("0199c000-0000-7000-8000-00000000c001")),
        EventCode = definition.EventCode,
        IsCritical = false,
        TitleKey = definition.TitleKey,
        PayloadJson = payload,
        DeepLink = $"/jornadas/{Subject:D}",
        SubjectType = "Workday",
        SubjectId = Subject,
        DeliverAfterUtc = new DateTime(2027, 7, 1, 15, 0, 0, 250, DateTimeKind.Utc),
        ExpiresAtUtc = new DateTime(2027, 9, 29, 15, 0, 0, 250, DateTimeKind.Utc),
        CreatedAtUtc = new DateTime(2027, 7, 1, 15, 0, 0, 250, DateTimeKind.Utc),
    };
}
