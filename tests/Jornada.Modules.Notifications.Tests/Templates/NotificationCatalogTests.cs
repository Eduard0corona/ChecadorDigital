using System.Text.RegularExpressions;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using NodaTime;

namespace Jornada.Modules.Notifications.Tests.Templates;

/// <summary>
/// The es-MX catalog of the events of F1 (BLK-F1-021 and N-29 of BLK-F1-032; 09 §7.2) and the contract test of TST-075 over every template: no push or
/// e-mail template uses a <c>Personal</c> or <c>Sensitive</c> variable (D22, D26, PRV-029, ADR-013).
/// </summary>
public sealed partial class NotificationCatalogTests
{
    private static readonly Uri NotificationLink = new("https://app.example.mx/notificaciones/0193f3aa-0000-7000-8000-000000000001");

    public static TheoryData<string> Events => [.. NotificationCatalog.All.Select(static definition => definition.EventCode)];

    [Fact]
    [Trait("TST", "TST-075")]
    [Trait("PRV", "PRV-029")]
    public void TST_075_no_push_or_email_template_of_the_catalog_uses_a_personal_or_sensitive_variable()
    {
        var checkedTemplates = 0;
        foreach (var definition in NotificationCatalog.All)
        {
            var declared = definition.Variables.ToDictionary(static variable => variable.Name, StringComparer.Ordinal);
            foreach (var channel in new[] { NotificationChannel.Push, NotificationChannel.Email })
            {
                if (definition.TemplateFor(channel) is not { } template)
                {
                    continue;
                }

                // The set of variables a text reads is exactly its {{ }} tokens (TemplateText); read them from the source again, not from the parser.
                var read = Token().Matches(template.Title.Source + "\n" + template.Body.Source).Select(static match => match.Groups["name"].Value).ToList();
                read.ShouldBe([.. template.VariableNames], ignoreOrder: true, $"{definition.CatalogId} {channel}");
                foreach (var name in read)
                {
                    declared.ShouldContainKey(name, $"{definition.CatalogId} {channel} reads an undeclared variable");
                    declared[name].Classification.ShouldBe(VariableClassification.Public, $"{definition.CatalogId} {channel} reads '{name}' (D22, D26, PRV-029)");
                }

                checkedTemplates++;
            }
        }

        // N-07, N-08, N-10, both N-12, N-14, N-24 and N-25 have push and e-mail (fallback); N-09, N-29 and N-35 have e-mail only.
        checkedTemplates.ShouldBe(19);
    }

    [Theory]
    [Trait("TST", "TST-075")]
    [MemberData(nameof(Events))]
    public void TST_075_a_push_and_an_email_never_carry_a_personal_value_even_when_every_variable_has_one(string eventCode)
    {
        var definition = NotificationCatalog.For(Enum.Parse<NotificationEventCode>(eventCode));
        var (values, personalValues) = SampleValues(definition);

        foreach (var channel in definition.TemplateChannels.Where(static channel => channel != NotificationChannel.InApp))
        {
            var message = definition.Render(channel, values);
            foreach (var personal in personalValues)
            {
                message.Title.ShouldNotContain(personal, Case.Sensitive, $"{definition.CatalogId} {channel}");
                message.Body.ShouldNotContain(personal, Case.Sensitive, $"{definition.CatalogId} {channel}");
            }
        }

        // The in-app text, kept in Mexico, does carry them: the values were really set.
        var inApp = definition.Render(NotificationChannel.InApp, values);
        foreach (var personal in personalValues)
        {
            inApp.Body.ShouldContain(personal, Case.Sensitive, definition.CatalogId);
        }
    }

    [Theory]
    [Trait("TST", "TST-075")]
    [MemberData(nameof(Events))]
    public void TST_075_the_fixed_text_of_a_push_or_email_has_no_hour_date_or_address(string eventCode)
    {
        var definition = NotificationCatalog.For(Enum.Parse<NotificationEventCode>(eventCode));
        foreach (var channel in definition.TemplateChannels.Where(static channel => channel != NotificationChannel.InApp))
        {
            var template = definition.TemplateFor(channel)!;
            foreach (var text in new[] { template.Title.LiteralText, template.Body.LiteralText })
            {
                Detail().IsMatch(text).ShouldBeFalse($"{definition.CatalogId} {channel}: '{text}'");
            }
        }
    }

    [Theory]
    [InlineData(nameof(NotificationEventCode.CorrectionProposed), "N-07", true, "Push, InApp, Email", "Tienes una corrección por revisar")]
    [InlineData(nameof(NotificationEventCode.CorrectionReminder), "N-08", true, "Push, InApp", "Un cambio en tu registro vence pronto")]
    [InlineData(nameof(NotificationEventCode.CorrectionResponded), "N-09", false, "InApp, Email", "Hay respuesta a una corrección")]
    [InlineData(nameof(NotificationEventCode.CorrectionEmployerResolved), "N-10", true, "Push, InApp, Email", "Hay una actualización en tu registro")]
    [InlineData(nameof(NotificationEventCode.PunchReviewed), "N-12", false, "Push, InApp", "Tu registro fue revisado")]
    [InlineData(nameof(NotificationEventCode.PunchInvalidated), "N-12", false, "Push, InApp", "Tu registro fue revisado")]
    [InlineData(nameof(NotificationEventCode.MissingPunchDetected), "N-14", false, "Push, InApp", "Te falta un registro")]
    [InlineData(nameof(NotificationEventCode.MissingPunchEscalated), "N-14", false, "InApp", "Registro faltante sin corregir")]
    [InlineData(nameof(NotificationEventCode.TimesheetReady), "N-24", true, "Push, InApp", "Tu resumen semanal está listo")]
    [InlineData(nameof(NotificationEventCode.AgreementPending), "N-25", true, "Push, InApp", "Tu empresa tiene un documento para ti")]
    [InlineData(nameof(NotificationEventCode.ExportReady), "N-29", false, "InApp, Email", "Tu archivo está listo")]
    [InlineData(nameof(NotificationEventCode.TimesheetObjectionCaseOpened), "N-35", true, "InApp, Email", "Tienes un caso nuevo por revisar")]
    public void Each_event_has_the_channels_the_mandatory_flag_and_the_generic_text_of_09(
        string eventCode, string catalogId, bool mandatory, string channels, string genericText)
    {
        var definition = NotificationCatalog.For(Enum.Parse<NotificationEventCode>(eventCode));

        definition.CatalogId.ShouldBe(catalogId);
        definition.EventCode.ShouldBe(eventCode);
        definition.IsMandatory.ShouldBe(mandatory);
        definition.IsCritical.ShouldBeFalse("09 §7.2 marks every event of F1 as Diferible");
        string.Join(", ", definition.DefaultChannels).ShouldBe(channels);

        var values = SampleValues(definition).Values;
        if (definition.TemplateFor(NotificationChannel.Push) is not null)
        {
            definition.Render(NotificationChannel.Push, values).ShouldBe(new RenderedMessage(NotificationCatalog.PushTitle, genericText));
        }

        if (definition.TemplateFor(NotificationChannel.Email) is null)
        {
            // Only in-app (the escalated N-14, D59): its generic text is its in-app title, which carries no variable.
            definition.Render(NotificationChannel.InApp, values).Title.ShouldBe(genericText);
            return;
        }

        var email = definition.Render(NotificationChannel.Email, values);
        email.Title.ShouldBe(genericText);
        email.Body.ShouldBe(
            $"Hola:\n\n{genericText}. Para ver el detalle, inicia sesión en Jornada:\n{NotificationLink.AbsoluteUri}\n\n"
            + "Por tu privacidad, este correo no incluye datos de tu registro.");
    }

    [Fact]
    public void The_catalog_has_each_event_of_F1_once_in_the_order_of_09()
    {
        // The escalated N-14 (D59) is an event of its own after the N-14 of the worker: the same row of 09 §7.2, another recipient and another text. The
        // invalidated N-12 (RF-MAR-012 CA2, PA-027-20) is an event of its own after the validated one: the same row and recipient, another text.
        NotificationCatalog.All.Select(static definition => definition.Code).ShouldBe(Enum.GetValues<NotificationEventCode>());
        NotificationCatalog.All.Select(static definition => definition.CatalogId)
            .ShouldBe(["N-07", "N-08", "N-09", "N-10", "N-12", "N-12", "N-14", "N-14", "N-24", "N-25", "N-29", "N-35"]);
        NotificationCatalog.All.Select(static definition => definition.EventCode).ShouldBeUnique();
    }

    [Theory]
    [InlineData("ClockIn", "Una persona a tu cargo no registró su entrada del jue 12/11 y sigue sin corregirse. Revisa su jornada para proponer la corrección.")]
    [InlineData("ClockOut", "Una persona a tu cargo no registró su salida del jue 12/11 y sigue sin corregirse. Revisa su jornada para proponer la corrección.")]
    [InlineData("BreakStart", "Una persona a tu cargo no registró su inicio de pausa del jue 12/11 y sigue sin corregirse. Revisa su jornada para proponer la corrección.")]
    [InlineData("BreakEnd", "Una persona a tu cargo no registró su regreso de pausa del jue 12/11 y sigue sin corregirse. Revisa su jornada para proponer la corrección.")]
    public void The_escalated_missing_punch_names_its_type_and_its_workday_and_not_the_worker_only_in_app(string kind, string expected)
    {
        var definition = NotificationCatalog.MissingPunchEscalated;
        var values = definition.NewValues().Choice("tipo_registro", kind).Date("fecha_jornada", new LocalDate(2026, 11, 12));

        definition.Render(NotificationChannel.InApp, values).ShouldBe(new RenderedMessage("Registro faltante sin corregir", expected));
        definition.DefaultChannels.ShouldBe([NotificationChannel.InApp]);
        definition.TemplateChannels.ShouldBe([NotificationChannel.InApp]);
        definition.TemplateFor(NotificationChannel.Push).ShouldBeNull("D59: by web");
        definition.TemplateFor(NotificationChannel.Email).ShouldBeNull("D59: by web");

        // Only the type and the date, both personal: no name, no number of employee, no link variable (the link is the deep link of the notification).
        definition.Variables.Select(static variable => (variable.Name, variable.Classification))
            .ShouldBe([("tipo_registro", VariableClassification.Personal), ("fecha_jornada", VariableClassification.Personal)], ignoreOrder: true);
        definition.IsMandatory.ShouldBeFalse();
        definition.IsCritical.ShouldBeFalse();
    }

    [Fact]
    public void The_in_app_texts_carry_the_detail_the_events_have()
    {
        var workday = new LocalDate(2026, 11, 12);

        Render(NotificationCatalog.CorrectionProposed, v => v.Date("fecha_jornada", workday))
            .ShouldBe(new RenderedMessage("Corrección por revisar", "Hay un cambio propuesto en tu registro del jue 12/11. Revísalo y responde si estás de acuerdo."));
        Render(NotificationCatalog.CorrectionReminder, v => v.Date("fecha_jornada", workday).Date("fecha_limite", new LocalDate(2026, 11, 17)))
            .ShouldBe(new RenderedMessage("Corrección por vencer", "El cambio propuesto en tu registro del jue 12/11 vence pronto. Responde a más tardar el mar 17/11."));
        Render(NotificationCatalog.CorrectionEmployerResolved, v => v.Date("fecha_jornada", workday)).Body
            .ShouldBe("Se aplicó un cambio en tu registro del jue 12/11 sin tu acuerdo. Queda marcado como en disputa y el motivo está en el detalle.");
        Render(NotificationCatalog.PunchReviewed, static _ => { })
            .ShouldBe(new RenderedMessage("Registro revisado", "Uno de tus registros fue revisado y quedó como válido."));
        Render(NotificationCatalog.PunchInvalidated, static _ => { }).ShouldBe(new RenderedMessage(
            "Registro revisado",
            "Uno de tus registros que estaba en revisión quedó como invalidado: ya no cuenta en tu jornada y su comprobante se conserva con ese estado."));
        Render(NotificationCatalog.AgreementPending, static _ => { }).Body
            .ShouldBe("Tu empresa tiene un convenio de registro de jornada pendiente de tu respuesta. Revísalo y responde.");
    }

    [Theory]
    [InlineData("Accepted", "La persona aceptó el cambio que propusiste para su registro del jue 12/11.")]
    [InlineData("Rejected", "La persona no aceptó el cambio que propusiste para su registro del jue 12/11.")]
    [InlineData("NoResponse", "La persona no respondió al cambio que propusiste para su registro del jue 12/11.")]
    public void The_answer_to_a_proposal_reads_as_a_sentence_for_each_status(string status, string expected)
    {
        Render(NotificationCatalog.CorrectionResponded, v => v.Choice("respuesta", status).Date("fecha_jornada", new LocalDate(2026, 11, 12))).Body.ShouldBe(expected);
    }

    [Theory]
    [InlineData("ClockIn", "No registraste tu entrada del jue 12/11. Puedes solicitar la corrección desde el detalle.")]
    [InlineData("ClockOut", "No registraste tu salida del jue 12/11. Puedes solicitar la corrección desde el detalle.")]
    [InlineData("BreakStart", "No registraste tu inicio de pausa del jue 12/11. Puedes solicitar la corrección desde el detalle.")]
    [InlineData("BreakEnd", "No registraste tu regreso de pausa del jue 12/11. Puedes solicitar la corrección desde el detalle.")]
    public void The_missing_punch_names_its_type_and_its_workday_only_in_app(string kind, string expected)
    {
        var definition = NotificationCatalog.MissingPunchDetected;
        var values = definition.NewValues().Choice("tipo_registro", kind).Date("fecha_jornada", new LocalDate(2026, 11, 12)).Url("enlace", NotificationLink);

        definition.Render(NotificationChannel.InApp, values).ShouldBe(new RenderedMessage("Te falta un registro", expected));
        definition.Render(NotificationChannel.Push, values).ShouldBe(new RenderedMessage("Jornada", "Te falta un registro"));
    }

    [Fact]
    public void The_choices_cover_the_members_of_the_enumerations_of_the_events_they_come_from()
    {
        // MissingPunchKind of MissingPunchDetectedV1 and MissingPunchEscalatedV1 (four members) and the answers of the worker in CorrectionStatusCode of CorrectionRespondedV1.
        NotificationCatalog.MissingPunchDetected.Variables.Single(static v => v.Name == "tipo_registro").Choices.Keys
            .ShouldBe(["ClockIn", "ClockOut", "BreakStart", "BreakEnd"], ignoreOrder: true);
        NotificationCatalog.MissingPunchEscalated.Variables.Single(static v => v.Name == "tipo_registro").Choices.Keys
            .ShouldBe(Enum.GetNames<Jornada.Modules.Attendance.Contracts.IntegrationEvents.MissingPunchKind>(), ignoreOrder: true);
        NotificationCatalog.CorrectionResponded.Variables.Single(static v => v.Name == "respuesta").Choices.Keys
            .ShouldBe(["Accepted", "Rejected", "NoResponse"], ignoreOrder: true);

        // ExportJobKind of ExportCompletedV1: only the two kinds whose generation exists (BLK-F1-029, BLK-F1-032 part 32i-1); the others get their label
        // with their block.
        NotificationCatalog.ExportReady.Variables.Single(static v => v.Name == "tipo_archivo").Choices.Keys.ShouldBe(["Authority", "Report"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("Authority", "Ya puedes descargar tu exportación para la autoridad. El enlace de descarga caduca en 24 h; puedes generar otro mientras el archivo exista.")]
    [InlineData("Report", "Ya puedes descargar tu reporte. El enlace de descarga caduca en 24 h; puedes generar otro mientras el archivo exista.")]
    public void N29_a_ready_file_names_its_kind_only_in_app_and_the_email_is_generic(string kind, string expected)
    {
        var definition = NotificationCatalog.ExportReady;
        var values = definition.NewValues().Choice("tipo_archivo", kind).Url("enlace", NotificationLink);

        definition.Render(NotificationChannel.InApp, values).ShouldBe(new RenderedMessage("Archivo listo", expected));
        definition.TemplateFor(NotificationChannel.Push).ShouldBeNull("09 §7.2 N-29: in-app and e-mail, no push");
        var email = definition.Render(NotificationChannel.Email, values);
        email.Title.ShouldBe("Tu archivo está listo");
        email.Body.ShouldNotContain("autoridad", Case.Insensitive);
        email.Body.ShouldNotContain("reporte", Case.Insensitive);
        definition.Variables.Single(static v => v.Name == "tipo_archivo").Classification.ShouldBe(VariableClassification.Personal);
    }

    [Theory]
    [InlineData("Payroll")]
    [InlineData("EmployeeCertificate")]
    [InlineData("ArcoAccess")]
    [InlineData("TenantOffboarding")]
    public void N29_a_kind_of_export_without_a_label_writes_nothing(string kind)
    {
        // A kind whose generation does not exist yet has no text: the values refuse it instead of writing a notice the catalog cannot say.
        Should.Throw<ArgumentException>(() => NotificationCatalog.ExportReady.NewValues().Choice("tipo_archivo", kind));
    }

    [Fact]
    public void N24_and_N35_name_the_week_only_in_app_and_their_push_and_email_are_generic()
    {
        // BLK-F1-028 part 28h-1: the first and the last date of the week the event carries, with their weekday; never the term, a name or the objected dates.
        var weekStart = new LocalDate(2026, 11, 2);
        TemplateValues Week(NotificationEventDefinition definition) =>
            definition.NewValues().Date("semana_inicio", weekStart).Date("semana_fin", weekStart.PlusDays(6)).Url("enlace", NotificationLink);

        var ready = NotificationCatalog.TimesheetReady;
        ready.Render(NotificationChannel.InApp, Week(ready)).ShouldBe(new RenderedMessage(
            "Resumen semanal listo",
            "Tu resumen de la semana del lun 02/11 al dom 08/11 está listo. Revísalo y responde si estás de acuerdo; el plazo para responder está en el detalle."));
        ready.Render(NotificationChannel.Push, Week(ready)).ShouldBe(new RenderedMessage("Jornada", "Tu resumen semanal está listo"));

        var opened = NotificationCatalog.TimesheetObjectionCaseOpened;
        opened.Render(NotificationChannel.InApp, Week(opened)).ShouldBe(new RenderedMessage(
            "Caso de objeción por revisar",
            "Una persona a tu cargo objetó días de su resumen de la semana del lun 02/11 al dom 08/11. Revisa el caso para resolverlo."));
        opened.TemplateFor(NotificationChannel.Push).ShouldBeNull("09 §7.2 N-35: in-app and e-mail, no push");

        foreach (var definition in new[] { ready, opened })
        {
            definition.Variables.Where(static v => v.Name != "enlace").Select(static v => (v.Name, v.Classification))
                .ShouldBe([("semana_inicio", VariableClassification.Personal), ("semana_fin", VariableClassification.Personal)], ignoreOrder: true);
            var email = definition.Render(NotificationChannel.Email, Week(definition));
            (email.Title + email.Body).ShouldNotContain("02/11");
            (email.Title + email.Body).ShouldNotContain("08/11");
        }
    }

    private static RenderedMessage Render(NotificationEventDefinition definition, Action<TemplateValues> set)
    {
        var values = definition.NewValues();
        set(values);
        if (definition.Variables.Any(static variable => variable.Name == "enlace"))
        {
            values.Url("enlace", NotificationLink);
        }

        return definition.Render(NotificationChannel.InApp, values);
    }

    /// <summary>A value for every variable of the event; each personal or sensitive text is a marker that must never reach a push or an e-mail.</summary>
    private static (TemplateValues Values, IReadOnlyList<string> PersonalValues) SampleValues(NotificationEventDefinition definition)
    {
        var values = definition.NewValues();
        var personal = new List<string>();
        foreach (var variable in definition.Variables)
        {
            switch (variable.Kind)
            {
                case VariableKind.Text:
                    values.Text(variable.Name, $"MARCADOR-{variable.Name}");
                    break;
                case VariableKind.Date:
                    values.Date(variable.Name, new LocalDate(2026, 11, 12));
                    break;
                case VariableKind.Count:
                    values.Count(variable.Name, 7);
                    break;
                case VariableKind.Choice:
                    values.Choice(variable.Name, variable.Choices.Keys.First());
                    break;
                case VariableKind.Url:
                    values.Url(variable.Name, NotificationLink);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown kind {variable.Kind}.");
            }

            if (variable.Classification != VariableClassification.Public)
            {
                values.TryGetWritten(variable.Name, out var written).ShouldBeTrue();
                personal.Add(written);
            }
        }

        return (values, personal);
    }

    /// <summary>A variable token, read independently of the parser.</summary>
    [GeneratedRegex(@"\{\{\s*(?<name>[^{}\s]+)\s*\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Token();

    /// <summary>An hour (08:57), a date (12/11), a number or an e-mail address in the fixed text of a push or an e-mail (05 §10.1).</summary>
    [GeneratedRegex(@"[0-9]|@", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Detail();
}
