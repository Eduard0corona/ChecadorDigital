using System.Collections.Frozen;

namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// Why an import ended in <c>Failed</c> (<c>org.ImportJob.FailureCode</c>; resolution of the owner 8073872451 on PR #535; BLK-F1-009 part 9f-2b-2): a closed
/// list of stable codes of the domain and of the reader of 9f-1, never free text, a diagnostic nor a value of the file. Each code has a generic message
/// for human resources (es-MX), the same for every file, which <c>GET /imports/{id}</c> and <c>GET /imports/{id}/errors</c> show with it.
/// </summary>
/// <remarks>
/// <para><c>HaltReason</c> stays apart: the recoverable stop of a confirmation in <c>Committing</c> (9g). It is never a failure code, and a
/// <c>KeyConflict</c> never becomes <c>Failed</c>.</para>
/// <para>Legacy: a job that failed before the column existed (9f-2b-1, only in tests: <c>Imports:Enabled</c> was off everywhere) keeps it null, and reads as
/// a failure without a code with the message of <see cref="Message"/> for null. Nothing rebuilds it from its row 1. The CHECK of the codes and of
/// "<c>Failed</c> has a code" arrives only once no producer of the earlier version remains (a later part, after a deployment of this one).</para>
/// </remarks>
internal static class ImportFailureCodes
{
    /// <summary>The longest code (<c>varchar(64)</c>).</summary>
    public const int MaxLength = 64;

    /// <summary>The file is no longer in the container.</summary>
    public const string FileMissing = "ImportFileMissing";

    /// <summary>The file in the container is not the one uploaded (its SHA-256 is not <c>FileSha256</c>, 07 §1.11).</summary>
    public const string FileChanged = "ImportFileChanged";

    /// <summary>The file is longer than 20 MB.</summary>
    public const string FileTooLarge = "ImportFileTooLarge";

    /// <summary>The bytes are not text in an encoding the reader knows (9f-1).</summary>
    public const string FileNotText = "ImportFileNotText";

    /// <summary>No header.</summary>
    public const string FileEmpty = "ImportFileEmpty";

    /// <summary>A quoted field that never closes (RFC 4180).</summary>
    public const string FileMalformed = "ImportFileMalformed";

    /// <summary>A required column of the template is not in the header.</summary>
    public const string MissingColumns = "ImportMissingColumns";

    /// <summary>A column twice in the header.</summary>
    public const string RepeatedColumn = "ImportRepeatedColumn";

    /// <summary>A column of the header that is not of the template.</summary>
    public const string UnknownColumn = "ImportUnknownColumn";

    /// <summary>More than 20,000 rows of data.</summary>
    public const string TooManyRows = "ImportTooManyRows";

    /// <summary>A kind without a reader (a defense: the upload refuses it).</summary>
    public const string KindNotSupported = "ImportKindNotSupported";

    /// <summary>The attempts fell more times than the limit (06: <c>RetakeCount</c>), in the validation or in the confirmation.</summary>
    public const string RetriesExhausted = "RetriesExhausted";

    /// <summary>
    /// An <c>AllOrNothing</c> found rows that are not valid, so no row applied (06 ENT-ImportJob, Fallo de la confirmación; P-10): its rows stay, with their
    /// errors, for <c>GET /imports/{id}/errors</c>.
    /// </summary>
    public const string RowsNotValid = "RowsNotValid";

    /// <summary>A <c>ValidOnly</c> that ended its rows without applying any (06 ENT-ImportJob, Fallo de la confirmación; P-10).</summary>
    public const string NoRowApplied = "NoRowApplied";

    /// <summary>The message of a failure without a code: the legacy jobs of 9f-2b-1.</summary>
    public const string UnknownMessage = "La importación no se pudo validar: vuelve a subir el archivo.";

    private static readonly FrozenDictionary<string, string> Messages = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [FileMissing] = "El archivo de la importación ya no está guardado: vuelve a subirlo.",
        [FileChanged] = "El archivo guardado no es el que se subió: vuelve a subirlo.",
        [FileTooLarge] = "El archivo pasa de 20 MB: divídelo en varios.",
        [FileNotText] = "El archivo no es un CSV de texto: guárdalo desde tu hoja de cálculo como CSV.",
        [FileEmpty] = "El archivo está vacío: la primera fila lleva los nombres de las columnas.",
        [FileMalformed] = "El archivo no es un CSV bien formado (unas comillas nunca cierran): guárdalo otra vez como CSV.",
        [MissingColumns] = "Al encabezado le faltan columnas obligatorias de la plantilla.",
        [RepeatedColumn] = "Una columna aparece dos veces en el encabezado.",
        [UnknownColumn] = "Una columna del encabezado no es de la plantilla: revisa su nombre o quítala.",
        [TooManyRows] = "El archivo pasa de 20,000 filas de datos: divídelo en varios.",
        [KindNotSupported] = "Este tipo de importación todavía no se puede validar.",
        [RetriesExhausted] = "La importación no pudo terminar después de varios intentos: vuelve a subir el archivo.",
        [RowsNotValid] = "No se aplicó ninguna fila porque el archivo tiene filas con errores y se pidió todo o nada: corrígelas y vuelve a subirlo.",
        [NoRowApplied] = "No se aplicó ninguna fila del archivo: revisa sus errores y vuelve a subirlo.",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every code of the list.</summary>
    public static IReadOnlyCollection<string> All => Messages.Keys;

    /// <summary>Whether <paramref name="code"/> is one of the list (ordinal: the codes are case-sensitive).</summary>
    public static bool IsKnown(string? code) => code is not null && Messages.ContainsKey(code);

    /// <summary>
    /// The generic message of a code, or of a failure without a code (legacy); never a value of the file. A code this version does not know (written by a
    /// later one while both run, 06 §9.1) reads with the message of a failure without a code.
    /// </summary>
    public static string Message(string? code) => code is not null && Messages.TryGetValue(code, out var message) ? message : UnknownMessage;
}
