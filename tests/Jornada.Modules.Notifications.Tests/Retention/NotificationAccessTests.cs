using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Retention;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;

namespace Jornada.Modules.Notifications.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>notif</c> (BLK-F1-033 part 33i-1a; 08 §4.10, "sin datos de terceros"): the notification as its
/// recipient received it and the status of its push and its e-mail; of a notice about the record of another person, only what is the titular's. What the
/// handlers read in SQL Server, and the package that carries it, is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs</c>.
/// </summary>
public sealed class NotificationAccessTests
{
    private static readonly Guid Id = Guid.Parse("0199c000-0000-7000-8000-0000000000a1");
    private static readonly Guid Subject = Guid.Parse("0199c000-0000-7000-8000-0000000000c3");

    [Fact]
    public void Each_event_of_the_catalog_is_classified_as_about_its_recipient_or_about_another_person()
    {
        NotificationAccess.AboutTheRecipient.Keys.ShouldBe(Enum.GetValues<NotificationEventCode>(), ignoreOrder: true, "a new event is classified before it is delivered");
        NotificationAccess.AboutTheRecipient.Where(static entry => !entry.Value).Select(static entry => entry.Key)
            .ShouldBe([NotificationEventCode.CorrectionResponded, NotificationEventCode.MissingPunchEscalated], ignoreOrder: true, "N-09 and the escalated N-14");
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

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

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
