using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;

namespace Jornada.Modules.Compliance.Tests.Privacy;

/// <summary>The drafts the product generates for a new privacy notice (PRV-004, PRV-005, PRV-036; BLK-F1-020 part 20e).</summary>
public sealed class PrivacyNoticeTemplatesTests
{
    [Fact]
    public void PRV_004_the_generated_full_notice_has_the_six_sections_of_art_15_and_only_the_variables_of_a_notice()
    {
        var full = PrivacyNoticeTemplates.For(PrivacyNoticeKind.Full);

        DocumentTemplate.Check(full, DocumentTemplate.PrivacyNoticeVariables).ShouldBeEmpty();
        var sections = DocumentSections.Check(full, DocumentSections.FullPrivacyNotice);
        sections.IsComplete.ShouldBeTrue();
        sections.Present.ShouldBe(DocumentSections.FullPrivacyNotice.Select(static section => section.Key));
        full.ShouldBe(DocumentTemplate.Canonical(full), "the generated draft is saved canonical, as any other");
    }

    [Fact]
    public void PRV_004_the_generated_full_notice_lists_the_location_of_the_data_in_Mexico_with_the_exception_of_the_mail_in_its_transfers_section()
    {
        var full = PrivacyNoticeTemplates.For(PrivacyNoticeKind.Full);
        var transfers = full.IndexOf("## Transferencias de datos {#transferencias}", StringComparison.Ordinal);
        var changes = full.IndexOf("## Procedimiento para comunicar cambios al aviso {#cambios-al-aviso}", StringComparison.Ordinal);
        transfers.ShouldBeGreaterThan(0);
        changes.ShouldBeGreaterThan(transfers);

        var section = full[transfers..changes];
        // 08 PRV-004, E: "lista la ubicación de los datos"; D12 and D22: at rest only in Mexico; D42: the mail, the only exception, declared in the notice.
        section.ShouldContain("Tus datos se almacenan en México, en la región Mexico Central de Microsoft Azure, y no se replican fuera del país.");
        section.ShouldContain("La única excepción es el correo electrónico");
        section.ShouldContain("conserva en Estados Unidos la dirección del remitente");
        // D22: push and SMS are transit with minimal content, also declared in the notice.
        section.ShouldContain("las notificaciones y los SMS solo pasan por sus proveedores, sin guardarse fuera de México");
        DocumentTemplate.Names(section).ShouldBe(["subencargados"], "the location is a fact of the product, not a part the administrator must write");
    }

    [Fact]
    public void PRV_036_both_generated_notices_name_the_data_contact_and_the_parts_without_a_source_keep_them_from_being_published_as_they_are()
    {
        foreach (var kind in Enum.GetValues<PrivacyNoticeKind>())
        {
            var names = DocumentTemplate.Names(PrivacyNoticeTemplates.For(kind));
            names.ShouldContain("razon_social");
            names.ShouldContain("contacto_de_datos");
            names.ShouldContain("datos_por_metodo", $"{kind}: the data by method comes from the configuration the administrator must write");
        }

        DocumentTemplate.Check(PrivacyNoticeTemplates.For(PrivacyNoticeKind.Simplified), DocumentTemplate.PrivacyNoticeVariables).ShouldBeEmpty();
        DocumentTemplate.Names(PrivacyNoticeTemplates.For(PrivacyNoticeKind.Full))
            .ShouldBe(["razon_social", "domicilio_responsable", "contacto_de_datos", "datos_por_metodo", "retencion_foto_dias", "subencargados"]);
    }
}
