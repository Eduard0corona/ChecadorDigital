using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Templating;

/// <summary>The typed and classified variables (05 §10.3) and how each value is checked and written.</summary>
public sealed class TemplateValuesTests
{
    private static readonly NotificationEventDefinition Definition = new(
        NotificationEventCode.MissingPunchDetected,
        "N-14",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.InApp],
        [
            TemplateVariable.Text("nombre", VariableClassification.Personal),
            TemplateVariable.Date("fecha", VariableClassification.Personal),
            TemplateVariable.Count("pendientes", VariableClassification.Public),
            TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string> { ["ClockIn"] = "entrada", ["ClockOut"] = "salida" }),
            TemplateVariable.Url("enlace", VariableClassification.Public),
        ],
        inApp: ChannelTemplate.Of("Título", "{{ nombre }}|{{ fecha }}|{{ pendientes }}|{{ tipo }}|{{ enlace }}"),
        push: null,
        email: null);

    [Fact]
    public void Each_kind_is_written_in_es_MX()
    {
        var values = Definition.NewValues()
            .Text("nombre", "Lupita García")
            .Date("fecha", new LocalDate(2026, 11, 12))
            .Count("pendientes", 1234)
            .Choice("tipo", "ClockOut")
            .Url("enlace", new Uri("https://app.example.mx/notificaciones/0193f3aa"));

        Definition.Render(NotificationChannel.InApp, values).Body
            .ShouldBe("Lupita García|jue 12/11|1,234|salida|https://app.example.mx/notificaciones/0193f3aa");
    }

    [Theory]
    [InlineData(2026, 11, 9, "lun 09/11")]
    [InlineData(2026, 11, 10, "mar 10/11")]
    [InlineData(2026, 11, 11, "mié 11/11")]
    [InlineData(2026, 11, 12, "jue 12/11")]
    [InlineData(2026, 11, 13, "vie 13/11")]
    [InlineData(2026, 11, 14, "sáb 14/11")]
    [InlineData(2026, 11, 15, "dom 15/11")]
    [InlineData(2027, 1, 1, "vie 01/01")]
    public void A_date_is_the_abbreviated_day_of_the_week_and_day_month(int year, int month, int day, string expected)
    {
        var values = Definition.NewValues().Date("fecha", new LocalDate(year, month, day));

        values.TryGetWritten("fecha", out var written).ShouldBeTrue();
        written.ShouldBe(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Lupita\nGarcía")]
    [InlineData("Lupita\r\nBcc: x")]
    [InlineData("Lupita‮aícraG")]
    public void A_text_that_is_blank_breaks_a_line_or_has_a_control_or_bidirectional_character_is_refused(string value)
    {
        Should.Throw<ArgumentException>(() => Definition.NewValues().Text("nombre", value));
    }

    [Fact]
    public void A_text_longer_than_its_maximum_is_refused()
    {
        Should.Throw<ArgumentException>(() => Definition.NewValues().Text("nombre", new string('a', TemplateVariable.MaxTextLength + 1)));

        Definition.NewValues().Text("nombre", new string('a', TemplateVariable.MaxTextLength)).Names.ShouldBe(["nombre"]);
    }

    [Theory]
    [InlineData("http://app.example.mx/notificaciones/1")]
    [InlineData("https://usuario:clave@app.example.mx/notificaciones/1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("mailto:rh@example.mx")]
    public void A_url_that_is_not_absolute_https_without_user_information_is_refused(string value)
    {
        Should.Throw<ArgumentException>(() => Definition.NewValues().Url("enlace", new Uri(value)));
    }

    [Fact]
    public void A_relative_url_is_refused()
    {
        Should.Throw<ArgumentException>(() => Definition.NewValues().Url("enlace", new Uri("/notificaciones/1", UriKind.Relative)));
    }

    [Fact]
    public void A_choice_takes_only_one_of_its_keys_and_a_count_is_never_negative()
    {
        Should.Throw<ArgumentException>(() => Definition.NewValues().Choice("tipo", "salida"));
        Should.Throw<ArgumentException>(() => Definition.NewValues().Choice("tipo", "BreakStart"));
        Should.Throw<ArgumentOutOfRangeException>(() => Definition.NewValues().Count("pendientes", -1));
    }

    [Fact]
    public void A_variable_the_event_does_not_declare_one_of_another_kind_or_one_set_twice_is_a_defect()
    {
        Should.Throw<ArgumentException>(() => Definition.NewValues().Text("motivo", "Transporte"));
        Should.Throw<ArgumentException>(() => Definition.NewValues().Text("fecha", "12/11"));
        Should.Throw<InvalidOperationException>(() => Definition.NewValues().Count("pendientes", 1).Count("pendientes", 2));
    }

    [Fact]
    public void A_text_or_a_date_cannot_be_declared_public_because_in_a_notification_it_is_about_a_person()
    {
        Should.Throw<ArgumentException>(() => TemplateVariable.Text("nombre", VariableClassification.Public));
        Should.Throw<ArgumentException>(() => TemplateVariable.Date("fecha", VariableClassification.Public));

        TemplateVariable.Count("pendientes", VariableClassification.Public).Classification.ShouldBe(VariableClassification.Public);
        TemplateVariable.Url("enlace", VariableClassification.Public).Classification.ShouldBe(VariableClassification.Public);
    }

    [Theory]
    [InlineData("Fecha")]
    [InlineData("fecha-jornada")]
    [InlineData("fecha jornada")]
    [InlineData("1fecha")]
    [InlineData("fecha__jornada")]
    [InlineData("")]
    public void A_variable_name_is_lowercase_snake_case(string name)
    {
        Should.Throw<ArgumentException>(() => TemplateVariable.Count(name, VariableClassification.Public));
    }

    [Fact]
    public void A_choice_has_at_least_one_key_each_an_identifier_with_a_one_line_label_without_braces()
    {
        Should.Throw<ArgumentException>(() => TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string>()));
        Should.Throw<ArgumentException>(() => TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string> { ["Clock In"] = "entrada" }));
        Should.Throw<ArgumentException>(() => TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string> { ["ClockIn"] = " " }));
        Should.Throw<ArgumentException>(() => TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string> { ["ClockIn"] = "en\ntrada" }));
        Should.Throw<ArgumentException>(() => TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string> { ["ClockIn"] = "{{ x }}" }));
    }
}
