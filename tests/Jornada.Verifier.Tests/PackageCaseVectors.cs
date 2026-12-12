using System.Buffers.Text;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The generator of <c>vectors/verify-v1/packages.json</c> (BLK-F1-031 part 31b-2): cases of <c>jornada-verify</c> over the golden packages of
/// <c>vectors/verify-v1/packages</c>, which the real writer of Reporting wrote (<c>EvidencePackageTests.Golden.cs</c> of the integration tests). It reads
/// only the committed ZIPs, with <see cref="PackageSource.FromZip"/>, so it needs no database. Each case changes the entries of one package (removes,
/// adds, replaces, or flips a bit of a byte: <c>XOR 0x01</c>) and, like <see cref="VerifyVectors"/>, its first break and the break of its chains are
/// written by hand here and checked before the report is kept.
/// </summary>
/// <remarks>
/// The subset of <c>verify.json</c> that a real package adds something to: what the writer actually writes (two segments of a chain, a segment from the
/// leaf of a base day, the days without an anchor, a chain ending at the cut, two employers in the anchors), changed where a DBA or a generator would.
/// The rules of the form of each file (the manifest, a JWS, a proof or an anchor out of their form, the limits, an entry that cannot be read) stay in
/// <c>verify.json</c>, over a package built for them.
/// </remarks>
internal static class PackageCaseVectors
{
    internal const string File = "packages.json";

    internal const string Folder = "packages";

    /// <summary>The golden packages, in the order of the file.</summary>
    internal static readonly string[] Names = ["tramos", "sin-prueba", "segunda-razon-social"];

    private const string Kid1 = "export-signing-v1";

    private static readonly BigInteger Key1 = DeterministicEcdsa.PrivateKey("jornada-test-export-signing-v1");

    // The workers and the first employer of the golden world (EvidencePackageTests.Golden.cs).
    private static readonly Guid Ana = Guid.Parse("0199e000-0000-7000-8000-00000000a001");
    private static readonly Guid Beto = Guid.Parse("0199e000-0000-7000-8000-00000000a002");
    private static readonly Guid Dora = Guid.Parse("0199e000-0000-7000-8000-00000000a004");
    private static readonly Guid Elsa = Guid.Parse("0199e000-0000-7000-8000-00000000a005");
    private static readonly Guid FirstEmployer = Guid.Parse("0199e000-0000-7000-8000-0000000000e1");

    /// <summary>The vectors, from the committed ZIPs under <paramref name="vectors"/> (<c>vectors/verify-v1</c>) and the published keys of <c>verify.json</c>.</summary>
    internal static JsonObject Build(string vectors)
    {
        var published = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(vectors, "verify.json")))!["jwks"]!["published"]!.GetValue<string>();
        var zips = Names.ToDictionary(static name => name, name => System.IO.File.ReadAllBytes(Path.Combine(vectors, Folder, name + ".zip")), StringComparer.Ordinal);
        var packages = zips.ToDictionary(static pair => pair.Key, static pair => Read(pair.Value), StringComparer.Ordinal);
        var keySets = new JsonObject { ["published"] = published };
        var cases = new JsonArray();

        const int Mismatch = VerifyReportV1.MismatchExitCode;
        const int Incomplete = VerifyReportV1.IncompleteExitCode;
        const VerifyStep Files = VerifyStep.Files;
        const VerifyStep Chains = VerifyStep.Chains;
        const VerifyStep Proofs = VerifyStep.Proofs;
        const VerifyStep Anchors = VerifyStep.Anchors;
        const string Marcajes = "datos/marcajes.csv";
        string ledgerAna = PackageV1.LedgerPath(Ana), ledgerBeto = PackageV1.LedgerPath(Beto), ledgerElsa = PackageV1.LedgerPath(Elsa);
        var day = static (int n) => new DateOnly(2027, 3, 1).AddDays(n);

        void Add(
            string name,
            string package,
            int exitCode,
            Expect? firstBreak,
            Expect? chainBreak = null,
            string[]? remove = null,
            (string Path, byte[] Content)[]? add = null,
            (string Path, byte[] Content)[]? replace = null,
            (string Path, int Offset)[]? flip = null,
            string? keys = "published") =>
            cases.Add(Case(name, package, packages[package], keySets, remove ?? [], add ?? [], replace ?? [], flip ?? [], keys, exitCode, firstBreak, chainBreak));

        // A file changed and, unless told otherwise, listed with its new bytes in the manifest signed again with the test key v1: the replacements of the
        // case (the manifest and its signature, after the files the case replaces), and the flips that change the file.
        (string Path, byte[] Content)[] Resigned(string package, (string Path, byte[]? Content)[] changes)
        {
            var manifest = ManifestV1.Parse(Content(packages[package], PackageV1.ManifestPath));
            var changed = changes.ToDictionary(static change => change.Path, static change => change.Content, StringComparer.Ordinal);
            var bytes = (manifest with
            {
                Files =
                [
                    .. manifest.Files
                        .Where(file => !changed.TryGetValue(file.Path, out var content) || content is not null)
                        .Select(file => changed.TryGetValue(file.Path, out var content) ? ManifestFileV1.Create(file.Path, content!, file.Rows) : file),
                ],
            }).Canonicalize();
            return [(PackageV1.ManifestPath, bytes), (PackageV1.SignaturePath, Signed(bytes))];
        }

        // The digit of the units of the hour of occurredAt in the line of a seq: XOR 0x01 moves 14:00 to 15:00, 16:00 to 17:00, 15:00 to 14:00 and 23:00
        // to 22:00, so the name of each case says which way its hour moves.
        (string Path, int Offset) Hour(string package, Guid employee, long seq)
        {
            var path = PackageV1.LedgerPath(employee);
            var ledger = Content(packages[package], path);
            var start = 0;
            foreach (var line in Encoding.UTF8.GetString(ledger).Split('\n'))
            {
                if (line.Length > 0 && JsonDocument.Parse(line).RootElement.GetProperty("seq").GetInt64() == seq)
                {
                    var value = line.IndexOf("\"occurredAt\":\"", StringComparison.Ordinal);
                    Require(value >= 0 && char.IsAsciiDigit(line[value + 14 + 12]), $"the line of seq {seq} of {path} in {package} has an hour in occurredAt");
                    return (path, start + Encoding.UTF8.GetByteCount(line[..(value + 14 + 12)]));
                }

                start += Encoding.UTF8.GetByteCount(line) + 1;
            }

            throw new InvalidOperationException($"The package {package} has no line of seq {seq} in {path}.");
        }

        (string Path, byte[] Content)[] Flipped(string package, (string Path, int Offset) at) => Resigned(package, [(at.Path, Flip(Content(packages[package], at.Path), at.Offset))]);

        // Every package: intact, and a byte of datos/marcajes.csv changed (TST-045).
        foreach (var package in Names)
        {
            Add($"{package}: intact, with the published keys", package, Incomplete, null);
            var marcajes = Content(packages[package], Marcajes);
            Add($"{package}: a byte of datos/marcajes.csv changed (TST-045)", package, Mismatch, new(Files, VerifyFindingCode.Sha256Mismatch, Marcajes),
                flip: [(Marcajes, marcajes.Length / 2)]);
        }

        // tramos: Ana has two segments, [1, 2] from the genesis (the whole UTC day of D0, which a correction references) and [5, 8] from the leaf of D1.
        Add("tramos: intact, without keys", "tramos", Incomplete, null, keys: null);
        var anaSix = Hour("tramos", Ana, 6);
        Add("tramos: Ana's seq 6 one hour earlier, listed and signed: seen at the leaf of D3 (TST-041)", "tramos", Mismatch,
            new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 6, 5), new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 6, 5),
            flip: [anaSix], replace: Flipped("tramos", anaSix));
        var anaOne = Hour("tramos", Ana, 1);
        Add("tramos: Ana's seq 1 one hour later, in the segment from the genesis, listed and signed: seen at the leaf of D0", "tramos", Mismatch,
            new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 2, 1), new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 2, 1),
            flip: [anaOne], replace: Flipped("tramos", anaOne));
        Add("tramos: Ana's seq 6 one hour earlier, not signed again: its file first, and the chain too", "tramos", Mismatch,
            new(Files, VerifyFindingCode.Sha256Mismatch, ledgerAna), new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 6, 5), flip: [anaSix]);
        var baseProof = PackageV1.ProofPath(day(1), Ana);
        Add("tramos: the proof of the base day of Ana's second segment (D1) removed, listed and signed", "tramos", Mismatch,
            new(Files, VerifyFindingCode.BaseProofNotListed, baseProof), new(Chains, VerifyFindingCode.MissingBase, ledgerAna, 5, 5),
            remove: [baseProof], replace: Resigned("tramos", [(baseProof, null)]));
        var quiet = PackageV1.AnchorPath(day(2));
        var anchorText = Encoding.ASCII.GetString(Content(packages["tramos"], quiet));
        var generatedAt = anchorText.IndexOf("\"generatedAt\":\"", StringComparison.Ordinal) + 15 + 14;
        Require(anchorText[generatedAt] == '1', "the anchor of D2 is generated at D6 00:10, the tens of its minute flipped to 00:00");
        Add("tramos: the anchor of D2, a day without entries, with a byte of its generatedAt changed, listed and signed: the next one does not chain", "tramos",
            Mismatch, new(Anchors, VerifyFindingCode.PrevAnchorMismatch, PackageV1.AnchorPath(day(3))),
            flip: [(quiet, generatedAt)], replace: Flipped("tramos", (quiet, generatedAt)));
        Add("tramos: datos/correcciones.csv missing", "tramos", Mismatch, new(Files, VerifyFindingCode.MissingFile, "datos/correcciones.csv"),
            remove: ["datos/correcciones.csv"]);
        Add("tramos: a file more", "tramos", Mismatch, new(Files, VerifyFindingCode.ExtraFile, "datos/otro.csv"), add: [("datos/otro.csv", "a,b\r\n"u8.ToArray())]);

        // sin-prueba: D6 and D7 have no anchor yet. Ana's segment [7, 12] ends before her cut (13) after her last proof (8); Beto's [1, 5] ends at the cut.
        var anaTen = Hour("sin-prueba", Ana, 10);
        Add("sin-prueba: Ana's seq 10 (D6, after her last proof and before the cut) one hour earlier, listed and signed: not checked (SUPUESTO 35)",
            "sin-prueba", Incomplete, null, flip: [anaTen], replace: Flipped("sin-prueba", anaTen));
        var anaEight = Hour("sin-prueba", Ana, 8);
        Add("sin-prueba: Ana's seq 8 (the leaf of D4) one hour earlier, listed and signed: seen at that leaf", "sin-prueba", Mismatch,
            new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 8, 7), new(Chains, VerifyFindingCode.LeafMismatch, ledgerAna, 8, 7),
            flip: [anaEight], replace: Flipped("sin-prueba", anaEight));
        var betoFive = Hour("sin-prueba", Beto, 5);
        Add("sin-prueba: Beto's seq 5 (D6, no anchor; his segment ends at the cut) one hour earlier, listed and signed: seen at the cut", "sin-prueba", Mismatch,
            new(Chains, VerifyFindingCode.CutoffMismatch, ledgerBeto, 5, 5), new(Chains, VerifyFindingCode.CutoffMismatch, ledgerBeto, 5, 5),
            flip: [betoFive], replace: Flipped("sin-prueba", betoFive));

        // segunda-razon-social: Servicios del Centro. Elsa's seq 1 is under Comercial del Norte and her seq 2, the leaf of D4, under Servicios del Centro.
        var elsaProof = PackageV1.ProofPath(day(4), Elsa);
        var doraProof = Content(packages["segunda-razon-social"], PackageV1.ProofPath(day(4), Dora));
        Add("segunda-razon-social: the proof of Elsa's D4 replaced by Dora's, listed and signed", "segunda-razon-social", Mismatch,
            new(Proofs, VerifyFindingCode.WrongEmployee, elsaProof), new(Proofs, VerifyFindingCode.WrongEmployee, elsaProof),
            replace: [(elsaProof, doraProof), .. Resigned("segunda-razon-social", [(elsaProof, doraProof)])]);
        var underFirst = JsonNode.Parse(Content(packages["segunda-razon-social"], elsaProof))!.AsObject();
        underFirst["employer"] = FirstEmployer.ToString("D");
        var underFirstBytes = Jcs.Canonicalize(underFirst);
        Add("segunda-razon-social: the proof of Elsa's D4 naming Comercial del Norte, listed and signed: the anchor puts her leaf under the other employer",
            "segunda-razon-social", Mismatch, new(Proofs, VerifyFindingCode.WrongEmployer, elsaProof), new(Proofs, VerifyFindingCode.WrongEmployer, elsaProof),
            replace: [(elsaProof, underFirstBytes), .. Resigned("segunda-razon-social", [(elsaProof, underFirstBytes)])]);
        var elsaOne = Hour("segunda-razon-social", Elsa, 1);
        Add("segunda-razon-social: Elsa's seq 1 (under Comercial del Norte) one hour later, listed and signed: seen at the leaf of D4", "segunda-razon-social",
            Mismatch, new(Chains, VerifyFindingCode.LeafMismatch, ledgerElsa, 2, 1), new(Chains, VerifyFindingCode.LeafMismatch, ledgerElsa, 2, 1),
            flip: [elsaOne], replace: Flipped("segunda-razon-social", elsaOne));
        var anchorFour = PackageV1.AnchorPath(day(4));
        Add("segunda-razon-social: the anchor of D4 removed, listed and signed: the proofs of that day have no anchor", "segunda-razon-social", Mismatch,
            new(Files, VerifyFindingCode.AnchorNotListed, anchorFour), new(Proofs, VerifyFindingCode.MissingAnchor, PackageV1.ProofPath(day(4), Dora)), remove: [anchorFour], replace: Resigned("segunda-razon-social", [(anchorFour, null)]));

        return new JsonObject
        {
            ["spec"] = VerifyReportV1.Specification,
            ["description"] =
                "El reporte de jornada-verify sobre los paquetes dorados que escribe el escritor real (BLK-F1-031 parte 31b-2; TST-041, TST-045). "
                + "'packages': cada ZIP de packages/ con su SHA-256; lo regenera EvidencePackageTests.Golden.cs de Jornada.IntegrationTests con "
                + "JORNADA_WRITE_VECTORS=1, y después este archivo Jornada.Verifier.Tests. Las entradas de un paquete son las que da su lectura de ZIP "
                + "(ADR-IMP-012, punto 14), en su orden. Cada caso quita ('remove'), agrega ('add') o reemplaza ('replace') entradas, como en verify.json, "
                + "y después cambia el bit menos significativo de un byte ('flip': ruta y posición). 'jwks' nombra el JWK Set del caso ('published' es el de "
                + "verify.json) o es null. 'expected': el código de salida y los bytes canónicos del reporte, con tool = 'jornada-verify-vectors'.",
            ["tool"] = VerifyVectors.Tool,
            ["jwks"] = keySets,
            ["packages"] = new JsonArray(
            [
                .. Names.Select(name => (JsonNode)new JsonObject
                {
                    ["name"] = name,
                    ["path"] = $"{Folder}/{name}.zip",
                    ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(zips[name])),
                }),
            ]),
            ["cases"] = cases,
        };
    }

    /// <summary>The entries of a case: those of its package without the removed paths, the replaced ones with their new bytes, the added ones, then the flips.</summary>
    internal static List<(string Path, byte[] Content)> Entries(List<(string Path, byte[] Content)> package, JsonObject vector)
    {
        var removed = VerifyVectors.Strings(vector["remove"]!).ToHashSet(StringComparer.Ordinal);
        var replaced = Pairs(vector["replace"]!).ToDictionary(static entry => entry.Path, static entry => entry.Content, StringComparer.Ordinal);
        List<(string Path, byte[] Content)> entries =
        [
            .. package
                .Where(entry => !removed.Contains(entry.Path))
                .Select(entry => (entry.Path, replaced.TryGetValue(entry.Path, out var content) ? content : entry.Content)),
            .. Pairs(vector["add"]!),
        ];
        foreach (var flip in vector["flip"]!.AsArray())
        {
            var path = flip![0]!.GetValue<string>();
            var offset = flip[1]!.GetValue<int>();
            for (var index = 0; index < entries.Count; index++)
            {
                if (entries[index].Path == path)
                {
                    entries[index] = (path, Flip(entries[index].Content, offset));
                }
            }
        }

        return entries;
    }

    /// <summary>The entries of a ZIP as the CLI reads them (<see cref="PackageSource.FromZip"/>), in their order.</summary>
    internal static List<(string Path, byte[] Content)> Read(byte[] zip)
    {
        var source = PackageSource.FromZip(new MemoryStream(zip, writable: false));
        var entries = new List<(string Path, byte[] Content)>();
        for (var index = 0; index < source.Paths.Count; index++)
        {
            using var stream = source.Open(index)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            entries.Add((source.Paths[index], copy.ToArray()));
        }

        return entries;
    }

    private static JsonObject Case(
        string name,
        string package,
        List<(string Path, byte[] Content)> entries,
        JsonObject keySets,
        string[] remove,
        (string Path, byte[] Content)[] add,
        (string Path, byte[] Content)[] replace,
        (string Path, int Offset)[] flip,
        string? keys,
        int exitCode,
        Expect? firstBreak,
        Expect? chainBreak)
    {
        foreach (var path in remove.Concat(replace.Select(static entry => entry.Path)).Concat(flip.Select(static entry => entry.Path)))
        {
            Require(entries.Any(entry => entry.Path == path), $"the case '{name}' changes {path}, which is in the package {package}");
        }

        var vector = new JsonObject
        {
            ["name"] = name,
            ["package"] = package,
            ["remove"] = new JsonArray([.. remove.Select(static path => (JsonNode)path)]),
            ["add"] = new JsonArray([.. add.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
            ["replace"] = new JsonArray([.. replace.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
            ["flip"] = new JsonArray([.. flip.Select(static entry => (JsonNode)new JsonArray(entry.Path, entry.Offset))]),
            ["jwks"] = keys,
        };
        var report = PackageVerifierV1.Verify(VerifyVectors.Source(Entries(entries, vector), []), Keys(keySets, vector), new PackageVerifierOptions { Tool = VerifyVectors.Tool });
        var got = Expect.Of(report.FirstBreak);
        var gotChain = Expect.Of(report.ChainBreak);
        if (report.ExitCode != exitCode || got != firstBreak || gotChain != chainBreak)
        {
            throw new InvalidOperationException(
                $"The package case '{name}' gives {report.ExitCode} at {got} (chain {gotChain}), not {exitCode} at {firstBreak} (chain {chainBreak}).");
        }

        vector["expected"] = new JsonObject { ["exitCode"] = exitCode, ["report"] = Encoding.UTF8.GetString(report.Canonicalize()) };
        return vector;
    }

    /// <summary>The key set of a case, or null.</summary>
    internal static JwksV1? Keys(JsonObject keySets, JsonObject vector) =>
        vector["jwks"] is { } name ? JwksV1.Parse(Encoding.UTF8.GetBytes(keySets[name.GetValue<string>()]!.GetValue<string>())) : null;

    private static byte[] Content(List<(string Path, byte[] Content)> package, string path) => package.Single(entry => entry.Path == path).Content;

    private static byte[] Flip(byte[] bytes, int offset)
    {
        var copy = bytes.ToArray();
        copy[offset] ^= 0x01;
        return copy;
    }

    private static byte[] Signed(byte[] manifest) =>
        new ManifestSignatureV1(Kid1, DeterministicEcdsa.Sign(Key1, ManifestSignatureV1.SigningInput(Kid1, manifest))).Canonicalize();

    private static JsonArray Pair(string path, byte[] content) => new(path, Base64Url.EncodeToString(content));

    private static IEnumerable<(string Path, byte[] Content)> Pairs(JsonNode list) =>
        list.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>())));

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"The package vectors need {what}.");
        }
    }

    /// <summary>A break a case gives, written by hand: its step, its code, its path and, for a chain, its <c>seq</c> and <c>fromSeq</c>.</summary>
    private sealed record Expect(VerifyStep Step, VerifyFindingCode Code, string Path, long? Seq = null, long? FromSeq = null)
    {
        internal static Expect? Of(VerifyBreakV1? found) =>
            found is null ? null : new Expect(found.Step, found.Finding.Code, found.Finding.Path, found.Finding.Seq, found.Finding.FromSeq);
    }
}
