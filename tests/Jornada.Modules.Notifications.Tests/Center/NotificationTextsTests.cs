using System.Text.Json.Nodes;
using Jornada.Modules.Notifications.Center;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Center;

/// <summary>
/// The in-app text of a notification, built when it is read from the template its <c>TitleKey</c> names and the values of its <c>PayloadJson</c>
/// (<c>PA-021-10</c>; BLK-F1-021 part 21c), and the generic text of one that cannot be built.
/// </summary>
public sealed class NotificationTextsTests
{
    private static readonly LocalDate Workday = new(2026, 11, 12);

    [Fact]
    public void Every_event_of_the_catalog_is_read_with_its_template_and_the_raw_values_of_its_payload()
    {
        foreach (var definition in NotificationCatalog.All)
        {
            var payload = new JsonObject();
            var expected = definition.NewValues();
            foreach (var name in definition.TemplateFor(NotificationChannel.InApp)!.VariableNames)
            {
                var variable = definition.Variables.Single(variable => variable.Name == name);
                switch (variable.Kind)
                {
                    case VariableKind.Date:
                        payload[name] = "2026-11-12";
                        expected.Date(name, Workday);
                        break;
                    case VariableKind.Choice:
                        var key = variable.Choices.Keys.Order(StringComparer.Ordinal).First();
                        payload[name] = key;
                        expected.Choice(name, key);
                        break;
                    default:
                        throw new InvalidOperationException($"{definition.EventCode}: this test does not yet write a {variable.Kind} in-app variable.");
                }
            }

            var text = NotificationTexts.Read(definition.TitleKey, payload.ToJsonString());

            var message = definition.Render(NotificationChannel.InApp, expected);
            (text.Title, text.Body, text.Unreadable).ShouldBe((message.Title, message.Body, (UnreadableText?)null), definition.EventCode);
            text.Body.ShouldNotContain("{{", Case.Sensitive, definition.EventCode);
        }
    }

    [Fact]
    public void A_correction_proposed_reads_with_the_date_of_its_workday()
    {
        var text = NotificationTexts.Read("CorrectionProposed.v1", """{"fecha_jornada":"2026-11-12"}""");

        text.ShouldBe(new InAppText(
            "Corrección por revisar",
            "Hay un cambio propuesto en tu registro del jue 12/11. Revísalo y responde si estás de acuerdo.",
            Unreadable: null));
    }

    [Theory]
    [InlineData("CorrectionProposed.v2")]
    [InlineData("correctionProposed.v1")]
    [InlineData("CorrectionApproved.v1")]
    [InlineData("")]
    public void A_key_that_names_no_template_is_read_with_the_generic_title_and_body(string titleKey)
    {
        var text = NotificationTexts.Read(titleKey, """{"fecha_jornada":"2026-11-12"}""");

        text.ShouldBe(new InAppText(NotificationTexts.GenericTitle, NotificationTexts.GenericBody, UnreadableText.UnknownTemplate));
    }

    [Theory]
    [InlineData("[]", nameof(UnreadableText.PayloadNotAnObject))]
    [InlineData("{", nameof(UnreadableText.PayloadNotAnObject))]
    [InlineData("{}", nameof(UnreadableText.PayloadMissingValue))]
    [InlineData("""{"fecha_jornada":"jue 12/11"}""", nameof(UnreadableText.PayloadWrongValue))]
    [InlineData("""{"fecha_jornada":12}""", nameof(UnreadableText.PayloadWrongValue))]
    public void A_known_key_with_a_payload_that_cannot_be_read_keeps_its_title_and_gets_the_generic_body(string payload, string reason)
    {
        var text = NotificationTexts.Read("CorrectionProposed.v1", payload);

        text.ShouldBe(new InAppText("Corrección por revisar", NotificationTexts.GenericBody, Enum.Parse<UnreadableText>(reason)));
    }

    [Fact]
    public void The_generic_text_says_nothing_of_anyone_and_is_a_valid_line_of_text()
    {
        foreach (var text in new[] { NotificationTexts.GenericTitle, NotificationTexts.GenericBody })
        {
            TemplateText.IsSafeLiteral(text).ShouldBeTrue(text);
            text.ShouldNotContain('\n');
            text.ShouldNotContain('{');
        }
    }
}
