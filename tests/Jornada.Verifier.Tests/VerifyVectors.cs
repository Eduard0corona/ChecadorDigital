using System.Buffers.Text;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The generator of the golden vectors of <c>vectors/verify-v1</c> (<c>jornada-verify-report/v1</c>, BLK-F1-031 parts 31a-1 and 31a-2, ADR-IMP-012): the
/// coherent package of <see cref="VerifyPackage"/> with its <c>manifest.json</c> and a <c>manifest.jws</c> signed with the test key v1 of
/// <c>vectors/signature-v1</c>, and cases that remove, add, replace or make unreadable entries of it. Each case holds the exact bytes of the report of
/// <see cref="PackageVerifierV1"/> and its exit code; the exit code, the first break and the break of the chains (with its <c>seq</c> and
/// <c>fromSeq</c>) are written here by hand, case by case, and the generator refuses to write a case whose report gives others. <see cref="VerifyGoldenVectorTests"/> checks that the committed file is exactly what this builds, and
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
        var world = new VerifyPackage();
        Guid a = VerifyPackage.WorkerA, b = VerifyPackage.WorkerB, c = VerifyPackage.WorkerC;
        var anchors = world.Anchors();
        var anchorBytes = anchors.Select(static anchor => anchor.Canonicalize()).ToArray();
        string an0 = PackageV1.AnchorPath(VerifyPackage.Day0), an1 = PackageV1.AnchorPath(VerifyPackage.Day1);
        string an2 = PackageV1.AnchorPath(VerifyPackage.Day2), an3 = PackageV1.AnchorPath(VerifyPackage.Day3);
        string pa0 = PackageV1.ProofPath(VerifyPackage.Day0, a), pa1 = PackageV1.ProofPath(VerifyPackage.Day1, a), pa3 = PackageV1.ProofPath(VerifyPackage.Day3, a);
        string pb0 = PackageV1.ProofPath(VerifyPackage.Day0, b), pb1 = PackageV1.ProofPath(VerifyPackage.Day1, b), pb2 = PackageV1.ProofPath(VerifyPackage.Day2, b);
        string ledgerA = PackageV1.LedgerPath(a), ledgerB = PackageV1.LedgerPath(b);
        var proofA1 = world.Proof(anchors[1], a);
        var proofA3 = world.Proof(anchors[3], a);
        var proofB1 = world.Proof(anchors[1], b);

        var leeme = Bytes("Paquete probatorio de jornada. Verifique cada archivo contra manifest.json con jornada-verify.\r\n");
        var template = Bytes("{\"files\":[{\"dataset\":\"workdays\",\"format\":\"Csv\",\"name\":\"jornadas\"},{\"dataset\":\"punches\",\"format\":\"Csv\",\"name\":\"marcajes\"}]}");
        var jornadas = Bytes("﻿fecha,trabajador,inicio,fin\r\n2027-01-15,0003,2027-01-15T09:00:00.000-06:00,2027-01-15T17:00:00.000-06:00\r\n"
            + "2027-01-17,0003,2027-01-17T08:58:00.000-06:00,2027-01-17T17:03:00.000-06:00\r\n");
        var marcajes = Bytes("﻿folio,tipo,hora,entryHash\r\nM-0001,Entrada,2027-01-15T15:00:00.000Z,152327bf\r\nM-0002,Salida,2027-01-15T23:00:00.000Z,81e00105\r\n"
            + "M-0003,Entrada,2027-01-17T14:58:00.000Z,97380f43\r\n");
        var ledger = world.Ledger(a, 1, 12);

        // The order of the entries of a ZIP is not the order of the manifest.
        List<(string Path, byte[] Content)> files =
        [
            ("LEEME.txt", leeme),
            ("plantilla/jornada-propia-v1.json", template),
            ("datos/jornadas.csv", jornadas),
            ("datos/marcajes.csv", marcajes),
            (ledgerA, ledger),
            (ledgerB, world.Ledger(b, 3, 5)),
            (an0, anchorBytes[0]),
            (an1, anchorBytes[1]),
            (an2, anchorBytes[2]),
            (an3, anchorBytes[3]),
            (pa0, world.Proof(anchors[0], a)),
            (pb0, world.Proof(anchors[0], b)),
            (pa1, proofA1),
            (pb1, proofB1),
            (pb2, world.Proof(anchors[2], b)),
            (pa3, proofA3),
        ];
        var rows = new Dictionary<string, long>(StringComparer.Ordinal) { ["datos/jornadas.csv"] = 2, ["datos/marcajes.csv"] = 3 };
        var manifest = new ManifestV1(
            Guid.Parse("0193f300-0000-7000-8000-000000000045"),
            "K9M4-XP3D-V7Q2",
            VerifyPackage.Tenant,
            new ManifestEmployerV1(VerifyPackage.Employer, "Comercializadora del Bajío, S.A. de C.V.", "CBA0101015T3", ["Y1234567101"]),
            new ManifestScopeV1(VerifyPackage.Day0, new DateOnly(2027, 1, 18), [], null),
            new ManifestReasonV1("Lawsuit", "Expediente 1234/2027"),
            new ManifestSensitiveV1(false, false),
            new ManifestTemplateV1("JORNADA-PROPIA", 1, "plantilla/jornada-propia-v1.json"),
            ["3f1c9a0b7d2e4f6a8b0c1d2e3f4a5b6c"],
            "2027-07-01T15:30:00.250Z",
            Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
            VerifyPackage.Generator,
            new ManifestCutoffV1(
                "2027-07-01T15:29:58.001Z",
                [new ManifestChainV1(a, 12, world.EntryHash(a, 12)), new ManifestChainV1(c, 3, VerifyPackage.Hash("verify-v1 cutoff C")), new ManifestChainV1(b, 6, world.EntryHash(b, 6))]),
            [new ManifestLedgerV1(a, [new ManifestSegmentV1(1, 12, null)]), new ManifestLedgerV1(b, [new ManifestSegmentV1(3, 5, VerifyPackage.Day0)])],
            new ManifestAnchorsV1(VerifyPackage.Day0, VerifyPackage.Day3),
            []);
        manifest = Listing(manifest, files.Select(static file => (file.Path, (byte[]?)file.Content)), rows);
        var manifestBytes = manifest.Canonicalize();
        List<(string Path, byte[] Content)> package =
        [
            .. files,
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

        var marcajesAltered = (byte[])marcajes.Clone();
        marcajesAltered[^5] ^= 0x01;

        // A manifest changed and signed again with v1: only the change is a finding.
        (string Path, byte[] Content)[] Resigned(ManifestV1 changed) => Signing(changed.Canonicalize());
        (string Path, byte[] Content)[] Signing(byte[] bytes) => [(PackageV1.ManifestPath, bytes), (PackageV1.SignaturePath, Signed(Kid1, Key1, bytes))];
        byte[] Mutate(Action<JsonObject> change)
        {
            var node = JsonNode.Parse(manifestBytes)!.AsObject();
            change(node);
            return Jcs.Canonicalize(node);
        }

        // Files changed (null removes one), listed with their new bytes in a manifest signed again with v1; and the manifest changed before that.
        Change Edit((string Path, byte[]? Content)[] changes, Func<ManifestV1, ManifestV1>? alter = null)
        {
            var inPackage = package.Select(static entry => entry.Path).ToHashSet(StringComparer.Ordinal);
            return new Change(
                [.. changes.Where(static change => change.Content is null).Select(static change => change.Path)],
                [.. changes.Where(change => change.Content is not null && !inPackage.Contains(change.Path)).Select(static change => (change.Path, change.Content!))],
                [
                    .. changes.Where(change => change.Content is not null && inPackage.Contains(change.Path)).Select(static change => (change.Path, change.Content!)),
                    .. Resigned(Listing(alter?.Invoke(manifest) ?? manifest, changes, rows)),
                ]);
        }

        byte[] LedgerOfA(Func<long, byte[]?> line) => VerifyPackage.Ledger(VerifyPackage.Seqs(1, 12).Select(line).OfType<byte[]>());
        byte[] ProofWith(byte[] proof, Action<JsonObject> change)
        {
            var node = JsonNode.Parse(proof)!.AsObject();
            change(node);
            return Jcs.Canonicalize(node);
        }

        var otherEmployee = Guid.Parse("0193c1d0-ffff-7000-8000-000000000001");
        var withAnotherChain = manifest with
        {
            Cutoff = manifest.Cutoff with { Chains = [.. manifest.Cutoff.Chains, new ManifestChainV1(otherEmployee, 5, new byte[32])] },
            Ledger = [.. manifest.Ledger, new ManifestLedgerV1(otherEmployee, [new ManifestSegmentV1(4, 5, VerifyPackage.Day2)])],
        };
        var ledgerWithoutFeed = ledger[..^1];
        var withoutFeed = manifest with
        {
            Files = [.. manifest.Files.Select(file => file.Path == ledgerA ? ManifestFileV1.Create(ledgerA, ledgerWithoutFeed, file.Rows) : file)],
        };
        var rowsAltered = manifest with { Files = [.. manifest.Files.Select(file => file.Path == ledgerA ? file with { Rows = file.Rows + 1 } : file)] };
        var withoutDay2 = manifest with { Files = [.. manifest.Files.Where(file => file.Path != an2)] };
        var beyond = manifest with { Anchors = manifest.Anchors! with { To = manifest.Anchors.To.AddDays(PackageVerifierV1.MaxFindings + 3) } };
        Require(ledger.Length > manifestBytes.Length, "the ledger file of A is larger than manifest.json, for the case of a ledger too large");
        Require(package.All(entry => entry.Path == ledgerA || entry.Content.Length < ledger.Length), "the ledger file of A is the largest entry, for the case of manifest.jws too large");
        Require(package.Count(entry => entry.Content.Length > manifestBytes.Length) == 1, "no entry but the ledger file of A larger than manifest.json");

        var cases = new JsonArray();
        void Add(
            string name,
            int exitCode,
            Expect? firstBreak,
            string[]? remove = null,
            (string Path, byte[] Content)[]? add = null,
            (string Path, byte[] Content)[]? replace = null,
            string[]? unreadable = null,
            string? keys = "published",
            long? maxEntryBytes = null,
            Change? change = null,
            Expect? chainBreak = null) =>
            cases.Add(Case(
                name,
                package,
                keySets,
                [.. remove ?? [], .. change?.Remove ?? []],
                [.. add ?? [], .. change?.Add ?? []],
                [.. replace ?? [], .. change?.Replace ?? []],
                unreadable ?? [],
                keys,
                maxEntryBytes,
                exitCode,
                firstBreak,
                chainBreak ?? (firstBreak is { Step: VerifyStep.Chains or VerifyStep.Proofs } ? firstBreak : null)));

        const int Mismatch = VerifyReportV1.MismatchExitCode;
        const int Incomplete = VerifyReportV1.IncompleteExitCode;
        const VerifyStep Files = VerifyStep.Files;
        const VerifyStep Signature = VerifyStep.Signature;
        const VerifyStep Chains = VerifyStep.Chains;
        const VerifyStep Proofs = VerifyStep.Proofs;
        const VerifyStep Anchors = VerifyStep.Anchors;

        // Intact, with and without keys. Until 31c-2 implements step 6 no package is Intact (exit code 0): the part that implements it changes these cases
        // to IntactExitCode and regenerates the vectors.
        Add("intact, with the published keys", Incomplete, null);
        Add("intact, without keys: the signature is not evaluated", Incomplete, null, keys: null);
        Add("intact, with an empty key set", Incomplete, null, keys: "empty");
        Add("intact, its entries in the reverse order", Incomplete, null,
            remove: [.. package.Select(static entry => entry.Path)], add: [.. Enumerable.Reverse(package)]);
        Add("intact, signed with v2 (a rotation)", Incomplete, null, replace: [(PackageV1.SignaturePath, Signed(Kid2, Key2, manifestBytes))]);
        Add("intact, the chain of A in two segments: 1 to 2 from its genesis, 7 to 12 from the leaf of 2027-01-15", Incomplete, null,
            change: Edit(
                [(ledgerA, VerifyPackage.Ledger([.. VerifyPackage.Seqs(1, 2).Concat(VerifyPackage.Seqs(7, 12)).Select(seq => world.Line(a, seq))]))],
                m => m with { Ledger = [new ManifestLedgerV1(a, [new ManifestSegmentV1(1, 2, null), new ManifestSegmentV1(7, 12, VerifyPackage.Day1)]), m.Ledger[1]] }));
        Add("intact, without anchors yet: only the chain of A from its genesis, without proofs (anchors null)", Incomplete, null,
            change: Edit(
                [(ledgerB, null), (an0, null), (an1, null), (an2, null), (an3, null), (pa0, null), (pb0, null), (pa1, null), (pb1, null), (pb2, null), (pa3, null)],
                m => m with { Ledger = [m.Ledger[0]], Anchors = null }));

        // Step 1: the files against the manifest.
        Add("one byte of marcajes.csv changed (TST-045)", Mismatch, new(Files, VerifyFindingCode.Sha256Mismatch, "datos/marcajes.csv"), replace: [("datos/marcajes.csv", marcajesAltered)]);
        Add("one byte of marcajes.csv changed, without keys", Mismatch, new(Files, VerifyFindingCode.Sha256Mismatch, "datos/marcajes.csv"),
            replace: [("datos/marcajes.csv", marcajesAltered)], keys: null);
        Add("a file with one byte more", Mismatch, new(Files, VerifyFindingCode.SizeMismatch, "LEEME.txt"), replace: [("LEEME.txt", [.. leeme, (byte)'\n'])]);
        Add("a file missing", Mismatch, new(Files, VerifyFindingCode.MissingFile, "datos/jornadas.csv"), remove: ["datos/jornadas.csv"]);
        Add("a file extra", Mismatch, new(Files, VerifyFindingCode.ExtraFile, "datos/extra.csv"), add: [("datos/extra.csv", Bytes("a\r\n"))]);
        Add("a file extra with an accent", Mismatch, new(Files, VerifyFindingCode.ExtraFile, "datos/año.csv"), add: [("datos/año.csv", Bytes("a\r\n"))]);
        Add("extra files sorted by UTF-16 code units", Mismatch, new(Files, VerifyFindingCode.ExtraFile, Emoji + ".txt"),
            add: [("�.txt", Bytes("a")), (Emoji + ".txt", Bytes("b"))]);
        Add("a listed file twice", Mismatch, new(Files, VerifyFindingCode.DuplicateEntry, "datos/jornadas.csv"), add: [("datos/jornadas.csv", jornadas)]);
        Add("leeme.txt next to the listed LEEME.txt", Mismatch, new(Files, VerifyFindingCode.CaseCollision, "LEEME.txt"), add: [("leeme.txt", leeme)]);
        Add("Datos/jornadas.csv next to datos/jornadas.csv", Mismatch, new(Files, VerifyFindingCode.CaseCollision, "Datos/jornadas.csv"),
            add: [("Datos/jornadas.csv", jornadas)]);
        Add("LEEME.txt in another case instead of the listed one", Mismatch, new(Files, VerifyFindingCode.MissingFile, "LEEME.txt"),
            remove: ["LEEME.txt"], add: [("Leeme.txt", leeme)]);
        Add("a file missing and another changed: both are listed", Mismatch, new(Files, VerifyFindingCode.MissingFile, an2),
            remove: [an2], replace: [("datos/marcajes.csv", marcajesAltered)], chainBreak: new(Proofs, VerifyFindingCode.MissingAnchor, pb2));
        Add("a file unreadable", Mismatch, new(Files, VerifyFindingCode.UnreadableEntry, "datos/marcajes.csv"), unreadable: ["datos/marcajes.csv"]);
        Add("the rows of the ledger file altered in the manifest, signed again", Mismatch, new(Files, VerifyFindingCode.RowsMismatch, ledgerA),
            replace: Resigned(rowsAltered));
        Add("the rows of the ledger file altered in the manifest, not signed again", Mismatch, new(Files, VerifyFindingCode.RowsMismatch, ledgerA),
            replace: [(PackageV1.ManifestPath, rowsAltered.Canonicalize())]);
        Add("a ledger file without its final line feed, listed with its bytes and signed", Mismatch, new(Files, VerifyFindingCode.MalformedLines, ledgerA),
            replace: [(ledgerA, ledgerWithoutFeed), .. Resigned(withoutFeed)], chainBreak: new(Chains, VerifyFindingCode.MalformedLines, ledgerA, 1, 1));
        Add("a ledger file larger than the limit of memory", Mismatch, new(Files, VerifyFindingCode.TooLarge, ledgerA), maxEntryBytes: manifestBytes.Length,
            chainBreak: new(Chains, VerifyFindingCode.TooLarge, ledgerA, 1, 1));
        Add("the template not listed, signed", Mismatch, new(Files, VerifyFindingCode.TemplateNotListed, "plantilla/otra-v1.json"),
            replace: Resigned(manifest with { Template = manifest.Template with { Path = "plantilla/otra-v1.json" } }));
        Add("a chain without its file nor the proof of its base, signed", Mismatch, new(Files, VerifyFindingCode.LedgerNotListed, PackageV1.LedgerPath(otherEmployee)),
            replace: Resigned(withAnotherChain), chainBreak: new(Chains, VerifyFindingCode.MissingFile, PackageV1.LedgerPath(otherEmployee), 4, 4));
        Add("a day of the anchors not listed, signed", Mismatch, new(Files, VerifyFindingCode.AnchorNotListed, an2), remove: [an2], replace: Resigned(withoutDay2),
            chainBreak: new(Proofs, VerifyFindingCode.MissingAnchor, pb2));
        Add($"the anchors {PackageVerifierV1.MaxFindings + 3} days beyond the listed ones: {PackageVerifierV1.MaxFindings} listed, 3 omitted", Mismatch,
            new(Files, VerifyFindingCode.AnchorNotListed, "anclajes/2027-01-18.json"), replace: Resigned(beyond));

        // Step 1: manifest.json.
        Add("without manifest.json", Mismatch, new(Files, VerifyFindingCode.MissingManifest, PackageV1.ManifestPath), remove: [PackageV1.ManifestPath]);
        Add("manifest.json twice", Mismatch, new(Files, VerifyFindingCode.DuplicateEntry, PackageV1.ManifestPath), add: [(PackageV1.ManifestPath, manifestBytes)]);
        Add("Manifest.json next to manifest.json", Mismatch, new(Files, VerifyFindingCode.CaseCollision, "Manifest.json"), add: [("Manifest.json", manifestBytes)]);
        Add("manifest.json unreadable", Mismatch, new(Files, VerifyFindingCode.UnreadableEntry, PackageV1.ManifestPath), unreadable: [PackageV1.ManifestPath]);
        Add("manifest.json larger than the limit of memory", Mismatch, new(Files, VerifyFindingCode.TooLarge, PackageV1.ManifestPath),
            maxEntryBytes: manifestBytes.Length - 1);
        Add("manifest.json indented, signed as it is", Mismatch, new(Files, VerifyFindingCode.ManifestNotCanonical, PackageV1.ManifestPath),
            replace: Signing(Bytes(JsonNode.Parse(manifestBytes)!.ToJsonString(PackageVectors.Format))));
        Add("manifest.json indented, not signed again", Mismatch, new(Files, VerifyFindingCode.ManifestNotCanonical, PackageV1.ManifestPath),
            replace: [(PackageV1.ManifestPath, Bytes(JsonNode.Parse(manifestBytes)!.ToJsonString(PackageVectors.Format)))]);
        Add("a manifest of another kind, signed", Mismatch, new(Files, VerifyFindingCode.ManifestMalformed, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node => node["kind"] = "Other")));
        Add("a manifest whose v is the text \"2\", signed", Mismatch, new(Files, VerifyFindingCode.ManifestMalformed, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node => node["v"] = "2")));
        Add("a manifest with its files in reverse order, signed", Mismatch, new(Files, VerifyFindingCode.ManifestNotSorted, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node =>
            {
                var reversed = node["files"]!.AsArray().Select(static file => file!.DeepClone()).Reverse().ToArray();
                node["files"] = new JsonArray(reversed);
            })));
        Add("a manifest whose scope ends before it starts, signed", Mismatch, new(Files, VerifyFindingCode.ManifestInconsistent, PackageV1.ManifestPath),
            replace: Signing(Mutate(static node => node["scope"]!["from"] = "2027-01-19")));
        Add("a manifest of version 2, signed: not evaluated", Incomplete, null, replace: Signing(Mutate(static node => node["v"] = 2)));

        // Step 2: manifest.jws.
        Add("without manifest.jws", Mismatch, new(Signature, VerifyFindingCode.MissingSignature, PackageV1.SignaturePath), remove: [PackageV1.SignaturePath]);
        Add("manifest.jws twice", Mismatch, new(Files, VerifyFindingCode.DuplicateEntry, PackageV1.SignaturePath), add: [(PackageV1.SignaturePath, Content(PackageV1.SignaturePath))]);
        Add("manifest.jws unreadable", Mismatch, new(Signature, VerifyFindingCode.UnreadableEntry, PackageV1.SignaturePath), unreadable: [PackageV1.SignaturePath]);
        Add("manifest.jws larger than the limit of memory", Mismatch, new(Signature, VerifyFindingCode.TooLarge, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, [.. Enumerable.Repeat((byte)'A', ledger.Length + 1)])], maxEntryBytes: ledger.Length);
        Add("manifest.jws that is not a JWS, without keys", Mismatch, new(Signature, VerifyFindingCode.MalformedJws, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Bytes("not a signature"))], keys: null);
        Add("a header that is not canonical", Mismatch, new(Signature, VerifyFindingCode.NotCanonicalHeader, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Jws("{\"kid\":\"export-signing-v1\",\"alg\":\"ES256\"}", new byte[64]))]);
        Add("a header of ES384", Mismatch, new(Signature, VerifyFindingCode.UnsupportedHeader, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Jws("{\"alg\":\"ES384\",\"kid\":\"export-signing-v1\"}", new byte[64]))]);
        Add("a signature with r = 0", Mismatch, new(Signature, VerifyFindingCode.MalformedSignature, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Jws(Text(ManifestSignatureV1.ProtectedHeader(Kid1)), new byte[64]))]);
        Add("signed with v3, a kid not published", Mismatch, new(Signature, VerifyFindingCode.UnknownKid, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Signed(Kid3, Key3, manifestBytes))]);
        Add("signed with v3, without keys: not evaluated", Incomplete, null, replace: [(PackageV1.SignaturePath, Signed(Kid3, Key3, manifestBytes))], keys: null);
        Add("the key of v1 published off the curve", Mismatch, new(Signature, VerifyFindingCode.MalformedKey, PackageV1.SignaturePath), keys: "v1 off the curve");
        Add("signed with another key under the kid of v1", Mismatch, new(Signature, VerifyFindingCode.BadSignature, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Signed(Kid1, Attacker, manifestBytes))]);
        Add("signed with v1 over another manifest", Mismatch, new(Signature, VerifyFindingCode.BadSignature, PackageV1.SignaturePath),
            replace: [(PackageV1.SignaturePath, Signed(Kid1, Key1, rowsAltered.Canonicalize()))]);

        // Step 3: the chains. A line carries no hash, so a changed line is seen at the next checkpoint: fromSeq is the first seq after the last one that
        // matched.
        Add("an entry of A changed (seq 4), listed and signed: seen at the leaf of 2027-01-15 (TST-041)", Mismatch,
            new(Chains, VerifyFindingCode.LeafMismatch, ledgerA, 6, 3),
            change: Edit([(ledgerA, LedgerOfA(seq => seq == 4 ? VerifyPackage.Entry(VerifyPackage.Tenant, a, 4, variant: 1) : world.Line(a, seq)))]));
        Add("an entry of A changed (seq 4), not signed again: step 1 sees the file and the chain names the worker (TST-041)", Mismatch,
            new(Files, VerifyFindingCode.Sha256Mismatch, ledgerA),
            replace: [(ledgerA, LedgerOfA(seq => seq == 4 ? VerifyPackage.Entry(VerifyPackage.Tenant, a, 4, variant: 1) : world.Line(a, seq)))],
            chainBreak: new(Chains, VerifyFindingCode.LeafMismatch, ledgerA, 6, 3));
        Add("an entry of A changed after its last proven day (seq 11): only the cutoff sees it", Mismatch,
            new(Chains, VerifyFindingCode.CutoffMismatch, ledgerA, 12, 11),
            change: Edit([(ledgerA, LedgerOfA(seq => seq == 11 ? VerifyPackage.Entry(VerifyPackage.Tenant, a, 11, variant: 1) : world.Line(a, seq)))]));
        Add("an entry of B changed (seq 4): from the leaf of its base day", Mismatch, new(Chains, VerifyFindingCode.LeafMismatch, ledgerB, 4, 3),
            change: Edit([(ledgerB, VerifyPackage.Ledger([world.Line(b, 3), VerifyPackage.Entry(VerifyPackage.Tenant, b, 4, variant: 1), world.Line(b, 5)]))]));
        Add("an entry of another tenant in the chain of A (seq 8)", Mismatch, new(Chains, VerifyFindingCode.WrongChain, ledgerA, 8, 8),
            change: Edit([(ledgerA, LedgerOfA(seq => seq == 8 ? VerifyPackage.Entry(VerifyPackage.OtherTenant, a, 8) : world.Line(a, seq)))]));
        Add("an entry of another worker in the chain of A (seq 3, the one of B)", Mismatch, new(Chains, VerifyFindingCode.WrongChain, ledgerA, 3, 3),
            change: Edit([(ledgerA, LedgerOfA(seq => world.Line(seq == 3 ? b : a, seq)))]));
        Add("a line of A removed (seq 8)", Mismatch, new(Chains, VerifyFindingCode.SeqMismatch, ledgerA, 8, 8),
            change: Edit([(ledgerA, LedgerOfA(seq => seq == 8 ? null : world.Line(a, seq)))]));
        Add("a line of A repeated (seq 5)", Mismatch, new(Chains, VerifyFindingCode.SeqMismatch, ledgerA, 6, 6),
            change: Edit([(ledgerA, VerifyPackage.Ledger([.. VerifyPackage.Seqs(1, 5).Append(5).Concat(VerifyPackage.Seqs(6, 12)).Select(seq => world.Line(a, seq))]))]));
        Add("the last line of A removed", Mismatch, new(Chains, VerifyFindingCode.MissingEntries, ledgerA, 12, 12),
            change: Edit([(ledgerA, LedgerOfA(seq => seq == 12 ? null : world.Line(a, seq)))]));
        Add("a line after the last seq of A (seq 13)", Mismatch, new(Chains, VerifyFindingCode.ExtraEntries, ledgerA, 12, 12),
            change: Edit([(ledgerA, VerifyPackage.Ledger([.. VerifyPackage.Seqs(1, 12).Select(seq => world.Line(a, seq)), VerifyPackage.Entry(VerifyPackage.Tenant, a, 13)]))]));
        Add("a line of A that is canonical JSON but not an entry (seq 9)", Mismatch, new(Chains, VerifyFindingCode.MalformedEntry, ledgerA, 9, 9),
            change: Edit([(ledgerA, LedgerOfA(seq => seq == 9 ? Bytes("{\"seq\":9}") : world.Line(a, seq)))]));
        Add("the base of B on 2027-01-15, whose leaf is seq 4 and not 2", Mismatch, new(Chains, VerifyFindingCode.BaseNotLeaf, ledgerB, 3, 3),
            change: Edit([], m => m with { Ledger = [m.Ledger[0], new ManifestLedgerV1(b, [new ManifestSegmentV1(3, 5, VerifyPackage.Day1)])] }));
        Add("the proof of the base of B removed, signed without it", Mismatch, new(Files, VerifyFindingCode.BaseProofNotListed, pb0),
            change: Edit([(pb0, null)]), chainBreak: new(Chains, VerifyFindingCode.MissingBase, ledgerB, 3, 3));
        Add("the cutoff of A with the hash of seq 11, signed", Mismatch, new(Chains, VerifyFindingCode.CutoffMismatch, ledgerA, 12, 11),
            change: Edit([], m => m with { Cutoff = m.Cutoff with { Chains = [new ManifestChainV1(a, 12, world.EntryHash(a, 11)), m.Cutoff.Chains[1], m.Cutoff.Chains[2]] } }));

        // SUPUESTO 35 of the plan (PREGUNTA ABIERTA 12 of ADR-IMP-012): a segment that ends after its last checkpoint and before the cutoff, as the
        // honest writer makes it when the period ends on a day not yet anchored, is not checked after that checkpoint; only the signature protects it.
        // Today it gives 3 without a chain break, as an intact package: the decision of that question, before 31c-2 allows 0, regenerates this case.
        var hashOfB7 = LedgerV1.EntryHash(world.EntryHash(b, 6), VerifyPackage.Entry(VerifyPackage.Tenant, b, 7));
        Add("a segment of B from 3 to 6, past its last proven day (seq 5) and before its cutoff (seq 7, not in the package), seq 6 changed and signed: "
            + "not seen (SUPUESTO 35)", Incomplete, null,
            change: Edit(
                [(ledgerB, VerifyPackage.Ledger([world.Line(b, 3), world.Line(b, 4), world.Line(b, 5), VerifyPackage.Entry(VerifyPackage.Tenant, b, 6, variant: 1)]))],
                m => m with
                {
                    Cutoff = m.Cutoff with { Chains = [m.Cutoff.Chains[0], m.Cutoff.Chains[1], new ManifestChainV1(b, 7, hashOfB7)] },
                    Ledger = [m.Ledger[0], new ManifestLedgerV1(b, [new ManifestSegmentV1(3, 6, VerifyPackage.Day0)])],
                }));
        Add("a file under ledger/ of no chain, listed and signed", Mismatch, new(Chains, VerifyFindingCode.UnexpectedFile, "ledger/notas.txt"),
            change: Edit([("ledger/notas.txt", Bytes("notas\n"))]));
        Add("a file under ledger/ of no chain that sorts before the chains, and an entry of A changed (seq 4), listed and signed: the chain break is A's",
            Mismatch, new(Chains, VerifyFindingCode.UnexpectedFile, "ledger/0.txt"),
            change: Edit([("ledger/0.txt", Bytes("notas\n")), (ledgerA, LedgerOfA(seq => seq == 4 ? VerifyPackage.Entry(VerifyPackage.Tenant, a, 4, variant: 1) : world.Line(a, seq)))]),
            chainBreak: new(Chains, VerifyFindingCode.LeafMismatch, ledgerA, 6, 3));
        Add("the ledger file of A, a proof and an anchor unreadable", Mismatch, new(Files, VerifyFindingCode.UnreadableEntry, an1),
            unreadable: [ledgerA, pa1, an1], chainBreak: new(Chains, VerifyFindingCode.UnreadableEntry, ledgerA, 1, 1));

        // Step 4: the proofs.
        Add("the proof of A of 2027-01-15 replaced by its proof of 2027-01-17, signed", Mismatch, new(Proofs, VerifyFindingCode.WrongDate, pa1),
            change: Edit([(pa1, proofA3)]));
        Add("the proof of B of 2027-01-15 in the place of the one of A, signed", Mismatch, new(Proofs, VerifyFindingCode.WrongEmployee, pa1),
            change: Edit([(pa1, proofB1)]));
        Add("a proof of another tenant, signed", Mismatch, new(Proofs, VerifyFindingCode.WrongTenant, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["tenant"] = LedgerV1.FormatId(VerifyPackage.OtherTenant)))]));
        Add("a proof indented, signed", Mismatch, new(Proofs, VerifyFindingCode.ProofNotCanonical, pa1),
            change: Edit([(pa1, Bytes(JsonNode.Parse(proofA1)!.ToJsonString(PackageVectors.Format)))]));
        Add("a proof of version 2, signed", Mismatch, new(Proofs, VerifyFindingCode.MalformedProof, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["v"] = 2))]));
        Add("a proof under another employer of its day, signed", Mismatch, new(Proofs, VerifyFindingCode.WrongEmployer, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["employer"] = LedgerV1.FormatId(VerifyPackage.Employer2)))]));
        Add("a proof with another leafCount, signed", Mismatch, new(Proofs, VerifyFindingCode.LeafCountMismatch, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["leafCount"] = 4))]));
        Add("a proof with another tenantLeafCount, signed", Mismatch, new(Proofs, VerifyFindingCode.TenantLeafCountMismatch, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["tenantLeafCount"] = 4))]));
        Add("a proof with another leafIndex, signed", Mismatch, new(Proofs, VerifyFindingCode.LeafPathMismatch, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["leafIndex"] = 0))]));
        Add("a proof with another tenantPath, signed", Mismatch, new(Proofs, VerifyFindingCode.TenantPathMismatch, pa1),
            change: Edit([(pa1, ProofWith(proofA1, static node => node["tenantPath"]![0] = new string('0', 64)))]));
        Add("a file under pruebas/ that is not the proof of a day and a worker, listed and signed", Mismatch, new(Proofs, VerifyFindingCode.UnexpectedFile, "pruebas/indice.json"),
            change: Edit([("pruebas/indice.json", Bytes("{}"))]));
        Add("the range of anchors without the last day, which has a proof", Mismatch, new(Proofs, VerifyFindingCode.MissingAnchor, pa3),
            change: Edit([(an3, null)], m => m with { Anchors = m.Anchors! with { To = VerifyPackage.Day2 } }));
        Add("anchors null in the manifest, the proofs and the anchors still listed, signed", Mismatch, new(Proofs, VerifyFindingCode.MissingAnchor, pa0),
            change: Edit([], static m => m with { Anchors = null }));
        Add("an anchor missing from the package (a day missing)", Mismatch, new(Files, VerifyFindingCode.MissingFile, an2), remove: [an2],
            chainBreak: new(Proofs, VerifyFindingCode.MissingAnchor, pb2));
        Add("an anchor twice in the package", Mismatch, new(Files, VerifyFindingCode.DuplicateEntry, an1), add: [(an1, anchorBytes[1])],
            chainBreak: new(Proofs, VerifyFindingCode.MissingAnchor, pa1));

        // Step 5: the anchors, and the anchors that proofs name.
        var rewritten = world.Anchor(VerifyPackage.Day2, AnchorDocumentV1.Sha256(anchorBytes[1]), VerifyPackage.Audit(VerifyPackage.Day2, variant: 1));
        Add("the anchor of 2027-01-16 rewritten with another audit head, and the proof of its day made again from it", Mismatch,
            new(Anchors, VerifyFindingCode.PrevAnchorMismatch, an3), change: Edit([(an2, rewritten.Canonicalize()), (pb2, world.Proof(rewritten, b))]));
        Add("the anchor of 2027-01-16 rewritten with another audit head, the proof of its day not", Mismatch,
            new(Proofs, VerifyFindingCode.AnchorSha256Mismatch, pb2), change: Edit([(an2, rewritten.Canonicalize())]));
        var indented = Bytes(JsonNode.Parse(anchorBytes[1])!.ToJsonString(PackageVectors.Format));
        Add("the anchor of 2027-01-15 indented, and the proofs of its day naming it", Mismatch, new(Proofs, VerifyFindingCode.AnchorNotCanonical, pa1),
            change: Edit([(an1, indented), (pa1, Naming(proofA1, indented)), (pb1, Naming(proofB1, indented))]));
        var version2 = AnchorWith(anchorBytes[0], static node => node["v"] = 2);
        Add("the anchor of 2027-01-14 of version 2, and the proofs of its day naming it: no start of the anchors", Mismatch,
            new(Proofs, VerifyFindingCode.MalformedAnchor, pa0),
            change: Edit([(an0, version2), (pa0, Naming(Content(pa0), version2)), (pb0, Naming(Content(pb0), version2))]));
        Add("the anchor of 2027-01-14 of another tenant", Mismatch, new(Proofs, VerifyFindingCode.AnchorSha256Mismatch, pa0),
            change: Edit([(an0, AnchorWith(anchorBytes[0], static node => node["tenant"] = LedgerV1.FormatId(VerifyPackage.OtherTenant)))]));
        Add("the anchor of 2027-01-17 with another tenantRoot", Mismatch, new(Proofs, VerifyFindingCode.AnchorSha256Mismatch, pa3),
            change: Edit([(an3, AnchorWith(anchorBytes[3], static node => node["tenantRoot"] = new string('0', 64)))]));
        Add("files under anclajes/ outside the range, listed and signed", Mismatch, new(Anchors, VerifyFindingCode.UnexpectedFile, "anclajes/2027-01-18.json"),
            change: Edit([("anclajes/2027-01-18.json", anchorBytes[3]), ("anclajes/LEEME.txt", Bytes("anclas\n"))]));

        // Every step.
        Add("an empty package", Mismatch, new(Files, VerifyFindingCode.MissingManifest, PackageV1.ManifestPath), remove: [.. package.Select(static entry => entry.Path)]);
        Add("only manifest.json and manifest.jws", Mismatch, new(Files, VerifyFindingCode.MissingFile, "LEEME.txt"),
            remove: [.. manifest.Files.Select(static file => file.Path)], chainBreak: new(Chains, VerifyFindingCode.MissingFile, ledgerA, 1, 1));

        return new JsonObject
        {
            ["spec"] = VerifyReportV1.Specification,
            ["description"] =
                "El reporte de jornada-verify sobre un paquete probatorio (BLK-F1-031 partes 31a-1 y 31a-2, ADR-IMP-012; 05 §5.7, RF-AUT-003, "
                + "RF-AUT-004, TST-041, TST-045). 'package': las entradas del paquete (ruta y bytes en base64url sin relleno), en su orden: un paquete "
                + "coherente de un tenant (las cadenas de dos trabajadores, una desde su génesis y otra desde la hoja de su día base, sus pruebas y los "
                + "anclajes de 2027-01-14 a 2027-01-17), su manifest.json y un manifest.jws firmado con la llave de prueba v1 de vectors/signature-v1. "
                + "'jwks': los JWK Set de los casos, por nombre ('published' es el de vectors/signature-v1). Cada caso quita ('remove', todas las "
                + "entradas de esa ruta), agrega ('add', una entrada más aunque la ruta exista) o reemplaza ('replace', todas las entradas de esa "
                + "ruta) entradas, hace ilegibles las de las rutas de 'unreadable' (abrirlas falla con un error de E/S), verifica con el JWK Set "
                + "'jwks' (null: sin llaves) y con el límite de memoria 'maxEntryBytes' (null: 256 MiB), y da el código de salida y los bytes "
                + "exactos del reporte (JCS) escrito con 'tool'. El paso 6 aún no se evalúa (NotImplemented, parte 31c-2), así que un paquete "
                + "íntegro da 3 (Incomplete) y no 0 hasta que exista.",
            ["tool"] = Tool,
            ["jwks"] = keySets,
            ["package"] = new JsonArray([.. package.Select(static entry => (JsonNode)Pair(entry.Path, entry.Content))]),
            ["cases"] = cases,
        };
    }

    /// <summary>A manifest with these files changed (null removes one), listed with their bytes and sorted; a <c>.jsonl</c> with the count of its
    /// lines (or its rows as they were, when the strict reader refuses it), a <c>.csv</c> with the rows given.</summary>
    private static ManifestV1 Listing(ManifestV1 basis, IEnumerable<(string Path, byte[]? Content)> changes, Dictionary<string, long> csvRows)
    {
        var files = basis.Files.ToDictionary(static file => file.Path, StringComparer.Ordinal);
        foreach (var (path, content) in changes)
        {
            if (content is null)
            {
                files.Remove(path);
                continue;
            }

            long? rows = path.EndsWith(".csv", StringComparison.Ordinal) ? csvRows.GetValueOrDefault(path) : null;
            if (path.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                try
                {
                    rows = PackageV1.ParseLedgerLines(content).Count;
                }
                catch (LedgerFormatException)
                {
                    rows = files.GetValueOrDefault(path)?.Rows;
                }
            }

            files[path] = ManifestFileV1.Create(path, content, rows);
        }

        return basis with { Files = [.. files.Values.OrderBy(static file => file.Path, StringComparer.Ordinal)] };
    }

    // A proof whose anchorSha256 is the SHA-256 of these bytes of its anchor.
    private static byte[] Naming(byte[] proof, byte[] anchor)
    {
        var node = JsonNode.Parse(proof)!.AsObject();
        node["anchorSha256"] = Convert.ToHexStringLower(AnchorDocumentV1.Sha256(anchor));
        return Jcs.Canonicalize(node);
    }

    // An anchor changed, still canonical.
    private static byte[] AnchorWith(byte[] anchor, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(anchor)!.AsObject();
        change(node);
        return Jcs.Canonicalize(node);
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
        Expect? firstBreak,
        Expect? chainBreak)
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
        var got = Expect.Of(report.FirstBreak);
        var gotChain = Expect.Of(report.ChainBreak);
        if (report.ExitCode != exitCode || got != firstBreak || gotChain != chainBreak)
        {
            throw new InvalidOperationException(
                $"The verify case '{name}' gives {report.ExitCode} at {got} (chain {gotChain}), not {exitCode} at {firstBreak} (chain {chainBreak}).");
        }

        vector["expected"] = new JsonObject { ["exitCode"] = exitCode, ["report"] = Text(report.Canonicalize()) };
        return vector;
    }

    /// <summary>A break a case gives, written by hand: its step, its code, its path and, for a chain, its <c>seq</c> and <c>fromSeq</c>.</summary>
    private sealed record Expect(VerifyStep Step, VerifyFindingCode Code, string Path, long? Seq = null, long? FromSeq = null)
    {
        internal static Expect? Of(VerifyBreakV1? found) =>
            found is null ? null : new Expect(found.Step, found.Finding.Code, found.Finding.Path, found.Finding.Seq, found.Finding.FromSeq);
    }

    /// <summary>The entries a case removes, adds and replaces.</summary>
    private sealed record Change(string[] Remove, (string Path, byte[] Content)[] Add, (string Path, byte[] Content)[] Replace);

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

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
