using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;

namespace Jornada.Modules.Notifications.Tests.Templating;

/// <summary>
/// The format of <c>PayloadJson</c> (06 ENT-Notification; BLK-F1-021 part 21c): one member per variable of the in-app template, with its raw value, read
/// through the same checks as when a value is set.
/// </summary>
public sealed class NotificationPayloadTests
{
    private static readonly NotificationEventDefinition Definition = new(
        NotificationEventCode.MissingPunchDetected,
        "N-14",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.InApp, NotificationChannel.Email],
        [
            TemplateVariable.Text("nombre", VariableClassification.Personal),
            TemplateVariable.Date("fecha", VariableClassification.Personal),
            TemplateVariable.Count("pendientes", VariableClassification.Public),
            TemplateVariable.Choice("tipo", VariableClassification.Personal, new Dictionary<string, string> { ["ClockIn"] = "entrada", ["ClockOut"] = "salida" }),
            TemplateVariable.Url("liga", VariableClassification.Public),
            TemplateVariable.Url("enlace", VariableClassification.Public),
        ],
        inApp: ChannelTemplate.Of("Título", "{{ nombre }}|{{ fecha }}|{{ pendientes }}|{{ tipo }}|{{ liga }}"),
        push: null,
        email: ChannelTemplate.Of("Asunto", "{{ enlace }}"));

    private const string Complete =
        """{"nombre":"Lupita García","fecha":"2026-11-12","pendientes":1234,"tipo":"ClockOut","liga":"https://app.example.mx/marcajes"}""";

    [Fact]
    public void Each_kind_is_read_from_its_raw_value_and_written_by_the_template()
    {
        NotificationPayload.TryRead(Definition, Complete, out var values, out var problem).ShouldBeTrue();

        problem.ShouldBeNull();
        Definition.Render(NotificationChannel.InApp, values!).Body.ShouldBe("Lupita García|jue 12/11|1,234|salida|https://app.example.mx/marcajes");
    }

    [Fact]
    public void Only_the_variables_of_the_in_app_template_are_read_and_any_other_member_is_ignored()
    {
        // The link of the e-mail is not in the in-app template; a member no version declares is not either.
        const string payload =
            """{"nombre":"Lupita","fecha":"2026-11-12","pendientes":0,"tipo":"ClockIn","liga":"https://app.example.mx/","enlace":"no es una URL","otro":[1,2]}""";

        NotificationPayload.TryRead(Definition, payload, out var values, out _).ShouldBeTrue();

        values!.Names.Order(StringComparer.Ordinal).ShouldBe(["fecha", "liga", "nombre", "pendientes", "tipo"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no")]
    [InlineData("[]")]
    [InlineData("\"texto\"")]
    [InlineData("null")]
    [InlineData("""{"nombre":"Lupita",""")]
    [InlineData("""{"nombre":"Lupita","nombre":"Otra","fecha":"2026-11-12","pendientes":1,"tipo":"ClockIn","liga":"https://app.example.mx/"}""")]
    [InlineData("""{"a":{"b":{"c":{"d":{"e":1}}}}}""")]
    public void A_payload_that_is_not_one_flat_object_without_repeated_members_is_not_read(string payload)
    {
        NotificationPayload.TryRead(Definition, payload, out var values, out var problem).ShouldBeFalse();

        values.ShouldBeNull();
        problem.ShouldBe(PayloadProblem.NotAnObject);
    }

    [Fact]
    public void A_variable_of_the_in_app_template_without_a_value_is_not_read()
    {
        const string payload = """{"nombre":"Lupita","fecha":"2026-11-12","pendientes":1,"tipo":"ClockIn"}""";

        NotificationPayload.TryRead(Definition, payload, out var values, out var problem).ShouldBeFalse();

        values.ShouldBeNull();
        problem.ShouldBe(PayloadProblem.MissingValue);
    }

    [Theory]
    [InlineData("nombre", "1")]
    [InlineData("nombre", "\"\"")]
    [InlineData("nombre", "\"dos\\nlíneas\"")]
    [InlineData("nombre", "null")]
    [InlineData("fecha", "\"jue 12/11\"")]
    [InlineData("fecha", "\"2026-02-30\"")]
    [InlineData("fecha", "\"2026-11-12T00:00:00Z\"")]
    [InlineData("fecha", "20261112")]
    [InlineData("pendientes", "-1")]
    [InlineData("pendientes", "1.5")]
    [InlineData("pendientes", "\"3\"")]
    [InlineData("pendientes", "3000000000")]
    [InlineData("tipo", "\"salida\"")]
    [InlineData("tipo", "\"clockOut\"")]
    [InlineData("tipo", "0")]
    [InlineData("liga", "\"http://app.example.mx/\"")]
    [InlineData("liga", "\"/marcajes\"")]
    [InlineData("liga", "\"https://usuario@app.example.mx/\"")]
    public void A_value_of_the_wrong_type_or_that_breaks_the_rule_of_its_variable_is_not_read(string name, string json)
    {
        var members = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["nombre"] = "\"Lupita\"",
            ["fecha"] = "\"2026-11-12\"",
            ["pendientes"] = "1",
            ["tipo"] = "\"ClockIn\"",
            ["liga"] = "\"https://app.example.mx/\"",
        };
        members[name] = json;
        var payload = "{" + string.Join(',', members.Select(static member => $"\"{member.Key}\":{member.Value}")) + "}";

        NotificationPayload.TryRead(Definition, payload, out var values, out var problem).ShouldBeFalse();

        values.ShouldBeNull();
        problem.ShouldBe(PayloadProblem.WrongValue);
    }
}
