using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// The paths and the files of the evidence package that <c>jornada-manifest/v1</c> describes (05 §5.7, 04 REP-028; ADR-IMP-010): the chain of each
/// employee in <c>ledger/{employeeId}.jsonl</c>, the daily anchors in <c>anclajes/{date}.json</c>, the proofs in <c>pruebas/{date}/{employeeId}.json</c>,
/// the files of the template in <c>datos/</c>, and <c>manifest.json</c> with its signature <c>manifest.jws</c>, the only two files the manifest does
/// not list.
/// </summary>
public static partial class PackageV1
{
    /// <summary>The path of the manifest, which <c>files</c> does not list.</summary>
    public const string ManifestPath = "manifest.json";

    /// <summary>The path of the signature of the manifest (BLK-F1-030 part 30a-2), which <c>files</c> does not list.</summary>
    public const string SignaturePath = "manifest.jws";

    /// <summary>The longest path of a file of the package, in characters (all ASCII).</summary>
    public const int MaxPathLength = 200;

    /// <summary>The chain of an employee: <c>ledger/{employeeId}.jsonl</c> (<see cref="LedgerLines"/>).</summary>
    public static string LedgerPath(Guid employee) => "ledger/" + LedgerV1.FormatId(employee) + ".jsonl";

    /// <summary>The proof of a day of an employee: <c>pruebas/{yyyy-MM-dd}/{employeeId}.json</c> (<see cref="ProofV1"/>).</summary>
    public static string ProofPath(DateOnly date, Guid employee) =>
        "pruebas/" + AnchorDocumentV1.FormatDate(date) + "/" + LedgerV1.FormatId(employee) + ".json";

    /// <summary>The anchor of a day: <c>anclajes/{yyyy-MM-dd}.json</c>, the bytes of its <c>anchor.json</c> (<see cref="AnchorDocumentV1"/>).</summary>
    public static string AnchorPath(DateOnly date) => "anclajes/" + AnchorDocumentV1.FormatDate(date) + ".json";

    /// <summary>
    /// Whether a text can be the path of a file of the package: <c>^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*$</c>, that is, segments of
    /// ASCII letters, digits, <c>.</c>, <c>_</c> and <c>-</c> separated by <c>/</c>, each one starting with a letter or a digit (so no segment is
    /// <c>.</c> or <c>..</c>, and no path is absolute, has <c>\</c> or ends with <c>/</c>), of at most <see cref="MaxPathLength"/> characters.
    /// </summary>
    /// <remarks>
    /// Uppercase is admitted because the normative name of the notes for the reader is <c>LEEME.txt</c> (05 §5.7, 04 REP-028). So that a file system
    /// that ignores case never sees two paths of a manifest as one file, the manifest lists no two paths that are equal under ASCII case folding
    /// (<see cref="FoldCase"/>), and none of them folds to <see cref="ManifestPath"/> or <see cref="SignaturePath"/>.
    /// </remarks>
    public static bool IsPath(string? path) => path is { Length: > 0 and <= MaxPathLength } && PathText().IsMatch(path);

    /// <summary>
    /// A path with its ASCII uppercase letters (A–Z) turned into lowercase (a–z), and nothing else changed: the fold under which two paths of a manifest
    /// would name the same file on a file system that ignores case. Never culture-dependent, so every verifier folds the same way.
    /// </summary>
    public static string FoldCase(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return string.Create(path.Length, path, static (span, text) =>
        {
            for (var index = 0; index < text.Length; index++)
            {
                var character = text[index];
                span[index] = character is >= 'A' and <= 'Z' ? (char)(character + ('a' - 'A')) : character;
            }
        });
    }

    /// <summary>
    /// The bytes of <c>ledger/{employeeId}.jsonl</c>: the canonical bytes of each entry of <c>jornada-ledger/v1</c>, in the order given (the order of
    /// <c>seq</c>), each one ended by a line feed. Neither <c>prevHash</c> nor <c>entryHash</c> travels: a verifier recomputes them.
    /// </summary>
    /// <exception cref="ArgumentException">An entry is not its own canonical form (which also refuses an empty one).</exception>
    public static byte[] LedgerLines(IEnumerable<ReadOnlyMemory<byte>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        using var file = new MemoryStream();
        foreach (var entry in entries)
        {
            if (!Jcs.IsCanonical(entry))
            {
                throw new ArgumentException("Each line of a ledger file is the canonical form of an entry.", nameof(entries));
            }

            file.Write(entry.Span);
            file.WriteByte((byte)'\n');
        }

        return file.ToArray();
    }

    /// <summary>
    /// The lines of a <c>ledger/{employeeId}.jsonl</c>, in the order of the file, without their line feeds. Each one is only checked to be canonical
    /// JSON: whether it is an entry of the chain, and the chain itself, is for <see cref="ChainVerifier"/>.
    /// </summary>
    /// <exception cref="LedgerFormatException">A line is empty, is not its own canonical form, or the last one does not end with a line feed.</exception>
    public static IReadOnlyList<ReadOnlyMemory<byte>> ParseLedgerLines(ReadOnlyMemory<byte> bytes) => [.. ReadLedgerLines(bytes)];

    /// <summary>
    /// The lines of <see cref="ParseLedgerLines"/> one at a time, without a list of them: <see cref="PackageVerifierV1"/> counts and walks a file of up to
    /// its limit of memory, and a list of its lines would take several times its size (16 bytes for each line, of as little as two bytes).
    /// </summary>
    /// <exception cref="LedgerFormatException">When the enumeration reaches a line that <see cref="ParseLedgerLines"/> refuses.</exception>
    internal static IEnumerable<ReadOnlyMemory<byte>> ReadLedgerLines(ReadOnlyMemory<byte> bytes)
    {
        var rest = bytes;
        while (!rest.IsEmpty)
        {
            var end = rest.Span.IndexOf((byte)'\n');
            if (end < 0)
            {
                throw new LedgerFormatException("Each line of a ledger file ends with a line feed.");
            }

            var line = rest[..end];
            if (line.IsEmpty)
            {
                throw new LedgerFormatException("A ledger file has no empty line.");
            }

            if (!Jcs.IsCanonical(line))
            {
                throw new LedgerFormatException("Each line of a ledger file is the canonical form of an entry.");
            }

            yield return line;
            rest = rest[(end + 1)..];
        }
    }

    // \z and never $, as in the other specifications: the same verdict as the reference verifier (re.fullmatch) on the same text.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PathText();
}
