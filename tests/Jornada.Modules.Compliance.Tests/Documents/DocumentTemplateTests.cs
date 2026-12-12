using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Compliance.Domain.Documents;

namespace Jornada.Modules.Compliance.Tests.Documents;

/// <summary>The variables of a template, the rendering of a published version and the hash of the exact document (RF-ADM-013, NRM-014, RN-161).</summary>
public sealed class DocumentTemplateTests
{
    private static readonly Dictionary<string, string> AgreementValues = new(StringComparer.Ordinal)
    {
        ["razon_social"] = "Comercializadora del Norte, S.A. de C.V.",
        ["metodos_por_modalidad"] = "Presencial: web desde la red de la oficina.",
        ["uso_de_ubicacion"] = "Solo al registrar.",
        ["uso_de_foto"] = "No se toma foto.",
        ["plazo_respuesta_correcciones"] = "5",
        ["plazo_respuesta_resumen"] = "5",
        ["tiempo_de_traslado"] = "No cuenta como jornada.",
        ["conservacion_del_registro"] = "5 años después de la baja",
    };

    [Fact]
    public void RF_ADM_013_a_draft_may_insert_only_the_variables_of_its_kind_of_document()
    {
        DocumentTemplate.Check("De {razon_social}, plazo {plazo_respuesta_correcciones}.", DocumentTemplate.AgreementVariables).ShouldBeEmpty();
        DocumentTemplate.Check("Contacto: {contacto_de_datos}.", DocumentTemplate.AgreementVariables).ShouldBe([TemplateProblem.UnknownVariable]);
        DocumentTemplate.Check("Contacto: {contacto_de_datos}.", DocumentTemplate.PrivacyNoticeVariables).ShouldBeEmpty();
        DocumentTemplate.Check("Plazo: {plazo_respuesta_correcciones}.", DocumentTemplate.PrivacyNoticeVariables).ShouldBe([TemplateProblem.UnknownVariable]);
    }

    [Fact]
    public void An_empty_or_overlong_draft_is_refused()
    {
        DocumentTemplate.Check(" \n\t", DocumentTemplate.AgreementVariables).ShouldBe([TemplateProblem.Empty]);
        DocumentTemplate.Check(new string('a', DocumentTemplate.MaxLength), DocumentTemplate.AgreementVariables).ShouldBeEmpty();
        DocumentTemplate.Check(new string('a', DocumentTemplate.MaxLength + 1), DocumentTemplate.AgreementVariables).ShouldBe([TemplateProblem.TooLong]);
    }

    [Fact]
    public void The_anchor_of_a_section_and_text_between_braces_that_is_not_a_name_are_not_variables()
    {
        DocumentTemplate.Names("## Medio {#medio-electronico} {Razon} {razon-social} { razon_social } {2026} {razon_social}").ShouldBe(["razon_social"]);
        DocumentTemplate.Names("{uso_de_foto} y otra vez {uso_de_foto}").ShouldBe(["uso_de_foto"]);
    }

    [Fact]
    public void NRM_014_publishing_resolves_every_variable_and_hashes_the_exact_text_that_is_read()
    {
        var rendered = DocumentTemplate.Render(Templates.Agreement() + "\nPlazo: {plazo_respuesta_correcciones} días.", AgreementValues);

        rendered.Content.ShouldContain("# Convenio de registro de jornada de Comercializadora del Norte, S.A. de C.V.");
        rendered.Content.ShouldEndWith("Plazo: 5 días.");
        DocumentTemplate.Names(rendered.Content).ShouldBeEmpty();
        rendered.ContentSha256.ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes(rendered.Content)));
        DocumentSections.Check(rendered.Content, DocumentSections.Agreement).IsComplete.ShouldBeTrue("the anchors stay in the published text");
    }

    [Fact]
    public void Two_texts_a_person_cannot_tell_apart_have_the_same_canonical_form_and_hash()
    {
        const string composed = "Conservación del registro\nAcceso del trabajador";
        var decomposedWithCrlfAndBom = "﻿" + composed.Normalize(NormalizationForm.FormD).ReplaceLineEndings("\r\n");

        var one = DocumentTemplate.Render(composed, AgreementValues);
        var other = DocumentTemplate.Render(decomposedWithCrlfAndBom, AgreementValues);

        decomposedWithCrlfAndBom.ShouldNotBe(composed);
        other.Content.ShouldBe(one.Content);
        other.ContentSha256.ShouldBe(one.ContentSha256);
        one.Content.ShouldBe(composed);
    }

    [Fact]
    public void The_canonical_form_touches_nothing_else_so_any_other_change_changes_the_hash()
    {
        var one = DocumentTemplate.Render("Texto con espacio al final \nfin", AgreementValues);
        var other = DocumentTemplate.Render("Texto con espacio al final\nfin", AgreementValues);

        one.Content.ShouldBe("Texto con espacio al final \nfin");
        other.ContentSha256.ShouldNotBe(one.ContentSha256);
    }

    [Fact]
    public void Rendering_without_the_value_of_an_inserted_variable_is_a_defect_of_the_caller()
    {
        var values = new Dictionary<string, string>(AgreementValues, StringComparer.Ordinal);
        values.Remove("tiempo_de_traslado");

        Should.Throw<InvalidOperationException>(() => DocumentTemplate.Render("Traslado: {tiempo_de_traslado}", values))
            .Message.ShouldContain("tiempo_de_traslado");
    }
}
