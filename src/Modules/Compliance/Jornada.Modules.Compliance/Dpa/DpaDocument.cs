using System.Collections.Immutable;
using Jornada.Modules.Compliance.Domain.Documents;

namespace Jornada.Modules.Compliance.Dpa;

/// <summary>
/// The data processing agreement (DPA) between the platform and each tenant (08 §2, PRV-001; Reglamento de la LFPDPPP arts. 50 to 55). It is a document of
/// the platform, not of the tenant, so it is versioned with the code: a new text is a new <see cref="Version"/>, and the hash of a version never changes
/// (<c>DpaDocumentTests</c> pins it). The tenant accepts the exact text: the canonical form of 20a (LF, NFC, no BOM) and its SHA-256, as the agreement.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-020, note: "Texto del DPA"): the text is a structure with the clauses 08 §2 lists, marked "pendiente de revisión legal"; the lawyer
/// writes the final one (PA-02), which will be a new version.
/// </remarks>
internal static class DpaDocument
{
    /// <summary>The version in force (06 ENT-DpaAcceptance <c>DpaVersion</c>, vc(16)).</summary>
    public const string Version = "2026-12";

    /// <summary>The text of <see cref="Version"/>, in canonical form.</summary>
    public static string Content { get; } = DocumentTemplate.Canonical(Text);

    /// <summary>SHA-256 of <see cref="Content"/>: the evidence of the exact text accepted (PRV-001).</summary>
    public static ImmutableArray<byte> ContentSha256 { get; } = [.. DocumentTemplate.Sha256(Content)];

    private const string Text = """
        # Contrato de encargo del tratamiento de datos personales

        > **Pendiente de revisión legal (PA-02).** Esta versión ordena las cláusulas que pide el Reglamento de la LFPDPPP (arts. 50 a 55). El texto
        > definitivo lo redacta un abogado y se publicará como una versión nueva, que el tenant deberá aceptar otra vez.

        ## 1. Partes y objeto

        El **responsable** es el tenant que acepta este contrato, por cada razón social que registra. El **encargado** es Jornada, que trata los datos
        personales de las personas trabajadoras solo para prestar el servicio de registro electrónico de la jornada.

        ## 2. Finalidades e instrucciones

        Jornada trata los datos solo para las finalidades del servicio y conforme a las instrucciones documentadas del responsable, que son la
        configuración del tenant en la plataforma. No los usa para fines propios ni distintos.

        ## 3. Categorías de datos y de titulares

        Datos de identificación y laborales de las personas trabajadoras, los registros de su jornada y la evidencia de cada registro, según la
        configuración del responsable.

        ## 4. Prohibición de uso secundario y de transferencias

        Jornada no transfiere los datos ni los comunica a terceros, salvo a los subencargados de la cláusula 7 o por mandato de autoridad competente.

        ## 5. Medidas de seguridad

        Jornada aplica las medidas de seguridad administrativas, técnicas y físicas del anexo de seguridad.

        ## 6. Confidencialidad

        Las personas que tratan los datos por cuenta de Jornada guardan confidencialidad, incluso después de terminada su relación con Jornada.

        ## 7. Subencargados

        El responsable autoriza a Microsoft (Azure) como subencargado del cómputo en la nube y a los demás subencargados del inventario publicado.
        Jornada avisa con 30 días de anticipación cualquier cambio, y el responsable puede oponerse.

        ## 8. Ubicación de los datos

        Los datos en reposo se guardan en México, salvo la excepción del correo que se declara en el inventario de residencia.

        ## 9. Derechos ARCO y evaluación de impacto

        Jornada asiste al responsable en la atención de las solicitudes ARCO y en las evaluaciones de impacto.

        ## 10. Vulneraciones de seguridad

        Jornada notifica al responsable cualquier vulneración de seguridad que afecte sus datos en un plazo no mayor de 24 horas desde que la conoce.

        ## 11. Auditoría

        Jornada entrega informes o responde cuestionarios de cumplimiento; una auditoría en sitio se acuerda con su costo.

        ## 12. Devolución y supresión

        Al terminar el servicio, Jornada devuelve los datos al responsable y los suprime en los plazos de conservación aplicables, con constancia.

        ## 13. Responsabilidad y legislación aplicable

        Cada parte responde de sus obligaciones conforme al art. 53 del Reglamento. Este contrato se rige por las leyes de los Estados Unidos Mexicanos.
        """;
}
