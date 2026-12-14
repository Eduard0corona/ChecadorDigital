using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Templating;

/// <summary>
/// The rules a definition is built with (05 §10.3, PRV-029, D22, D26): a definition whose push or e-mail template reads a personal or sensitive variable does
/// not build, so it cannot reach the catalog, and rendering refuses it again.
/// </summary>
public sealed class NotificationEventDefinitionTests
{
    private static readonly NotificationChannel[] AllChannels = [NotificationChannel.Push, NotificationChannel.InApp, NotificationChannel.Email];

    private static readonly IReadOnlyList<TemplateVariable> Variables =
    [
        TemplateVariable.Text("nombre", VariableClassification.Personal),
        TemplateVariable.Date("fecha", VariableClassification.Personal),
        TemplateVariable.Text("motivo_medico", VariableClassification.Sensitive),
        TemplateVariable.Count("pendientes", VariableClassification.Public),
        TemplateVariable.Url("enlace", VariableClassification.Public),
    ];

    private static readonly ChannelTemplate InApp = ChannelTemplate.Of("Aviso", "{{ nombre }}, {{ fecha }}: {{ motivo_medico }} ({{ pendientes }})");
    private static readonly ChannelTemplate Push = ChannelTemplate.Of("Jornada", "Tienes un aviso nuevo");
    private static readonly ChannelTemplate Email = ChannelTemplate.Of("Tienes un aviso nuevo", "Hola:\n{{ enlace }}");
    private static readonly ChannelTemplate InAppWithEverything = ChannelTemplate.Of("Aviso", "{{ nombre }} {{ fecha }} {{ motivo_medico }} {{ pendientes }} {{ enlace }}");

    [Theory]
    [Trait("TST", "TST-075")]
    [InlineData("Tienes un aviso de {{ nombre }}", "Texto", "Asunto", "{{ enlace }}", "push title")]
    [InlineData("Jornada", "Aviso de {{ nombre }}", "Asunto", "{{ enlace }}", "Push template inserts 'nombre'")]
    [InlineData("Jornada", "Tu registro del {{ fecha }}", "Asunto", "{{ enlace }}", "Push template inserts 'fecha'")]
    [InlineData("Jornada", "{{ motivo_medico }}", "Asunto", "{{ enlace }}", "Push template inserts 'motivo_medico'")]
    [InlineData("Jornada", "Texto", "Aviso de {{ nombre }}", "{{ enlace }}", "Email template inserts 'nombre'")]
    [InlineData("Jornada", "Texto", "Asunto", "{{ nombre }}: {{ enlace }}", "Email template inserts 'nombre'")]
    [InlineData("Jornada", "Texto", "Asunto", "{{ motivo_medico }} {{ enlace }}", "Email template inserts 'motivo_medico'")]
    public void PRV_029_a_push_or_email_template_that_reads_a_personal_or_sensitive_variable_does_not_build(
        string pushTitle, string pushBody, string emailSubject, string emailBody, string because)
    {
        Should.Throw<ArgumentException>(() => Build(AllChannels, InApp, ChannelTemplate.Of(pushTitle, pushBody), ChannelTemplate.Of(emailSubject, emailBody)))
            .Message.ShouldContain(because);
    }

    [Fact]
    public void The_in_app_template_may_read_personal_and_sensitive_variables_and_the_push_and_email_the_public_ones()
    {
        var definition = Build(
            AllChannels,
            ChannelTemplate.Of("Aviso", "{{ nombre }} ({{ fecha }}): {{ motivo_medico }}"),
            ChannelTemplate.Of("Jornada", "Tienes {{ pendientes }} pendientes"),
            ChannelTemplate.Of("Tienes {{ pendientes }} pendientes", "Hola:\n{{ enlace }}"));
        var values = definition.NewValues()
            .Text("nombre", "Lupita")
            .Date("fecha", new LocalDate(2026, 11, 12))
            .Text("motivo_medico", "Consulta")
            .Count("pendientes", 3)
            .Url("enlace", new Uri("https://app.example.mx/notificaciones/1"));

        definition.Render(NotificationChannel.InApp, values).ShouldBe(new RenderedMessage("Aviso", "Lupita (jue 12/11): Consulta"));
        definition.Render(NotificationChannel.Push, values).ShouldBe(new RenderedMessage("Jornada", "Tienes 3 pendientes"));
        definition.Render(NotificationChannel.Email, values).ShouldBe(new RenderedMessage("Tienes 3 pendientes", "Hola:\nhttps://app.example.mx/notificaciones/1"));
    }

    [Fact]
    public void A_template_that_inserts_an_undeclared_variable_does_not_build_nor_does_a_declared_variable_no_template_inserts()
    {
        Should.Throw<ArgumentException>(() => Build(AllChannels, ChannelTemplate.Of("Aviso", "{{ nombre }} {{ apellido }}"), Push, Email))
            .Message.ShouldContain("'apellido', which is not declared");
        Should.Throw<ArgumentException>(() => Build(AllChannels, ChannelTemplate.Of("Aviso", "{{ nombre }}"), Push, Email))
            .Message.ShouldContain("no template inserts fecha, motivo_medico, pendientes");
    }

    [Fact]
    public void The_in_app_title_inserts_no_variable_because_it_is_stored_as_a_key()
    {
        Should.Throw<ArgumentException>(() => Build(AllChannels, ChannelTemplate.Of("Aviso de {{ nombre }}", "{{ fecha }} {{ motivo_medico }} {{ pendientes }}"), Push, Email))
            .Message.ShouldContain("in-app title");
    }

    [Fact]
    public void There_is_a_push_template_exactly_when_push_is_a_default_channel_and_an_email_template_when_email_or_push_is()
    {
        // The in-app template inserts every variable, so each definition below breaks only the rule of its templates: without it, it would build (the rule
        // "a declared variable no template inserts" cannot be what refuses it).
        Should.Throw<ArgumentException>(() => Build(AllChannels, InAppWithEverything, push: null, Email))
            .Message.ShouldContain("a push template exists exactly when push is a default channel");
        Should.Throw<ArgumentException>(() => Build([NotificationChannel.InApp, NotificationChannel.Email], InAppWithEverything, Push, Email))
            .Message.ShouldContain("a push template exists exactly when push is a default channel");

        // Push needs the e-mail of its fallback (RF-NOT-001 CA2); e-mail as a default channel needs its template; in-app alone needs neither.
        Should.Throw<ArgumentException>(() => Build([NotificationChannel.InApp, NotificationChannel.Push], InAppWithEverything, Push, email: null))
            .Message.ShouldContain("an e-mail template exists exactly when e-mail or push (its fallback) is a default channel");
        Should.Throw<ArgumentException>(() => Build([NotificationChannel.InApp, NotificationChannel.Email], InAppWithEverything, push: null, email: null))
            .Message.ShouldContain("an e-mail template exists exactly when e-mail or push (its fallback) is a default channel");
        Should.Throw<ArgumentException>(() => Build([NotificationChannel.InApp], InAppWithEverything, push: null, Email))
            .Message.ShouldContain("an e-mail template exists exactly when e-mail or push (its fallback) is a default channel");

        var pushOnly = Build([NotificationChannel.InApp, NotificationChannel.Push], InApp, Push, Email);
        pushOnly.TemplateChannels.Order().ShouldBe([NotificationChannel.InApp, NotificationChannel.Push, NotificationChannel.Email]);

        var inAppOnly = Build([NotificationChannel.InApp], InAppWithEverything, push: null, email: null);
        inAppOnly.TemplateChannels.ShouldBe([NotificationChannel.InApp]);
        inAppOnly.TemplateFor(NotificationChannel.Email).ShouldBeNull();
    }

    [Fact]
    public void Every_event_is_in_app_and_its_default_channels_do_not_repeat()
    {
        Should.Throw<ArgumentException>(() => Build([NotificationChannel.Push, NotificationChannel.Email], InApp, Push, Email));
        Should.Throw<ArgumentException>(() => Build([NotificationChannel.InApp, NotificationChannel.Push, NotificationChannel.Push], InApp, Push, Email));
    }

    [Theory]
    [InlineData("N-7")]
    [InlineData("N07")]
    [InlineData("n-07")]
    [InlineData("")]
    public void The_catalog_id_is_that_of_09(string catalogId)
    {
        Should.Throw<ArgumentException>(() => new NotificationEventDefinition(
            NotificationEventCode.CorrectionProposed, catalogId, isMandatory: false, isCritical: false, [NotificationChannel.InApp], [], ChannelTemplate.Of("Aviso", "Texto"), null, null));
    }

    [Fact]
    public void Two_variables_cannot_share_a_name()
    {
        Should.Throw<ArgumentException>(() => new NotificationEventDefinition(
            NotificationEventCode.CorrectionProposed,
            "N-07",
            isMandatory: false,
            isCritical: false,
            [NotificationChannel.InApp],
            [TemplateVariable.Text("nombre", VariableClassification.Personal), TemplateVariable.Text("nombre", VariableClassification.Sensitive)],
            ChannelTemplate.Of("Aviso", "{{ nombre }}"),
            null,
            null));
    }

    [Fact]
    public void Rendering_needs_a_value_for_every_variable_the_template_inserts_and_the_values_of_the_same_event()
    {
        var definition = Build(AllChannels, InApp, Push, Email);
        var other = Build(AllChannels, InApp, Push, Email);

        Should.Throw<InvalidOperationException>(() => definition.Render(NotificationChannel.InApp, definition.NewValues().Text("nombre", "Lupita")))
            .Message.ShouldContain("'fecha'");
        Should.Throw<InvalidOperationException>(() => definition.Render(NotificationChannel.Email, other.NewValues().Url("enlace", new Uri("https://app.example.mx/n/1"))));

        // The push template inserts nothing, so it renders without values; the personal values set for the in-app text never reach it.
        var values = definition.NewValues().Text("nombre", "Lupita").Text("motivo_medico", "Consulta").Date("fecha", new LocalDate(2026, 11, 12));
        definition.Render(NotificationChannel.Push, values).ShouldBe(new RenderedMessage("Jornada", "Tienes un aviso nuevo"));
    }

    [Fact]
    public void Rendering_a_channel_the_event_never_reaches_is_a_defect()
    {
        var definition = Build([NotificationChannel.InApp], InAppWithEverything, push: null, email: null);

        Should.Throw<InvalidOperationException>(() => definition.Render(NotificationChannel.Push, definition.NewValues()));
    }

    [Fact]
    public void PA_021_10_its_title_key_is_its_code_with_the_version_of_its_in_app_template_from_1()
    {
        // 06 TitleKey (part 21b): a notification of 90 days is read with the version of the template it was written with.
        Build([NotificationChannel.InApp, NotificationChannel.Push], InApp, Push, Email).TitleKey.ShouldBe("CorrectionProposed.v1", "the first version by default");
        Build([NotificationChannel.InApp, NotificationChannel.Push], InApp, Push, Email, templateVersion: 2).TitleKey.ShouldBe("CorrectionProposed.v2");
        Should.Throw<ArgumentOutOfRangeException>(() => Build([NotificationChannel.InApp, NotificationChannel.Push], InApp, Push, Email, templateVersion: 0));
    }

    private static NotificationEventDefinition Build(
        IReadOnlyList<NotificationChannel> channels, ChannelTemplate inApp, ChannelTemplate? push, ChannelTemplate? email, int templateVersion = 1) =>
        new(NotificationEventCode.CorrectionProposed, "N-07", isMandatory: true, isCritical: false, channels, Variables, inApp, push, email, templateVersion);
}
