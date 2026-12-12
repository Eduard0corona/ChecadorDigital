using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;

namespace Jornada.Modules.Compliance.Tests.Documents;

/// <summary>The mandatory sections of the agreement (NRM-015) and the full privacy notice (PRV-004), and the conditions to publish them (PRV-036).</summary>
public sealed class DocumentSectionsTests
{
    [Fact]
    public void NRM_015_an_agreement_with_its_nine_sections_can_be_published()
    {
        var checklist = DocumentSections.Check(Templates.Agreement(), DocumentSections.Agreement);

        checklist.Present.ShouldBe(Templates.AgreementKeys);
        checklist.Missing.ShouldBeEmpty();
        checklist.IsComplete.ShouldBeTrue();
        DocumentPublication.Agreement(Templates.Agreement()).ShouldBe(PublicationRefusal.None);
    }

    [Theory]
    [InlineData("medio-electronico")]
    [InlineData("datos-registrados")]
    [InlineData("registro-por-modalidad")]
    [InlineData("errores-y-omisiones")]
    [InlineData("validacion-de-correcciones")]
    [InlineData("conservacion")]
    [InlineData("acceso-del-trabajador")]
    [InlineData("efectos-probatorios")]
    [InlineData("confirmacion-periodica")]
    public void NRM_015_TST_069_an_agreement_without_one_of_its_sections_cannot_be_published(string missing)
    {
        var checklist = DocumentSections.Check(Templates.Agreement(without: missing), DocumentSections.Agreement);

        checklist.Missing.ShouldBe([missing]);
        checklist.Present.ShouldBe(Templates.AgreementKeys.Where(key => key != missing));
        checklist.IsComplete.ShouldBeFalse();
        DocumentPublication.Agreement(Templates.Agreement(without: missing)).ShouldBe(PublicationRefusal.MissingSections);
    }

    [Fact]
    public void A_section_with_only_its_heading_does_not_count()
    {
        var document = Templates.Agreement().Replace("Contenido de la sección conservacion.", "   ", StringComparison.Ordinal);

        DocumentSections.Check(document, DocumentSections.Agreement).Missing.ShouldBe(["conservacion"]);
    }

    [Fact]
    public void A_section_counts_by_its_anchor_on_a_heading_of_level_2_and_its_text_may_be_in_a_subsection()
    {
        const string document = """
            # Convenio

            ### Medio electrónico {#medio-electronico}

            Un encabezado de nivel 3 no abre una sección obligatoria.

            ## Datos que se registran {#datos-registrados}

            ### Al registrar tu entrada

            Hora y tipo.

            ## Conservación

            Un encabezado sin ancla no es ninguna sección {#conservacion}.
            """;

        var checklist = DocumentSections.Check(document, DocumentSections.Agreement);

        checklist.Present.ShouldBe(["datos-registrados"]);
        checklist.Missing.ShouldContain("medio-electronico");
        checklist.Missing.ShouldContain("conservacion");
    }

    [Fact]
    public void A_heading_inside_a_block_of_code_is_text_and_neither_opens_nor_closes_a_section()
    {
        const string document = """
            ## Medio electrónico {#medio-electronico}

            ```
            ## Datos que se registran {#datos-registrados}
            ```

            ## Conservación {#conservacion}
            """;

        var checklist = DocumentSections.Check(document, DocumentSections.Agreement);

        checklist.Present.ShouldBe(["medio-electronico"]);
        checklist.Missing.ShouldContain("datos-registrados");
        checklist.Missing.ShouldContain("conservacion");
    }

    [Fact]
    public void Sections_are_detected_with_any_line_ending_and_with_closing_hashes()
    {
        var document = Templates.Agreement().Replace("{#conservacion}", "{#conservacion} ##", StringComparison.Ordinal).ReplaceLineEndings("\r\n");

        DocumentSections.Check(document, DocumentSections.Agreement).IsComplete.ShouldBeTrue();
    }

    [Theory]
    [InlineData("responsable")]
    [InlineData("finalidades")]
    [InlineData("limitar-uso")]
    [InlineData("derechos-arco")]
    [InlineData("transferencias")]
    [InlineData("cambios-al-aviso")]
    public void PRV_004_a_full_notice_without_one_of_the_fractions_of_art_15_cannot_be_published(string missing)
    {
        DocumentSections.Check(Templates.FullNotice(), DocumentSections.FullPrivacyNotice).IsComplete.ShouldBeTrue();
        DocumentSections.Check(Templates.FullNotice(without: missing), DocumentSections.FullPrivacyNotice).Missing.ShouldBe([missing]);
        DocumentPublication.PrivacyNotice(PrivacyNoticeKind.Full, Templates.FullNotice(without: missing), hasDataContact: true)
            .ShouldBe(PublicationRefusal.MissingSections);
    }

    [Fact]
    public void PRV_036_a_notice_without_the_data_contact_of_its_employer_cannot_be_published()
    {
        DocumentPublication.PrivacyNotice(PrivacyNoticeKind.Full, Templates.FullNotice(), hasDataContact: false).ShouldBe(PublicationRefusal.MissingDataContact);
        DocumentPublication.PrivacyNotice(PrivacyNoticeKind.Simplified, "Cómo usamos tus datos.", hasDataContact: false)
            .ShouldBe(PublicationRefusal.MissingDataContact);
        DocumentPublication.PrivacyNotice(PrivacyNoticeKind.Full, Templates.FullNotice(), hasDataContact: true).ShouldBe(PublicationRefusal.None);
        DocumentPublication.PrivacyNotice(PrivacyNoticeKind.Simplified, "Cómo usamos tus datos.", hasDataContact: true).ShouldBe(PublicationRefusal.None);
    }
}
