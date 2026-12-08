using Jornada.Modules.Compliance.Domain.Documents;

namespace Jornada.Modules.Compliance.Domain.Privacy;

/// <summary>
/// The drafts the product generates for a new privacy notice (PRV-004: "genera un aviso integral editable con los elementos del art. 15"): the full notice
/// with its six sections in the order of <see cref="DocumentSections.FullPrivacyNotice"/>, and the simplified one shown before any capture (PRV-005).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 20e): the text is a template, not legal advice (PA-02; the legal text is outside BLK-F1-020). It inserts the variables of
/// <see cref="DocumentTemplate.PrivacyNoticeVariables"/> where the configuration of the tenant goes. Those that have no source yet (the data by method, the
/// days of the photo, the subprocessors, the address of the responsible) keep the draft from being published until the administrator writes that text, so a
/// notice is never published with a part the product would have to invent.
/// </para>
/// <para>
/// The location of the data (PRV-004: "lista la ubicación de los datos") is fixed text, because it is a fact of the product and not of the tenant: everything
/// at rest in Azure Mexico Central (D12, D22), with the only exception of the mail, whose metadata stay in the United States (D42), and push and SMS as transit
/// with minimal content (D22). D22 and D42 ask for both to be declared in the notice.
/// </para>
/// </remarks>
internal static class PrivacyNoticeTemplates
{
    /// <summary>The full notice of art. 15 LFPDPPP.</summary>
    public const string Full = """
        # Aviso de privacidad integral

        ## Identidad y domicilio del responsable {#responsable}

        {razon_social}, con domicilio en {domicilio_responsable}, es responsable del tratamiento de tus datos personales. Para cualquier asunto sobre tus datos, comunícate con {contacto_de_datos}.

        ## Finalidades del tratamiento {#finalidades}

        Tratamos tus datos para llevar el registro de tu jornada de trabajo y para administrar tu asistencia, tus incidencias y tu nómina. Los datos que se registran son: {datos_por_metodo}. La foto de evidencia se conserva {retencion_foto_dias} días.

        ## Opciones para limitar el uso o la divulgación {#limitar-uso}

        Puedes pedir que se limite el uso o la divulgación de tus datos escribiendo a {contacto_de_datos}. Los consentimientos opcionales se otorgan y se revocan desde la aplicación.

        ## Medios para ejercer los derechos ARCO {#derechos-arco}

        Puedes acceder a tus datos, rectificarlos, cancelarlos u oponerte a su tratamiento con una solicitud a {contacto_de_datos}, que te responderá en los plazos que señala la ley.

        ## Transferencias de datos {#transferencias}

        Tus datos se guardan con estos encargados: {subencargados}. No se transfieren a terceros sin tu consentimiento, salvo en los casos que permite la ley.

        Tus datos se almacenan en México, en la región Mexico Central de Microsoft Azure, y no se replican fuera del país. La única excepción es el correo electrónico: el servicio de correo de Microsoft (Azure Communication Services) conserva en Estados Unidos la dirección del remitente, por un tiempo las direcciones de destinatarios cuyos correos rebotan y datos de diagnóstico del servicio. Los correos, las notificaciones y los mensajes SMS no llevan detalles de tu jornada; las notificaciones y los SMS solo pasan por sus proveedores, sin guardarse fuera de México.

        ## Procedimiento para comunicar cambios al aviso {#cambios-al-aviso}

        Cualquier cambio a este aviso se publica en la aplicación. Si el cambio es sustancial, se te mostrará de nuevo antes de tu siguiente registro.

        """;

    /// <summary>The simplified notice, which the screen shows with the link to the full one (UX-002).</summary>
    public const string Simplified = """
        # Aviso de privacidad simplificado

        {razon_social} trata tus datos personales para llevar el registro de tu jornada de trabajo. Los datos que se registran son: {datos_por_metodo}.

        Para limitar su uso o ejercer tus derechos ARCO, comunícate con {contacto_de_datos}. Consulta el aviso de privacidad integral para conocer todos los detalles.

        """;

    /// <summary>The generated draft of <paramref name="kind"/>, canonical (<see cref="DocumentTemplate.Canonical"/>).</summary>
    /// <param name="kind">Which text.</param>
    public static string For(PrivacyNoticeKind kind) => DocumentTemplate.Canonical(kind == PrivacyNoticeKind.Full ? Full : Simplified);
}
