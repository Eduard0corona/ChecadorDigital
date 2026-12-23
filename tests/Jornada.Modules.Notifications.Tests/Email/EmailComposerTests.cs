using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Templates;

namespace Jornada.Modules.Notifications.Tests.Email;

/// <summary>
/// The e-mail of a stored notification (05 §10.1; ADR-013 decision 3; BLK-F1-021 part 21f): the generic e-mail template of its event with only the link that
/// opens it after signing in (<c>PA-021-11</c>), and nothing of the person (TST-075; D22, D26, D42).
/// </summary>
public sealed class EmailComposerTests
{
    private static readonly Uri WebOrigin = new("https://app.example.mx");
    private static readonly Guid NotificationId = Guid.Parse("8c1d2f3a-4b5c-5d6e-8f70-0a1b2c3d4e5f");
    private static readonly EmailRecipientAddress Lupita = new("lupita.test@example.com");

    public static TheoryData<string> EventsWithEmail =>
        [.. NotificationCatalog.All.Where(static definition => definition.TemplateFor(NotificationChannel.Email) is not null).Select(static definition => definition.EventCode)];

    [Theory]
    [Trait("TST", "TST-075")]
    [Trait("PRV", "PRV-029")]
    [MemberData(nameof(EventsWithEmail))]
    public void The_email_of_every_event_is_its_generic_text_and_the_link_with_the_opaque_id_and_nothing_of_the_person(string eventCode)
    {
        var definition = NotificationCatalog.For(Enum.Parse<NotificationEventCode>(eventCode));

        var email = EmailComposer.Compose(definition.TitleKey, NotificationId, WebOrigin, Lupita);

        var link = $"https://app.example.mx/mi/notificaciones?nid={NotificationId:D}";
        email.Subject.ShouldBe(definition.TemplateFor(NotificationChannel.Email)!.Title.Source, "the subject is the generic text of 09 §7.2 (D26)");
        email.PlainText.ShouldStartWith("Hola:\n\n", Case.Sensitive, "a greeting without a name");
        email.PlainText.Split(link).Length.ShouldBe(2, "the link appears once");
        email.PlainText.ShouldEndWith("Por tu privacidad, este correo no incluye datos de tu registro.");

        // Without the link, no digit (no date, hour or id of a person), no address and no value of the in-app template.
        var rest = email.Subject + "\n" + email.PlainText.Replace(link, string.Empty, StringComparison.Ordinal);
        rest.ShouldNotMatch("[0-9]");
        rest.ShouldNotContain("@");
        rest.ShouldNotContain("{{", Case.Sensitive, "every variable it inserts has its value");
        definition.TemplateFor(NotificationChannel.Email)!.VariableNames.ShouldBe(["enlace"], "the only variable of an e-mail is its public link");
        definition.Variables.Single(static variable => variable.Name == "enlace").Classification.ShouldBe(VariableClassification.Public);
        email.To.ShouldBeSameAs(Lupita);
    }

    [Fact]
    public void The_link_opens_the_inbox_of_the_web_with_the_id_of_the_notification_and_keeps_the_origin()
    {
        EmailComposer.LinkOf(WebOrigin, NotificationId).AbsoluteUri.ShouldBe($"https://app.example.mx/mi/notificaciones?nid={NotificationId:D}");
        EmailComposer.LinkOf(new Uri("https://jornada.example.mx:8443/"), NotificationId).AbsoluteUri
            .ShouldBe($"https://jornada.example.mx:8443/mi/notificaciones?nid={NotificationId:D}");
    }

    [Fact]
    public void The_id_of_the_operation_is_the_same_for_every_attempt_of_a_delivery_and_is_not_the_id_of_the_notification()
    {
        var first = EmailComposer.Compose(NotificationCatalog.CorrectionProposed.TitleKey, NotificationId, WebOrigin, Lupita);
        var again = EmailComposer.Compose(NotificationCatalog.CorrectionProposed.TitleKey, NotificationId, WebOrigin, Lupita);
        var other = EmailComposer.Compose(NotificationCatalog.CorrectionProposed.TitleKey, Guid.Parse("8c1d2f3a-4b5c-5d6e-8f70-0a1b2c3d4e60"), WebOrigin, Lupita);

        first.OperationId.ShouldBe(again.OperationId);
        first.OperationId.ShouldNotBe(other.OperationId);
        first.OperationId.ShouldNotBe(NotificationId);
        first.OperationId.Version.ShouldBe(5);
    }

    [Fact]
    public void A_key_of_another_version_of_the_catalog_writes_no_email()
    {
        EmailComposer.KnownTitleKeys.ShouldBe(NotificationCatalog.All.Select(static definition => definition.TitleKey).Order(StringComparer.Ordinal));
        Should.Throw<ArgumentException>(() => EmailComposer.Compose("CorrectionProposed.v99", NotificationId, WebOrigin, Lupita));
    }

    [Fact]
    [Trait("SEC", "SEC-047")]
    public void Neither_the_email_nor_its_address_writes_the_address_or_the_text_when_it_is_turned_into_text()
    {
        var email = EmailComposer.Compose(NotificationCatalog.MissingPunchDetected.TitleKey, NotificationId, WebOrigin, Lupita);

        Lupita.ToString().ShouldBe("[address]");
        $"{email}".ShouldNotContain("lupita");
        $"{email}".ShouldNotContain(email.PlainText);
        $"{email}".ShouldContain(email.OperationId.ToString("D"));
    }
}
