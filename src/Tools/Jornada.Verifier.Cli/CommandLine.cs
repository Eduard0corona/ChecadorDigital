namespace Jornada.Verifier.Cli;

/// <summary>
/// The arguments of <c>jornada-verify</c> (BLK-F1-031 part 31b-1), read by hand: six options do not justify System.CommandLine, which would need an ADR
/// (SUPUESTO 8 of the plan). The options go in any order, each at most once; <c>--</c> ends them, so a package whose name starts with <c>-</c> can be
/// given. <c>--version</c> and <c>--ayuda</c> go alone.
/// </summary>
internal sealed record CommandLine
{
    /// <summary>The usage, in es-MX, as the command prints it.</summary>
    internal const string Usage =
        """
        Uso: jornada-verify <paquete.zip|carpeta> [--json] [--jwks archivo] [--online] [--servidor url]
             jornada-verify --version
             jornada-verify --ayuda

        Verifica un paquete probatorio de Checador Digital sin red: los archivos contra manifest.json, la firma, las cadenas de
        registros, las pruebas de inclusión y la cadena de anclajes.

          --json             escribe el reporte jornada-verify-report/v1 en JSON en lugar del texto.
          --jwks archivo     verifica la firma con este JWKS en lugar del que trae la herramienta.
          --online           compara además con los servicios públicos (aún no disponible).
          --servidor url     el servidor de --online (https).
          --version          muestra la versión.
          --ayuda            muestra esta ayuda.

        Código de salida: 0 íntegro, 1 no coincide, 2 uso o una ruta que no se puede leer, 3 incompleto.
        """;

    /// <summary>The package: a ZIP or a folder.</summary>
    internal string? Package { get; init; }

    internal bool Json { get; init; }

    internal string? Jwks { get; init; }

    internal bool Online { get; init; }

    internal Uri? Server { get; init; }

    internal bool Version { get; init; }

    internal bool Help { get; init; }

    /// <summary>The command line, or the reason in es-MX it is not one (exit code 2).</summary>
    internal static (CommandLine? Line, string? Error) Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var line = new CommandLine();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? server = null;
        var options = true;
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            if (options && argument.Length > 1 && argument[0] == '-')
            {
                if (argument == "--")
                {
                    options = false;
                    continue;
                }

                if (!seen.Add(argument) && IsOption(argument))
                {
                    return (null, $"la opción {argument} va una sola vez.");
                }

                switch (argument)
                {
                    case "--json":
                        line = line with { Json = true };
                        break;
                    case "--online":
                        line = line with { Online = true };
                        break;
                    case "--version":
                        line = line with { Version = true };
                        break;
                    case "--ayuda":
                        line = line with { Help = true };
                        break;
                    case "--jwks" or "--servidor":
                        if (index + 1 == arguments.Count)
                        {
                            return (null, $"falta el valor de {argument}.");
                        }

                        index++;
                        if (argument == "--jwks")
                        {
                            line = line with { Jwks = arguments[index] };
                        }
                        else
                        {
                            server = arguments[index];
                        }

                        break;
                    default:
                        return (null, $"opción desconocida: {Shown(argument)}.");
                }
            }
            else if (line.Package is null)
            {
                line = line with { Package = argument };
            }
            else
            {
                return (null, "se indicó más de un paquete.");
            }
        }

        if (line.Version || line.Help)
        {
            return arguments.Count == 1 ? (line, null) : (null, $"{arguments.FirstOrDefault(IsAlone)} va sola, sin paquete ni otras opciones.");
        }

        if (line.Package is null)
        {
            return (null, "falta el paquete: un archivo ZIP o la carpeta extraída.");
        }

        if (line.Package.Length == 0 || line.Jwks is { Length: 0 })
        {
            return (null, "una ruta vacía no es un archivo ni una carpeta.");
        }

        if (server is not null)
        {
            if (!line.Online)
            {
                return (null, "--servidor solo va con --online.");
            }

            if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
            {
                return (null, "--servidor es una dirección https:// completa, sin usuario ni contraseña.");
            }

            line = line with { Server = uri };
        }

        return (line, null);
    }

    private static bool IsOption(string argument) => argument is "--json" or "--online" or "--version" or "--ayuda" or "--jwks" or "--servidor";

    private static bool IsAlone(string argument) => argument is "--version" or "--ayuda";

    private static string Shown(string argument) => ReportText.Escape(argument.Length > 64 ? argument[..64] + "…" : argument);
}
