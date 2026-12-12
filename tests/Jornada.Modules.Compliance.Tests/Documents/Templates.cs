namespace Jornada.Modules.Compliance.Tests.Documents;

/// <summary>Documents of the tests: an agreement and a full privacy notice with every mandatory section, from which a test removes or changes one.</summary>
internal static class Templates
{
    /// <summary>The keys of the nine mandatory sections of the agreement (NRM-015 and UX-097), in the order of the catalog.</summary>
    public static readonly string[] AgreementKeys =
    [
        "medio-electronico", "datos-registrados", "registro-por-modalidad", "errores-y-omisiones", "validacion-de-correcciones",
        "conservacion", "acceso-del-trabajador", "efectos-probatorios", "confirmacion-periodica",
    ];

    /// <summary>The keys of the six fractions of art. 15 LFPDPPP of the full notice (PRV-004), in the order of the catalog.</summary>
    public static readonly string[] FullNoticeKeys = ["responsable", "finalidades", "limitar-uso", "derechos-arco", "transferencias", "cambios-al-aviso"];

    /// <summary>An agreement with every section, each with a line of text, except <paramref name="without"/>.</summary>
    public static string Agreement(string? without = null) => Document("Convenio de registro de jornada de {razon_social}", AgreementKeys, without);

    /// <summary>A full notice with every section, each with a line of text, except <paramref name="without"/>.</summary>
    public static string FullNotice(string? without = null) => Document("Aviso de privacidad integral", FullNoticeKeys, without);

    private static string Document(string title, string[] keys, string? without)
    {
        var lines = new List<string> { $"# {title}", string.Empty, "Texto de introducción.", string.Empty };
        foreach (var key in keys.Where(key => key != without))
        {
            lines.Add($"## Sección {key} {{#{key}}}");
            lines.Add(string.Empty);
            lines.Add($"Contenido de la sección {key}.");
            lines.Add(string.Empty);
        }

        return string.Join('\n', lines);
    }
}
