using System.Buffers.Text;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The generator of the golden vectors of <c>vectors/verify-v1</c> (<c>jornada-verify-report/v1</c>, BLK-F1-031 part 31a-1, ADR-IMP-012): the package of
/// <c>vectors/package-v1/files.json</c> with its <c>manifest.json</c> and a <c>manifest.jws</c> signed with the test key v1 of
/// <c>vectors/signature-v1</c>, and cases that remove, add, replace or make unreadable entries of it. Each case holds the exact bytes of the report of
/// <see cref="PackageVerifierV1"/> and its exit code; the exit code and the first break are written here by hand, case by case, and the generator refuses
/// to write a case whose report gives others. <see cref="VerifyGoldenVectorTests"/> checks that the committed file is exactly what this builds, and
/// rewrites it with <c>JORNADA_WRITE_VECTORS=1</c>. The reference verifier in Python writes each report on its own, byte for byte.
/// </summary>
internal static class VerifyVectors
{
    /// <summary>The <c>tool</c> of the reports of the vectors: both implementations write them under it, so their bytes are the same.</summary>
    internal const string Tool = "jornada-verify-vectors";

    private const string Kid1 = "export-signing-v1";
    private const string Kid2 = "export-signing-v2";
    private const string Kid3 = "export-signing-v3";
    private const string Emoji = "\U0001F600";

    // The test keys of SignatureVectors (DeterministicEcdsa.PrivateKey): v1 and v2 published, v3 never, and the attacker's signs under the kid of v1.
    private static readonly BigInteger Key1 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v1");
    private static readonly BigInteger Key2 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v2");
    private static readonly BigInteger Key3 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v3");
    private static readonly BigInteger Attacker = DeterministicEcdsa.PrivateKey("jornada-test-attacker");

    /// <summary>The file <c>verify.json</c> of the vectors.</summary>
    internal static JsonObject Build()
    {
        var files = Load("package-v1", "files.json");
        var manifestText = files["manifest"]!.GetValue<string>();
        var manifestBytes = Bytes(manifestText);
        var manifest = ManifestV1.Parse(manifestBytes);
        List<(string Path, byte[] Content)> package =
        [
            .. files["package"]!.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>()))),
            (PackageV1.ManifestPath, manifestBytes),
            (PackageV1.SignaturePath, Signed(Kid1, Key1, manifestBytes)),
        ];
        byte[] Content(string path) => package.Single(entry => entry.Path == path).Content;

        var published = JwksV1.Create([Jwk(Kid1, Key1), Jwk(Kid2, Key2)]).Canonicalize();
        var offCurve = JsonNode.Parse(published)!.AsObject();
        var y = offCurve["keys"]![0]!["y"]!;
        offCurve["keys"]![0]!["y"] = Base64Url.EncodeToString(DeterministicEcdsa.Bytes(DeterministicEcdsa.Unsigned(Base64Url.DecodeFromChars(y.GetValue<string>())) + 1));
        var keySets = new JsonObject
        {
            ["published"] = Text(published),
            ["empty"] = Text(JwksV1.Create([]).Canonicalize()),
            ["v1 off the curve"] = Text(Jcs.Canonicalize(offCurve)),
        };

        var leeme = Content("LEEME.txt");
        var jornadas = Content("datos/jornadas.csv");
        var marcajes = Content("datos/marcajes.csv");
        var marcajesAltered = (byte[])marcajes.Clone();
        marcajesAltered[^5] ^= 0x01;
        var ledgerPath = manifest.Files.Single(static file => file.Path.StartsWith("ledger/", StringComparison.Ordinal)).Path;
        var ledger = Content(ledgerPath);
        const string Day2 = "anclajes/2027-01-16.json";

        // A manifest changed and signed again with v1: only the change is a finding.
        (string Path, byte[] Content)[] Resigned(ManifestV1 changed) => Signing(changed.Canonicalize());
        (string Path, byte[] Content)[] Signing(byte[] bytes) => [(PackageV1.ManifestPath, bytes), (PackageV1.SignaturePath, Signed(Kid1, Key1, bytes))];
        byte[] Mutate(Action<JsonObject> change)
        {
            var node = JsonNode.Parse(manifestBytes)!.AsObject();
            change(node);
            return Jcs.Canonicalize(node);
        }

        var otherEmployee = Guid.Parse("0193c1d0-ffff-7000-8000-000000000001");
        var withAnotherChain = manifest with
        {
            Cutoff = manifest.Cutoff with { Chains = [.. manifest.Cutoff.Chains, new ManifestChainV1(otherEmployee, 5, new byte[32])] },
            Ledger = [.. manifest.Ledger, new ManifestLedgerV1(otherEmployee, [new ManifestSegmentV1(4, 5, new DateOnly(2027, 1, 16))])],
        };
        var ledgerWithoutFeed = ledger[..^1];
        var withoutFeed = manifest with
        {
            Files = [.. manifest.Files.Select(file => file.Path == ledgerPath ? ManifestFileV1.Create(ledgerPath, ledgerWithoutFeed, file.Rows) : file)],
        };
        var rowsAltered = manifest with { Files = [.. manifest.Files.Select(file => file.Path == ledgerPath ? file with { Rows = file.Rows + 1 } : file)] };
        var withoutDay2 = manifest with { Files = [.. manifest.Files.Where(static file => file.Path != Day2)] };
        var anchors = manifest.Anchors!;
        var beyond = manifest with { Anchors = anchors with { To = anchors.To.AddDays(PackageVerifierV1.MaxFindings + 3) } };
        Require(ledger.Length > manifestBytes.Length, "the ledger file is larger than manifest.json, for the case of a ledger too large");

        var cases = new JsonArray();
        void Add(
            string name,
            int exitCode,
            (VerifyStep Step, VerifyFindingCode Code, string Path)? firstBreak,
            string[]? remove = null,
            (string Path, byte[] Content)[]? add = null,
            (string Path, byte[] Content)[]? replace = null,
            string[]? unreadable = null,
            string? keys = "published",
            long? maxEntryBytes = null) =>
            cases.Add(Case(name, package, keySets, remove ?? [], add ?? [], replace ?? [], unreadable ?? [], keys, maxEntryBytes, exitCode, firstBreak));

        const int Mismatch = VerifyReportV1.MismatchExitCode;
        const int Incomplete = VerifyReportV1.IncompleteExitCode;
        const VerifyStep Files = VerifyStep.Files;
        const VerifyStep Signature = VerifyStep.Signature;

        // Intact, with and without keys. Until 31a-2 and 31c-2 implement steps 3 to 6 no package is Intact (exit code 0): the first part that implements
        // the last missing step changes these cases to IntactExitCode and regenerates the vectors.
        Add("intact, with the published keys", Incomplete, null);
        Add("intact, without keys: the signature is not evaluated", Incomplete, null, keys: null);
        Add("intact, with an empty key set", Incomplete, null, keys: "empty");
        Add("intact, its entries in the reverse order", Incomplete, null,
            remove: [.. package.Select(static entry => entry.Path)], add: [.. Enumerable.Reverse(package)]);
        Add("intact, signed with v2 (a rotation)", Incomplete, null, replace: [(PackageV1.SignaturePath, Signed(Kid2, Key2, manifestBytes))]);

        // Step 1: the files against the manifest.
        Add("one byte of marcajes.csv changed (TST-045)", Mismatch, (Files, VerifyFindingCode.Sha256Mismatch, "datos/marcajes.csv"), replace: [("datos/marcajes.csv", marcajesAltered)]);
        Add("one byte of marcajes.csv changed, without keys", Mismatch, (Files, VerifyFindingCode.Sha256Mismatch, "datos/marcajes.csv"),
            replace: [("datos/marcajes.csv", marcajesAltered)], keys: null);
        Add("a file with one byte more", Mismatch, (Files, VerifyFindingCode.SizeMismatch, "LEEME.txt"), replace: [("LEEME.txt", [.. leeme, (byte)'\n'])]);
        Add("a file missing", Mismatch, (Files, VerifyFindingCode.MissingFile, "datos/jornadas.csv"), remove: ["datos/jornadas.csv"]);
        Add("a file extra", Mismatch, (Files, VerifyFindingCode.ExtraFile, "datos/extra.csv"), add: [("datos/extra.csv", Bytes("a\r\n"))]);
        Add("a file extra with an accent", Mismatch, (Files, VerifyFindingCode.ExtraFile, "datos/año.csv"), add: [("datos/año.csv", Bytes("a\r\n"))]);
        Add("extra files sorted by UTF-16 code units", Mismatch, (Files, VerifyFindingCode.ExtraFile, Emoji + ".txt"),
            add: [("�.txt", Bytes("a")), (Emoji + ".txt", Bytes("b"))]);
        Add("a listed file twice", Mismatch, (Files, VerifyFindingCode.DuplicateEntry, "datos/jornadas.csv"), add: [("datos/jornadas.csv", jornadas)]);
        Add("leeme.txt next to the listed LEEME.txt", Mismatch, (Files, VerifyFindingCode.CaseCollision, "LEEME.txt"), add: [("leeme.txt", leeme)]);
        Add("Datos/jornadas.csv next to datos/jornadas.csv", Mismatch, (Files, VerifyFindingCode.CaseCollision, "Datos/jornadas.csv"),
            add: [("Datos/jornadas.csv", jornadas)]);
        Add("LEEME.txt in another case instead of the listed one", Mismatch, (Files, VerifyFindingCode.MissingFile, "LEEME.txt"),
            remove: ["LEEME.txt"], add: [("Leeme.txt", leeme)]);
        Add("a file missing and another changed: both are listed", Mismatch, (Files, VerifyFindingCode.MissingFile, Day2),
            remove: [Day2], replace: [("datos/marcajes.csv", marcajesAltered)]);
        Add("a file unreadable", Mismatch, (Files, VerifyFindingCode.UnreadableEntry, "datos/marcajes.csv"), unreadable: ["datos/marcajes.csv"]);
        Add("the rows of the ledger file altered in the manifest, signed again", Mismatch, (Files, VerifyFindingCode.RowsMismatch, ledgerPath),
            replace: Resigned(rowsAltered));
        Add("the rows of the ledger file altered in the manifest, not signed again", Mismatch, (Files, VerifyFindingCode.RowsMismatch, ledgerPath),
            replace: [(PackageV1.ManifestPath, rowsAltered.Canonicalize())]);
        Add("a ledger file without its final line feed, listed with its bytes and signed", Mismatch, (Files, VerifyFindingCode.MalformedLines, ledgerPath),
            replace: [(ledgerPath, ledgerWithoutFeed), .. Resigned(withoutFeed)]);
        Add("a ledger file larger than the limit of memory", Mismatch, (Files, VerifyFindingCode.TooLarge, ledgerPath), maxEntryBytes: manifestBytes.Length);
        Add("the template not listed, signed", Mismatch, (Files, VerifyFindingCode.TemplateNotListed, "plantilla/otra-v1.json"),
            replace: Resigned(manifest with { Template = manifest.Template with { Path = "plantilla/otra-v1.json" } }));
        Add("a chain without its file nor the proof of its base, signed", Mismatch, (Files, VerifyFindingCode.LedgerNotListed, PackageV1.LedgerPath(otherEmployee)),
            replace: Resigned(withAnotherChain));
        Add("a day of the anchors not listed, signed", Mismatch, (Files, VerifyFindingCode.AnchorNotListed, Day2), remove: [Day2], replace: Resigned(withoutDay2));
        Add($"the anchors {PackageVerifierV1.MaxFindings + 3} days beyond the listed ones: {PackageVerifierV1.MaxFindings} listed, 3 omitted", Mismatch,
            (Files, VerifyFindingCode.AnchorNotListed, "anclajes/2027-01-18.json"), replace: Resigned(beyond));

        // Step 1: manifest.json.
        Add("without manifest.json", Mismatch, (Files, VerifyFindingCode.MissingManifest, PackageV1.ManifestPath), remove: [PackageV1.ManifestPath]);
        Add("manifest.json twice", Mismatch, (Files, VerifyFindingCode.DuplicateEntry, PackageV1.ManifestPath), add: [(PackageV1.ManifestPath, manifestBytes)]);
        Add("Manifest.json next to manifest.json", Mismatch, (Files, VerifyFindingCode.CaseCollision, "Manifest.json"), add: [("Manifest.json", manifestBytes)]);
        Add("manifest.json unreadable", Mismatch, (Files, VerifyFindingCode.UnreadableEntry, PackageV1.ManifestPath), unreadable: [PackageV1.ManifestPath]);
        Add("manifest.json larger than the limit of memory", Mismatch, (Files, VerifyFindingCode.TooLarge, PackageV1.ManifestPath),
            maxEntryBytes: manifestBytes.Length - 1);
        Add("manifest.json indented, signed as it is", Mismatch, (Files, VerifyFindingCode.ManifestNotCanonical, PackageV1.ManifestPath),
            replace: Signing(Bytes(JsonNode.Parse(manifestBytes)!.ToJsonString(PackageVectors.Format))));
        Add("manifest.json indented, not signed again", Mismatch, (Files, VerifyFindingCode.ManifestNotCanonical, PackageV1.ManifestPath),
            replace: [(PackageV1.ManifestPath, Bytes(JsonNode.Parse(manifestBytes)!.ToJsonString(PackageVectors.Format)))]);
        Add("a manifest of another kind, signed", Mismatch, (Files, VerifyFindingCode.ManifestMalformed, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node => node["kind"] = "Other")));
        Add("a manifest whose v is the text \"2\", signed", Mismatch, (Files, VerifyFindingCode.ManifestMalformed, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node => node["v"] = "2")));
        Add("a manifest with its files in reverse order, signed", Mismatch, (Files, VerifyFindingCode.ManifestNotSorted, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node =>
            {
                var reversed = node["files"]!.AsArray().Select(static file => file!.DeepClone()).Reverse().ToArray();
                node["files"] = new JsonArray(reversed);
            })));
        Add("a manifest whose scope ends before it starts, signed", Mismatch, (Files, VerifyFindingCode.ManifestInconsistent, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node => node["scope"]!["from"] = "2027-01-18")));
        Add("a manifest of version 2, signed: not evaluated", Incomplete, null, replace: Signing(Mutate(static node => node["v"] = 2)));

        // Step 2: manifest.jws.
        Add("without manifest.jws", Mismatch, (Signature, VerifyFindingCode.MissingSignature, PackageV1.SignaturePath), remove: [PackageV1.SignaturePath]);
        Add("manifest.jws twice", Mismatch, (Files, VerifyFindingCode.DuplicateEntry, PackageV1.SignaturePath), add: [(PackageV1.SignaturePath, Content(PackageV1.SignaturePath))]);
        Add("manifest.jws unreadable", Mismatch, (Signature, VerifyFindingCode.UnreadableEntry, PackageV1.SignaturePath), unreadable: [PackageV1.SignaturePath]);
        Add("manifest.jws larger than the limit of memory", Mismatch, (Signature, VerifyFindingCode.TooLarge, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, [.. Enumerable.Repeat((byte)'A', ledger.Length + 1)])], maxEntryBytes: ledger.Length);
        Add("manifest.jws that is not a JWS, without keys", Mismatch, (Signature, VerifyFindingCode.MalformedJws, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Bytes("not a signature"))], keys: null);
        Add("a header that is not canonical", Mismatch, (Signature, VerifyFindingCode.NotCanonicalHeader, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Jws("{\"kid\":\"export-signing-v1\",\"alg\":\"ES256\"}", new byte[64]))]);
        Add("a header of ES384", Mismatch, (Signature, VerifyFindingCode.UnsupportedHeader, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Jws("{\"alg\":\"ES384\",\"kid\":\"export-signing-v1\"}", new byte[64]))]);
        Add("a signature with r = 0", Mismatch, (Signature, VerifyFindingCode.MalformedSignature, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Jws(Text(ManifestSignatureV1.ProtectedHeader(Kid1)), new byte[64]))]);
        Add("signed with v3, a kid not published", Mismatch, (Signature, VerifyFindingCode.UnknownKid, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Signed(Kid3, Key3, manifestBytes))]);
        Add("signed with v3, without keys: not evaluated", Incomplete, null, replace: [(PackageV1.SignaturePath, Signed(Kid3, Key3, manifestBytes))], keys: null);
        Add("the key of v1 published off the curve", Mismatch, (Signature, VerifyFindingCode.MalformedKey, PackageV1.SignaturePath), keys: "v1 off the curve");
        Add("signed with another key under the kid of v1", Mismatch, (Signature, VerifyFindingCode.BadSignature, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Signed(Kid1, Attacker, manifestBytes))]);
        Add("signed with v1 over another manifest", Mismatch, (Signature, VerifyFindingCode.BadSignature, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Signed(Kid1, Key1, rowsAltered.Canonicalize()))]);

        // Both steps.
        Add("an empty package", Mismatch, (Files, VerifyFindingCode.MissingManifest, PackageV1.ManifestPath), remove: [.. package.Select(static entry => entry.Path)]);
        Add("only manifest.json and manifest.jws", Mismatch, (Files, VerifyFindingCode.MissingFile, "LEEME.txt"),
            remove: [.. manifest.Files.Select(static file => file.Path)]);

        return new JsonObject
        {
            ["spec"] = VerifyReportV1.Specification,
            ["description"] =
                "El reporte de jornada-verify sobre un paquete probatorio (BLK-F1-031 parte 31a-1, ADR-IMP-012; 05 §5.7, RF-AUT-003, RF-AUT-004, "
                + "TST-045). 'package': las entradas del paquete (ruta y bytes en base64url sin relleno), en su orden: los archivos de "
                + "vectors/package-v1/files.json, su manifest.json y un manifest.jws firmado con la llave de prueba v1 de vectors/signature-v1. "
                + "'jwks': los JWK Set de los casos, por nombre ('published' es el de vectors/signature-v1). Cada caso quita ('remove', todas las "
                + "entradas de esa ruta), agrega ('add', una entrada más aunque la ruta exista) o reemplaza ('replace', todas las entradas de esa "
                + "ruta) entradas, hace ilegibles las de las rutas de 'unreadable' (abrirlas falla con un error de E/S), verifica con el JWK Set "
                + "'jwks' (null: sin llaves) y con el límite de memoria 'maxEntryBytes' (null: 256 MiB), y da el código de salida y los bytes "
                + "exactos del reporte (JCS) escrito con 'tool'. Los pasos 3 a 6 aún no se evalúan (NotImplemented, partes 31a-2 y 31c-2), "
                + "así que un paquete íntegro da 3 (Incomplete) y no 0 hasta que existan los seis pasos.",
            ["tool"] = Tool,
            ["jwks"] = keySets,
            ["package"] = new JsonArray([.. package.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
            ["cases"] = cases,
        };
    }

    /// <summary>The entries of a case: the package without the paths removed, with the contents replaced, and the entries added at the end.</summary>
    internal static List<(string Path, byte[] Content)> Entries(JsonObject vectors, JsonObject vector)
    {
        var removed = Strings(vector["remove"]!).ToHashSet(StringComparer.Ordinal);
        var replaced = Pairs(vector["replace"]!).ToDictionary(static entry => entry.Path, static entry => entry.Content, StringComparer.Ordinal);
        return
        [
            .. Pairs(vectors["package"]!)
                .Where(entry => !removed.Contains(entry.Path))
                .Select(entry => replaced.TryGetValue(entry.Path, out var content) ? (entry.Path, content) : entry),
            .. Pairs(vector["add"]!),
        ];
    }

    /// <summary>The source of a case: its entries, those of the paths of <c>unreadable</c> failing with an <see cref="IOException"/>.</summary>
    internal static PackageSource Source(List<(string Path, byte[] Content)> entries, IReadOnlyCollection<string> unreadable) =>
        new([.. entries.Select(static entry => entry.Path)], index => unreadable.Contains(entries[index].Path)
            ? throw new IOException("The entry cannot be read.")
            : new MemoryStream(entries[index].Content, writable: false));

    /// <summary>The key set of a case, or null.</summary>
    internal static JwksV1? Keys(JsonObject vectors, JsonObject vector) =>
        vector["jwks"] is { } name ? JwksV1.Parse(Bytes(vectors["jwks"]![name.GetValue<string>()]!.GetValue<string>())) : null;

    /// <summary>The options of a case.</summary>
    internal static PackageVerifierOptions Options(JsonObject vectors, JsonObject vector) => new()
    {
        Tool = vectors["tool"]!.GetValue<string>(),
        MaxEntryBytes = vector["maxEntryBytes"]?.GetValue<long>() ?? PackageVerifierV1.DefaultMaxEntryBytes,
    };

    internal static List<string> Strings(JsonNode list) => [.. list.AsArray().Select(static item => item!.GetValue<string>())];

    private static JsonObject Case(
        string name,
        List<(string Path, byte[] Content)> package,
        JsonObject keySets,
        string[] remove,
        (string Path, byte[] Content)[] add,
        (string Path, byte[] Content)[] replace,
        string[] unreadable,
        string? keys,
        long? maxEntryBytes,
        int exitCode,
        (VerifyStep Step, VerifyFindingCode Code, string Path)? firstBreak)
    {
        foreach (var path in remove.Concat(replace.Select(static entry => entry.Path)).Concat(unreadable))
        {
            Require(package.Any(entry => entry.Path == path) || add.Any(entry => entry.Path == path), $"the case '{name}' changes {path}, which is in the package");
        }

        var vector = new JsonObject
        {
            ["name"] = name,
            ["remove"] = new JsonArray([.. remove.Select(static path => (JsonNode)path)]),
            ["add"] = new JsonArray([.. add.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
            ["replace"] = new JsonArray([.. replace.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
            ["unreadable"] = new JsonArray([.. unreadable.Select(static path => (JsonNode)path)]),
            ["jwks"] = keys,
            ["maxEntryBytes"] = maxEntryBytes,
        };
        var vectors = new JsonObject
        {
            ["tool"] = Tool,
            ["jwks"] = keySets.DeepClone(),
            ["package"] = new JsonArray([.. package.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
        };
        var report = PackageVerifierV1.Verify(Source(Entries(vectors, vector), unreadable), Keys(vectors, vector), Options(vectors, vector));
        var got = report.FirstBreak is { } first ? (first.Step, first.Finding.Code, first.Finding.Path) : ((VerifyStep, VerifyFindingCode, string)?)null;
        if (report.ExitCode != exitCode || got != firstBreak)
        {
            throw new InvalidOperationException($"The verify case '{name}' gives {report.ExitCode} at {got}, not {exitCode} at {firstBreak}.");
        }

        vector["expected"] = new JsonObject { ["exitCode"] = exitCode, ["report"] = Text(report.Canonicalize()) };
        return vector;
    }

    private static JwkV1 Jwk(string kid, BigInteger privateKey)
    {
        var (x, y) = DeterministicEcdsa.PublicKey(privateKey);
        return new JwkV1(kid, x, y);
    }

    private static byte[] Signed(string kid, BigInteger privateKey, byte[] manifest) =>
        new ManifestSignatureV1(kid, DeterministicEcdsa.Sign(privateKey, ManifestSignatureV1.SigningInput(kid, manifest))).Canonicalize();

    private static byte[] Jws(string header, byte[] signature) =>
        Encoding.ASCII.GetBytes(Base64Url.EncodeToString(Bytes(header)) + ".." + Base64Url.EncodeToString(signature));

    private static JsonArray Pair(string path, byte[] content) => new(path, Base64Url.EncodeToString(content));

    private static IEnumerable<(string Path, byte[] Content)> Pairs(JsonNode list) =>
        list.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>())));

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"The verify vectors need {what}.");
        }
    }

    private static JsonObject Load(string directory, string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", directory, file)))!.AsObject();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
