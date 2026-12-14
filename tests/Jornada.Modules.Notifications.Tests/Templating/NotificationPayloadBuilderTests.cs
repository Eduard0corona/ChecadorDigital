using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Templating;

/// <summary>
/// The payload a consumer writes (BLK-F1-021 part 21e-1): only the variables of the in-app template, each of its declared kind, each once, all of them,
/// in the format <see cref="NotificationPayload.TryRead"/> reads back (PA-021-10).
/// </summary>
public sealed class NotificationPayloadBuilderTests
{
    private static readonly NotificationEventDefinition Definition = new(
        NotificationEventCode.MissingPunchDetected,
        "N-14",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.InApp, NotificationChannel.Email],
        [
            TemplateVariable.Date("fecha", VariableClassification.Personal),
            TemplateVariable.Count("pendientes", VariableClassification.Public),
            TemplateVariable.Url("enlace", VariableClassification.Public),
        ],
        inApp: ChannelTemplate.Of("Título", "{{ fecha }}|{{ pendientes }}"),
        push: null,
        email: ChannelTemplate.Of("Asunto", "{{ enlace }}"));

    private static readonly LocalDate Day = new(2026, 11, 12);

    [Fact]
    public void The_dates_of_the_in_app_template_are_written_raw_in_ordinal_order_and_read_back()
    {
        var json = new NotificationPayloadBuilder(NotificationCatalog.CorrectionReminder)
            .Date("fecha_limite", new LocalDate(2026, 11, 17))
            .Date("fecha_jornada", Day)
            .ToJson();

        json.ShouldBe("""{"fecha_jornada":"2026-11-12","fecha_limite":"2026-11-17"}""");
        NotificationPayload.TryRead(NotificationCatalog.CorrectionReminder, json, out _, out var problem).ShouldBeTrue(problem?.ToString());
    }

    [Fact]
    public void A_variable_the_in_app_template_does_not_insert_is_never_stored()
    {
        // The link of the e-mail is built when it is sent (PA-021-10); a value only another channel inserts would be stored and never shown in the center.
        Should.Throw<ArgumentException>(() => new NotificationPayloadBuilder(NotificationCatalog.CorrectionReminder).Date("enlace", Day));
        Should.Throw<ArgumentException>(() => new NotificationPayloadBuilder(Definition).Date("no_existe", Day));
    }

    [Fact]
    public void A_date_is_only_set_on_a_date_once()
    {
        Should.Throw<ArgumentException>(() => new NotificationPayloadBuilder(Definition).Date("pendientes", Day));

        var builder = new NotificationPayloadBuilder(NotificationCatalog.CorrectionProposed).Date("fecha_jornada", Day);
        Should.Throw<InvalidOperationException>(() => builder.Date("fecha_jornada", Day.PlusDays(1)));
        builder.ToJson().ShouldBe("""{"fecha_jornada":"2026-11-12"}""", "the first value stays");
    }

    [Fact]
    public void A_payload_without_a_variable_the_in_app_template_inserts_is_never_written()
    {
        Should.Throw<InvalidOperationException>(() => new NotificationPayloadBuilder(NotificationCatalog.CorrectionReminder).Date("fecha_jornada", Day).ToJson())
            .Message.ShouldContain("fecha_limite");
        Should.Throw<InvalidOperationException>(() => new NotificationPayloadBuilder(Definition).Date("fecha", Day).ToJson())
            .Message.ShouldContain("pendientes");
    }
}
