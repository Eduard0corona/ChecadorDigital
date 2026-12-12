using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The generator of the golden vectors of <c>vectors/package-v1</c> (<c>jornada-proof/v1</c> and <c>jornada-manifest/v1</c>, BLK-F1-030 part 30a-1).
/// Every case is built here, deterministically, from the anchors of <c>vectors/anchor-v1</c> and the chain of <c>vectors/v1</c> with the builders of
/// <c>Jornada.Verifier</c>, and its expected verdict is written here by hand, case by case: the generator refuses to write a case whose verdict is
/// another. <see cref="PackageGoldenVectorTests"/> checks that the committed files are exactly what this builds, and rewrites them with
/// <c>JORNADA_WRITE_VECTORS=1</c>. The reference verifier in Python recomputes every verdict on its own, without this code.
/// </summary>
internal static class PackageVectors
{
    /// <summary>The format of the files: indented by 2, without escaping what JSON does not require, as the other vectors.</summary>
    internal static readonly JsonSerializerOptions Format = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string Tenant = "0193c1c4-1111-7000-8000-000000000001";
    private const string EmployerA = "0193c1c5-aaaa-7000-8000-ffffffffffff";
    private const string Employer0 = "0193c1c5-0000-7000-8000-000000000001";
    private const string Worker3 = "0193c1d0-0003-7000-8000-000000000003";
    private const string Worker4 = "0193c1d0-0004-7000-8000-000000000005";
    private const string Worker5 = "0193c1d0-0005-7000-8000-000000000001";
    private const string Day1 = "2027-01-15";
    private const string Day2 = "2027-01-16";
    private const string Day3 = "2027-01-17";
    private const string Emoji = "\U0001F600";

    /// <summary>The three files of the vectors, by name.</summary>
    internal static IReadOnlyDictionary<string, JsonObject> Build()
    {
        var anchorChain = Load("anchor-v1", "chain.json");
        var (proofs, built) = Proofs(anchorChain);
        return new Dictionary<string, JsonObject>(StringComparer.Ordinal)
        {
            ["proof.json"] = proofs,
            ["manifest.json"] = Manifests(),
            ["files.json"] = Files(anchorChain, built, Load("v1", "chain.json")),
        };
    }

    // --- jornada-proof/v1 ---------------------------------------------------------------------------------------------------------------------------

    private static (JsonObject Vectors, Dictionary<string, string> Proofs) Proofs(JsonObject anchorChain)
    {
        var anchors = new JsonObject();
        var proofs = new JsonArray();
        var cases = new JsonArray();
        var built = new Dictionary<string, string>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var day in anchorChain["days"]!.AsArray())
        {
            var date = day!["date"]!.GetValue<string>();
            var text = day["anchor"]!.GetValue<string>();
            anchors[date] = text;
            texts[date] = text;
            var document = AnchorDocumentV1.Parse(Bytes(text));
            foreach (var vector in day["employers"]!.AsArray())
            {
                var employer = vector!["employer"]!.GetValue<string>();
                var leaves = vector["leaves"]!.AsArray().Select(static leaf => new AnchorLeafV1(
                    Guid.Parse(leaf!["employee"]!.GetValue<string>()),
                    leaf["seq"]!.GetValue<long>(),
                    Convert.FromHexString(leaf["entryHash"]!.GetValue<string>()))).ToList();
                foreach (var leaf in AnchorV1.OrderLeaves(leaves))
                {
                    var employee = LedgerV1.FormatId(leaf.Employee);
                    var proof = Text(ProofV1.Create(document, Guid.Parse(employer), leaves, leaf.Employee).Canonicalize());
                    var name = $"{date} {employer} {employee}";
                    built[name] = proof;
                    proofs.Add(new JsonObject
                    {
                        ["name"] = name,
                        ["date"] = date,
                        ["employer"] = employer,
                        ["employee"] = employee,
                        ["leaves"] = vector["leaves"]!.DeepClone(),
                        ["proof"] = proof,
                    });
                    cases.Add(ProofCase($"valid {name}", proof, text, null));
                }
            }
        }

        var p = built[$"{Day1} {EmployerA} {Worker3}"];
        var single = built[$"{Day3} {Employer0} 0193c1d0-000a-7000-8000-000000000002"];
        var a1 = texts[Day1];
        var a2 = texts[Day2];
        var a3 = texts[Day3];
        var otherTenant = "0193c1c4-2222-7000-8000-000000000001";
        var auditPath = Strings(Object(p)["auditPath"]!);
        var tenantPath = Strings(Object(p)["tenantPath"]!);
        string Altered(string hash) => (hash[0] == '0' ? "1" : "0") + hash[1..];
        string Named(string proof, string anchor) => Mutate(proof, node => node["anchorSha256"] = Hex(SHA256.HashData(Bytes(anchor))));

        void Add(string name, string proof, string anchor, ProofBreak? expected) => cases.Add(ProofCase(name, proof, anchor, expected));
        void Malformed(string name, Action<JsonObject> change) => Add(name, Mutate(p, change), a1, ProofBreak.MalformedProof);

        // The bytes of the proof.
        Add("proof with whitespace", Pretty(p), a1, ProofBreak.NotCanonical);
        Add("proof with its keys out of order", "{\"v\":1," + p[1..].Replace(",\"v\":1}", "}", StringComparison.Ordinal), a1, ProofBreak.NotCanonical);
        Add("proof with a final line feed", p + "\n", a1, ProofBreak.NotCanonical);
        Add("proof that is not JSON", "not a proof", a1, ProofBreak.NotCanonical);
        Add("proof with an index written 2.0", p.Replace("\"leafIndex\":2", "\"leafIndex\":2.0", StringComparison.Ordinal), a1, ProofBreak.NotCanonical);
        Add("proof that is an empty file", "", a1, ProofBreak.NotCanonical);

        // Canonical JSON that is not a proof of version 1.
        Malformed("proof with an extra key", node => node["root"] = Hex(SHA256.HashData([])));
        Malformed("proof without anchorSha256", node => node.Remove("anchorSha256"));
        Malformed("proof of version 2", node => node["v"] = 2);
        Malformed("proof with v as a string", node => node["v"] = "1");
        Add("proof that is an array", "[" + p + "]", a1, ProofBreak.MalformedProof);
        Malformed("tenant in uppercase", node => node["tenant"] = node["tenant"]!.GetValue<string>().ToUpperInvariant());
        Malformed("employer without hyphens", node => node["employer"] = node["employer"]!.GetValue<string>().Replace("-", "", StringComparison.Ordinal));
        Malformed("date that does not exist", node => node["date"] = "2027-02-30");
        Malformed("date without its zeros", node => node["date"] = "2027-1-15");
        Malformed("date as an instant", node => node["date"] = "2027-01-15T00:00:00.000Z");
        Malformed("leaf with an extra key", node => node["leaf"]!["employer"] = EmployerA);
        Malformed("leaf with seq 0", node => node["leaf"]!["seq"] = 0);
        Malformed("leaf with its hash in uppercase", node => node["leaf"]!["entryHash"] = node["leaf"]!["entryHash"]!.GetValue<string>().ToUpperInvariant());
        Malformed("leaf as the text of its canonical form", node => node["leaf"] = Canonical(node["leaf"]!));
        Malformed("leafIndex -1", node => node["leafIndex"] = -1);
        Malformed("leafIndex 2^31", node => node["leafIndex"] = 2_147_483_648L);
        Malformed("leafCount 0", node => node["leafCount"] = 0);
        Malformed("employerIndex as a string", node => node["employerIndex"] = "1");
        Malformed("tenantLeafCount 0", node => node["tenantLeafCount"] = 0);
        Malformed("auditPath as one string", node => node["auditPath"] = string.Concat(auditPath));
        Malformed("auditPath with a hash of 63 digits", node => node["auditPath"]![0] = auditPath[0][..63]);
        Malformed("auditPath with a hash in uppercase", node => node["auditPath"]![1] = auditPath[1].ToUpperInvariant());
        Malformed("tenantPath with a null", node => node["tenantPath"]![0] = null);
        Malformed("anchorSha256 in base64url", node => node["anchorSha256"] = Base64Url.EncodeToString(SHA256.HashData(Bytes(a1))));
        Malformed("anchorSha256 in uppercase", node => node["anchorSha256"] = node["anchorSha256"]!.GetValue<string>().ToUpperInvariant());

        // The anchor the proof names.
        Add("anchor of another day", p, a3, ProofBreak.AnchorSha256Mismatch);
        Add("anchor with one hex digit of its tenantRoot changed", p, AlterRoot(a1), ProofBreak.AnchorSha256Mismatch);
        Add("anchor with a final line feed", p, a1 + "\n", ProofBreak.AnchorSha256Mismatch);
        Add("anchor not canonical, named by its hash", Named(p, Pretty(a1)), Pretty(a1), ProofBreak.AnchorNotCanonical);
        Add("anchor that is not JSON, named by its hash", Named(p, "not an anchor"), "not an anchor", ProofBreak.AnchorNotCanonical);
        var version2 = Mutate(a1, node => node["v"] = 2);
        Add("anchor of version 2, named by its hash", Named(p, version2), version2, ProofBreak.MalformedAnchor);
        var rootless = Mutate(a1, node => node.Remove("tenantRoot"));
        Add("anchor without tenantRoot, named by its hash", Named(p, rootless), rootless, ProofBreak.MalformedAnchor);

        // The document of the day.
        var foreign = Mutate(a1, node => node["tenant"] = otherTenant);
        Add("proof of another tenant", Mutate(p, node => node["tenant"] = otherTenant), a1, ProofBreak.WrongTenant);
        Add("anchor of another tenant, named by its hash", Named(p, foreign), foreign, ProofBreak.WrongTenant);
        Add("proof of another day", Mutate(p, node => node["date"] = Day2), a1, ProofBreak.WrongDate);
        Add("employer of the other element", Mutate(p, node => node["employer"] = Employer0), a1, ProofBreak.WrongEmployer);
        Add("employerIndex of the other element", Mutate(p, node => node["employerIndex"] = 0), a1, ProofBreak.WrongEmployer);
        Add("employerIndex of the audit head", Mutate(p, node => node["employerIndex"] = 2), a1, ProofBreak.WrongEmployer);
        Add("employerIndex past the tree", Mutate(p, node => node["employerIndex"] = 5), a1, ProofBreak.WrongEmployer);
        Add(
            "proof on a day without activity",
            Mutate(Named(p, a2), node =>
            {
                node["date"] = Day2;
                node["employerIndex"] = 0;
            }),
            a2,
            ProofBreak.WrongEmployer);
        Add("leafCount one more", Mutate(p, node => node["leafCount"] = 6), a1, ProofBreak.LeafCountMismatch);
        Add("leafCount one less", Mutate(p, node => node["leafCount"] = 4), a1, ProofBreak.LeafCountMismatch);
        Add("tenantLeafCount one more", Mutate(p, node => node["tenantLeafCount"] = 4), a1, ProofBreak.TenantLeafCountMismatch);
        Add("tenantLeafCount without the audit head", Mutate(p, node => node["tenantLeafCount"] = 2), a1, ProofBreak.TenantLeafCountMismatch);

        // The path of the leaf.
        Add("leaf with another seq", Mutate(p, node => node["leaf"]!["seq"] = 41), a1, ProofBreak.LeafPathMismatch);
        Add("leaf with another entryHash", Mutate(p, node => node["leaf"]!["entryHash"] = Altered(node["leaf"]!["entryHash"]!.GetValue<string>())), a1, ProofBreak.LeafPathMismatch);
        Add("leaf of another employee", Mutate(p, node => node["leaf"]!["employee"] = Worker5), a1, ProofBreak.LeafPathMismatch);
        Add(
            "leaf of the same employee under the other employer",
            Mutate(p, node => node["leaf"] = Object(built[$"{Day1} {Employer0} {Worker3}"])["leaf"]!.DeepClone()),
            a1,
            ProofBreak.LeafPathMismatch);
        Add("leafIndex of the leaf before", Mutate(p, node => node["leafIndex"] = 1), a1, ProofBreak.LeafPathMismatch);
        Add("leafIndex outside the tree", Mutate(p, node => node["leafIndex"] = 5), a1, ProofBreak.LeafPathMismatch);
        Add("leafIndex 2^31-1", Mutate(p, node => node["leafIndex"] = int.MaxValue), a1, ProofBreak.LeafPathMismatch);
        Add("auditPath with a node changed", Mutate(p, node => node["auditPath"]![1] = Altered(auditPath[1])), a1, ProofBreak.LeafPathMismatch);
        Add("auditPath without its last node", Mutate(p, node => node["auditPath"] = Array(auditPath[..^1])), a1, ProofBreak.LeafPathMismatch);
        Add("auditPath with one node more", Mutate(p, node => node["auditPath"] = Array([.. auditPath, auditPath[0]])), a1, ProofBreak.LeafPathMismatch);
        Add("auditPath empty", Mutate(p, node => node["auditPath"] = new JsonArray()), a1, ProofBreak.LeafPathMismatch);
        Add("auditPath in reverse", Mutate(p, node => node["auditPath"] = Array([.. Enumerable.Reverse(auditPath)])), a1, ProofBreak.LeafPathMismatch);
        Add("single leaf with a node in its auditPath", Mutate(single, node => node["auditPath"] = Array([Hex(SHA256.HashData([]))])), a3, ProofBreak.LeafPathMismatch);

        // The path of the employer.
        Add("tenantPath with a node changed", Mutate(p, node => node["tenantPath"]![0] = Altered(tenantPath[0])), a1, ProofBreak.TenantPathMismatch);
        Add("tenantPath without its last node", Mutate(p, node => node["tenantPath"] = Array(tenantPath[..^1])), a1, ProofBreak.TenantPathMismatch);
        Add("tenantPath with one node more", Mutate(p, node => node["tenantPath"] = Array([.. tenantPath, tenantPath[0]])), a1, ProofBreak.TenantPathMismatch);
        Add("tenantPath empty", Mutate(p, node => node["tenantPath"] = new JsonArray()), a1, ProofBreak.TenantPathMismatch);
        Add("tenantPath in reverse", Mutate(p, node => node["tenantPath"] = Array([.. Enumerable.Reverse(tenantPath)])), a1, ProofBreak.TenantPathMismatch);
        Add("single employer with its tenantPath empty", Mutate(single, node => node["tenantPath"] = new JsonArray()), a3, ProofBreak.TenantPathMismatch);

        // Two faults at once: the first check that fails is the verdict.
        Add("not canonical and of version 2", Pretty(Mutate(p, node => node["v"] = 2)), a1, ProofBreak.NotCanonical);
        Add("of version 2 and with the anchor of another day", Mutate(p, node => node["v"] = 2), a3, ProofBreak.MalformedProof);
        Add("anchor of another day and another tenant", Mutate(p, node => node["tenant"] = otherTenant), a3, ProofBreak.AnchorSha256Mismatch);
        Add("anchor not canonical and not named by its hash", p, Pretty(a1), ProofBreak.AnchorSha256Mismatch);
        Add("another tenant and another day", Mutate(p, node => { node["tenant"] = otherTenant; node["date"] = Day2; }), a1, ProofBreak.WrongTenant);
        Add("another day and another leafCount", Mutate(p, node => { node["date"] = Day2; node["leafCount"] = 6; }), a1, ProofBreak.WrongDate);
        Add("another employer and another leafCount", Mutate(p, node => { node["employerIndex"] = 0; node["leafCount"] = 6; }), a1, ProofBreak.WrongEmployer);
        Add("another leafCount and another tenantLeafCount", Mutate(p, node => { node["leafCount"] = 6; node["tenantLeafCount"] = 4; }), a1, ProofBreak.LeafCountMismatch);
        Add("another tenantLeafCount and another leaf", Mutate(p, node => { node["tenantLeafCount"] = 4; node["leaf"]!["seq"] = 41; }), a1, ProofBreak.TenantLeafCountMismatch);
        Add("another leaf and another tenantPath", Mutate(p, node => { node["leaf"]!["seq"] = 41; node["tenantPath"] = new JsonArray(); }), a1, ProofBreak.LeafPathMismatch);

        var vectors = new JsonObject
        {
            ["spec"] = ProofV1.Specification,
            ["description"] =
                "Pruebas de inclusión de un día (BLK-F1-030, ADR-IMP-010) sobre los documentos de vectors/anchor-v1/chain.json. 'proofs': cada hoja de "
                + "cada razón social de cada día, con las hojas de su árbol, y su prueba canónica (ProofV1.Create). 'cases': una prueba y el anchor.json "
                + "contra el que se verifica, con su primera ruptura ('break' null si prueba su hoja), en el orden de ProofV1.Verify: bytes de la "
                + "prueba, prueba v1, SHA-256 del anclaje, anclaje canónico y v1, tenant, día, razón social, leafCount, tenantLeafCount, auditPath y "
                + "tenantPath. Las versiones alteradas cambian un solo valor de la prueba de 0193c1d0-0003 bajo 0193c1c5-aaaa el 2027-01-15, salvo "
                + "las de dos fallas, que fijan el orden.",
            ["tenant"] = Tenant,
            ["anchors"] = anchors,
            ["proofs"] = proofs,
            ["cases"] = cases,
        };
        return (vectors, built);
    }

    private static JsonObject ProofCase(string name, string proof, string anchor, ProofBreak? expected)
    {
        var verdict = ProofV1.Verify(Bytes(proof), Bytes(anchor)).Break;
        if (verdict != expected)
        {
            throw new InvalidOperationException($"The proof case '{name}' gives {verdict?.ToString() ?? "a valid proof"}, not {expected?.ToString() ?? "a valid proof"}.");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["proof"] = proof,
            ["anchor"] = anchor,
            ["expected"] = new JsonObject { ["break"] = expected?.ToString() },
        };
    }

    private static string AlterRoot(string anchor)
    {
        var node = Object(anchor);
        var root = node["tenantRoot"]!.GetValue<string>();
        node["tenantRoot"] = (root[0] == '0' ? "1" : "0") + root[1..];
        return Canonical(node);
    }

    // --- jornada-manifest/v1 ------------------------------------------------------------------------------------------------------------------------

    /// <summary>The valid manifests of <c>manifest.json</c>, by name, in their order: the first is <c>full</c>. The vectors of the signature sign them.</summary>
    internal static IReadOnlyList<(string Name, string Manifest)> ValidManifests() =>
    [
        ("full", Text(FullManifest().Canonicalize())),
        ("minimal", Text(MinimalManifest().Canonicalize())),
        ("bounds", Text(BoundsManifest().Canonicalize())),
        ("ordinal order", Text(OrdinalManifest().Canonicalize())),
        ("named employees", Text((FullManifest() with
        {
            Scope = new ManifestScopeV1(new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 17), [], [Guid.Parse(Worker3), Guid.Parse(Worker5)]),
        }).Canonicalize())),
    ];

    private static JsonObject Manifests()
    {
        var manifests = ValidManifests();
        var full = manifests[0].Manifest;
        var valid = new JsonArray([.. manifests.Select(static manifest => (JsonNode)ValidManifest(manifest.Name, manifest.Manifest))]);

        var cases = new JsonArray();
        void Add(string name, string manifest, ManifestError expected) => cases.Add(ManifestCase(name, manifest, expected));
        void Change(string name, ManifestError expected, Action<JsonObject> change) => Add(name, Mutate(full, change), expected);
        void Malformed(string name, Action<JsonObject> change) => Change(name, ManifestError.Malformed, change);
        void Unsorted(string name, Action<JsonObject> change) => Change(name, ManifestError.NotSorted, change);
        void Inconsistent(string name, Action<JsonObject> change) => Change(name, ManifestError.Inconsistent, change);
        const string Csv = "datos/jornadas.csv";
        const string Marcajes = "datos/marcajes.csv";
        const string Json = "anclajes/2027-01-14.json";
        var jsonl = $"ledger/{Worker3}.jsonl";
        static int At(JsonObject manifest, string path) =>
            manifest["files"]!.AsArray().Select(static file => file!["path"]!.GetValue<string>()).ToList().IndexOf(path);
        static JsonNode File(JsonObject manifest, string path) => manifest["files"]![At(manifest, path)]!;

        // A file inserted where the ordinal order of its path puts it, so that only the rule of the case breaks.
        static void Listed(JsonObject manifest, JsonObject file)
        {
            var files = manifest["files"]!.AsArray();
            var path = file["path"]!.GetValue<string>();
            var index = files.Count(item => string.CompareOrdinal(item!["path"]!.GetValue<string>(), path) < 0);
            files.Insert(index, file);
        }
        static JsonNode Segment(JsonObject manifest, int chain, int index) => manifest["ledger"]![chain]!["segments"]![index]!;

        // The bytes.
        Add("whitespace", Pretty(full), ManifestError.NotCanonical);
        Add("keys out of order", "{\"v\":1," + full[1..].Replace(",\"v\":1,", ",", StringComparison.Ordinal), ManifestError.NotCanonical);
        Add("final line feed", full + "\n", ManifestError.NotCanonical);
        Add("not JSON", "not a manifest", ManifestError.NotCanonical);
        Add("version written 1.0", full.Replace(",\"v\":1,", ",\"v\":1.0,", StringComparison.Ordinal), ManifestError.NotCanonical);
        var size = FullManifest().Files[0].Bytes.ToString(CultureInfo.InvariantCulture);
        Add("size above 2^53-1", full.Replace($"\"bytes\":{size},", "\"bytes\":9007199254740992,", StringComparison.Ordinal), ManifestError.NotCanonical);
        Add("legal name with an escaped accent", full.Replace("Bajío", "Baj\\u00edo", StringComparison.Ordinal), ManifestError.NotCanonical);
        Add("repeated key", full.Replace("{\"anchors\":", "{\"v\":1,\"anchors\":", StringComparison.Ordinal), ManifestError.NotCanonical);

        // Phase 1: each value in its form.
        Malformed("extra key", node => node["signature"] = "none");
        Malformed("without anchors", node => node.Remove("anchors"));
        Malformed("version 2", node => node["v"] = 2);
        Malformed("version as a string", node => node["v"] = "1");
        Malformed("another kind", node => node["kind"] = "CustodyExport");
        Malformed("folio in uppercase", node => node["folio"] = node["folio"]!.GetValue<string>().ToUpperInvariant());
        Malformed("tenant without hyphens", node => node["tenant"] = Tenant.Replace("-", "", StringComparison.Ordinal));
        Malformed("generatedBy with braces", node => node["generatedBy"] = "{" + node["generatedBy"]!.GetValue<string>() + "}");
        Malformed("verificationCode in lowercase", node => node["verificationCode"] = "v7q2-k9m4-xp3d");
        Malformed("verificationCode with an I", node => node["verificationCode"] = "V7Q2-K9M4-XP3I");
        Malformed("verificationCode with a U", node => node["verificationCode"] = "V7Q2-K9U4-XP3D");
        Malformed("verificationCode without hyphens", node => node["verificationCode"] = "V7Q2K9M4XP3D");
        Malformed("verificationCode of four groups", node => node["verificationCode"] = "V7Q2-K9M4-XP3D-0000");
        Malformed("employer with an extra key", node => node["employer"]!["name"] = "Bajío");
        Malformed("legalName empty", node => node["employer"]!["legalName"] = "");
        Malformed("legalName of 255 UTF-16 code units in 254 code points", node => node["employer"]!["legalName"] = new string('A', 253) + Emoji);
        Malformed("legalName as a number", node => node["employer"]!["legalName"] = 7);
        Malformed("rfc in lowercase", node => node["employer"]!["rfc"] = "cba0101015t3");
        Malformed("rfc of 14 characters", node => node["employer"]!["rfc"] = "CBAX0101015T39");
        Malformed("rfc that starts with a digit", node => node["employer"]!["rfc"] = "1BA0101015T3");
        Malformed("registration of 10 characters", node => node["employer"]!["registrations"]![0] = "A123456789");
        Malformed("registration with a lowercase letter", node => node["employer"]!["registrations"]![0] = "a1234567890");
        Malformed("registrations as a string", node => node["employer"]!["registrations"] = "A1234567890");
        Malformed("scope from a day that does not exist", node => node["scope"]!["from"] = "2027-02-29");
        Malformed("scope to an instant", node => node["scope"]!["to"] = "2027-01-17T23:59:59.999Z");
        Malformed("work site in uppercase", node => node["scope"]!["workSites"]![0] = node["scope"]!["workSites"]![0]!.GetValue<string>().ToUpperInvariant());
        Malformed("employees empty", node => node["scope"]!["employees"] = new JsonArray());
        Malformed("employees as a string", node => node["scope"]!["employees"] = Worker3);
        Malformed("reason code with a digit", node => node["reason"]!["code"] = "Inspection2");
        Malformed("reason code of 33 letters", node => node["reason"]!["code"] = new string('A', 33));
        Malformed("reason code empty", node => node["reason"]!["code"] = "");
        Malformed("reference empty", node => node["reason"]!["reference"] = "");
        Malformed("reference of 501 UTF-16 code units in 251 code points", node => node["reason"]!["reference"] = string.Concat(Enumerable.Repeat(Emoji, 250)) + "a");
        Malformed("reference null", node => node["reason"]!["reference"] = null);
        Malformed("coordinates as a string", node => node["sensitive"]!["coordinates"] = "false");
        Malformed("selfies as a number", node => node["sensitive"]!["selfies"] = 0);
        Malformed("sensitive with an extra key", node => node["sensitive"]!["justification"] = "none");
        Malformed("template code that starts with a hyphen", node => node["template"]!["code"] = "-JORNADA");
        Malformed("template code of 65 characters", node => node["template"]!["code"] = new string('S', 65));
        Malformed("template code with an underscore", node => node["template"]!["code"] = "JORNADA_PROPIA");
        Malformed("template version 0", node => node["template"]!["version"] = 0);
        Malformed("template version 2^31", node => node["template"]!["version"] = 2_147_483_648L);
        Malformed("template version as a string", node => node["template"]!["version"] = "1");
        Malformed("template path with an accent", node => node["template"]!["path"] = "plantilla/jornada-propia-a\u00f1o.json");
        Malformed("template path with a space", node => node["template"]!["path"] = "plantilla/jornada propia.json");
        Malformed("template path absolute", node => node["template"]!["path"] = "/plantilla/jornada-propia-v1.json");
        Malformed("template path with ..", node => node["template"]!["path"] = "plantilla/../jornada-propia-v1.json");
        Malformed("template path ending in /", node => node["template"]!["path"] = "plantilla/");
        Malformed("template path with //", node => node["template"]!["path"] = "plantilla//jornada-propia-v1.json");
        Malformed("template path of 201 characters", node => node["template"]!["path"] = "plantilla/" + new string('p', 186) + ".json");
        Malformed("ruleSetVersion with a space", node => node["ruleSetVersions"]![0] = "rules 1");
        Malformed("ruleSetVersion of 33 characters", node => node["ruleSetVersions"]![0] = new string('0', 33));
        Malformed("ruleSetVersion empty", node => node["ruleSetVersions"]![0] = "");
        Malformed("ruleSetVersion as a number", node => node["ruleSetVersions"]![0] = 1);
        Malformed("generatedAt without milliseconds", node => node["generatedAt"] = "2027-07-01T15:30:00Z");
        Malformed("generatedAt with an offset", node => node["generatedAt"] = "2027-07-01T09:30:00.250-06:00");
        Malformed("generatedAt on a day that does not exist", node => node["generatedAt"] = "2027-02-30T15:30:00.250Z");
        Malformed("generator with a space", node => node["generator"] = "Jornada Worker/1.5.0");
        Malformed("generator of 49 characters", node => node["generator"] = new string('J', 49));
        Malformed("cutoff basis UTC", node => node["cutoff"]!["basis"] = "UTC");
        Malformed("cutoff takenAt without milliseconds", node => node["cutoff"]!["takenAt"] = "2027-07-01T15:29:58Z");
        Malformed("chain with seq -1", node => node["cutoff"]!["chains"]![1]!["seq"] = -1);
        Malformed("chain with its hash in uppercase", node => node["cutoff"]!["chains"]![0]!["entryHash"] = node["cutoff"]!["chains"]![0]!["entryHash"]!.GetValue<string>().ToUpperInvariant());
        Malformed("chain with an extra key", node => node["cutoff"]!["chains"]![0]!["employer"] = EmployerA);
        Malformed("ledger chain without segments", node => node["ledger"]![1]!["segments"] = new JsonArray());
        Malformed("segment from seq 0", node => Segment(node, 0, 0)["fromSeq"] = 0);
        Malformed("segment to seq 0", node => Segment(node, 1, 0)["toSeq"] = 0);
        Malformed("baseDate with slashes", node => Segment(node, 0, 1)["baseDate"] = "2027/01/14");
        Malformed("baseDate in month 13", node => Segment(node, 0, 1)["baseDate"] = "2027-13-14");
        Malformed("segment with an extra key", node => Segment(node, 0, 0)["employer"] = EmployerA);
        Malformed("anchors without to", node => node["anchors"]!.AsObject().Remove("to"));
        Malformed("anchors as a string", node => node["anchors"] = "2027-01-14");
        Malformed("anchors as an empty object", node => node["anchors"] = new JsonObject());
        Malformed("file manifest.json listed", node => Listed(node, FileNode("manifest.json", null)));
        Malformed("file manifest.jws listed", node => Listed(node, FileNode("manifest.jws", null)));
        Malformed("file MANIFEST.json listed (manifest.json in another case)", node => Listed(node, FileNode("MANIFEST.json", null)));
        Malformed("file Manifest.JWS listed (manifest.jws in another case)", node => Listed(node, FileNode("Manifest.JWS", null)));
        Malformed("file manifest.JSON listed (manifest.json in another case)", node => Listed(node, FileNode("manifest.JSON", null)));
        Malformed("file with a sha256 of 31 bytes", node => File(node, Json)["sha256"] = Hex(SHA256.HashData([]))[..62]);
        Malformed("file of -1 bytes", node => File(node, Json)["bytes"] = -1);
        Malformed("file with -1 rows", node => File(node, Csv)["rows"] = -1);
        Malformed("file with rows as a string", node => File(node, Csv)["rows"] = "3");
        Malformed("file path with a space", node => Listed(node, FileNode("datos/mis jornadas.csv", 1)));
        Malformed("file path with a backslash", node => Listed(node, FileNode("datos\\otras.csv", 1)));
        Malformed("file path with an accent", node => Listed(node, FileNode("datos/a\u00f1o.csv", 1)));
        Malformed("file path with an uppercase letter outside ASCII", node => Listed(node, FileNode("datos/\u00d1.txt", null)));
        Malformed("file path that starts with a dot", node => Listed(node, FileNode(".LEEME.txt", null)));
        Malformed("file with an extra key", node => File(node, Json)["contentType"] = "application/json");

        // Phase 2: each list in its order, without repeating an item.
        Unsorted("registrations out of order", node => Reverse(node["employer"]!["registrations"]!));
        Unsorted("registration repeated", node => node["employer"]!["registrations"]![1] = node["employer"]!["registrations"]![0]!.GetValue<string>());
        Unsorted("ruleSetVersions out of order", node => Reverse(node["ruleSetVersions"]!));
        Unsorted("ruleSetVersion repeated", node => node["ruleSetVersions"]![1] = node["ruleSetVersions"]![0]!.GetValue<string>());
        Unsorted("work sites out of order", node => Reverse(node["scope"]!["workSites"]!));
        Unsorted("work site repeated", node => node["scope"]!["workSites"]![1] = node["scope"]!["workSites"]![0]!.GetValue<string>());
        Unsorted("work sites sorted as SQL Server sorts a uniqueidentifier", node => node["scope"]!["workSites"] = Array(["0193c1c6-aaaa-7000-8000-000000000001", "0193c1c6-0000-7000-8000-ffffffffffff"]));
        Unsorted("employees out of order", node => node["scope"]!["employees"] = Array([Worker5, Worker3]));
        Unsorted("employee repeated", node => node["scope"]!["employees"] = Array([Worker3, Worker3]));
        Unsorted("chains out of order", node => Reverse(node["cutoff"]!["chains"]!));
        Unsorted("chain repeated", node => node["cutoff"]!["chains"]![1]!["employee"] = Worker3);
        Unsorted("ledger out of order", node => Reverse(node["ledger"]!));
        Unsorted("ledger chain repeated", node => node["ledger"]![1]!["employee"] = Worker3);
        Unsorted("segments out of order", node => Reverse(node["ledger"]![0]!["segments"]!));
        Unsorted("segments that overlap", node => Segment(node, 0, 1)["fromSeq"] = 9);
        Unsorted("segments with the same fromSeq", node =>
        {
            Segment(node, 0, 0)["toSeq"] = 1;
            Segment(node, 0, 1)["fromSeq"] = 1;
            Segment(node, 0, 1)["baseDate"] = null;
        });
        Unsorted("segment after one that ends before it starts", node =>
        {
            Segment(node, 0, 0)["fromSeq"] = 31;
            Segment(node, 0, 0)["toSeq"] = 2;
            Segment(node, 0, 0)["baseDate"] = "2027-01-13";
        });
        Unsorted("files out of order", node => Swap(node["files"]!, At(node, Csv), At(node, Marcajes)));
        Unsorted("file repeated", node => node["files"]![At(node, Marcajes)] = File(node, Csv).DeepClone());
        Unsorted("files sorted by directory and not by UTF-16 code units", node => node["files"]!.AsArray().Insert(At(node, Marcajes) + 1, FileNode("datos-extra.txt", null)));
        Unsorted("files sorted without case and not by UTF-16 code units", node =>
        {
            var leeme = File(node, "LEEME.txt").DeepClone();
            node["files"]!.AsArray().RemoveAt(At(node, "LEEME.txt"));
            node["files"]!.AsArray().Insert(At(node, jsonl) + 2, leeme);
        });
        Unsorted("file that differs from another only in case (leeme.txt and LEEME.txt)", node => Listed(node, FileNode("leeme.txt", null)));
        Unsorted("directory that differs from another only in case (Datos/ and datos/)", node => Listed(node, FileNode("Datos/jornadas.csv", 3)));
        Unsorted("extension that differs from another only in case (.CSV and .csv)", node => Listed(node, FileNode("datos/jornadas.CSV", null)));

        // Phase 3: the values that must agree with each other.
        Inconsistent("scope that ends before it starts", node => node["scope"]!["to"] = "2027-01-14");
        Inconsistent("anchors that end before they start", node => node["anchors"]!["to"] = "2027-01-13");
        Inconsistent("segment that ends before it starts", node => Segment(node, 0, 1)["toSeq"] = 29);
        Inconsistent("segment from the genesis with a baseDate", node => Segment(node, 0, 0)["baseDate"] = "2027-01-13");
        Inconsistent("segment after the genesis without a baseDate", node => Segment(node, 1, 0)["baseDate"] = null);
        Inconsistent("ledger chain without its cutoff", node => node["cutoff"]!["chains"]!.AsArray().RemoveAt(2));
        Inconsistent("segment past the cutoff", node => Segment(node, 0, 1)["toSeq"] = 41);
        Inconsistent("chain without entries with a segment", node => node["cutoff"]!["chains"]![2]!["seq"] = 0);
        Inconsistent("csv without rows", node => File(node, Csv)["rows"] = null);
        Inconsistent("jsonl without rows", node => File(node, jsonl)["rows"] = null);
        Inconsistent("json with rows", node => File(node, Json)["rows"] = 1);
        Inconsistent("txt with rows", node => File(node, "LEEME.txt")["rows"] = 0);

        // Faults in two phases: the first phase is the verdict.
        Change("malformed and out of order", ManifestError.Malformed, node =>
        {
            node["generator"] = "Jornada Worker";
            Reverse(node["files"]!);
        });
        Change("malformed and inconsistent", ManifestError.Malformed, node =>
        {
            node["template"]!["version"] = 0;
            node["scope"]!["to"] = "2027-01-14";
        });
        Change("out of order and inconsistent", ManifestError.NotSorted, node =>
        {
            Reverse(node["ruleSetVersions"]!);
            node["anchors"]!["to"] = "2027-01-13";
        });
        Change("manifest.json in another case and a file in two cases", ManifestError.Malformed, node =>
        {
            Listed(node, FileNode("Manifest.json", null));
            Listed(node, FileNode("leeme.txt", null));
        });
        Change("a file in two cases and a csv without rows", ManifestError.NotSorted, node =>
        {
            Listed(node, FileNode("leeme.txt", null));
            File(node, Csv)["rows"] = null;
        });
        Add("not canonical and malformed", Pretty(Mutate(full, node => node["v"] = 2)), ManifestError.NotCanonical);

        return new JsonObject
        {
            ["spec"] = ManifestV1.Specification,
            ["description"] =
                "Manifiestos (BLK-F1-030, ADR-IMP-010). 'valid': manifiestos que el lector acepta, con su forma canónica ('manifest') y el mismo "
                + "objeto sin canonizar ('fields'). 'cases': bytes que no son un manifiesto v1, con la primera fase que los rechaza: NotCanonical "
                + "(bytes que no son su forma canónica), Malformed (cada valor en su forma), NotSorted (cada lista en su orden, sin repetir) e "
                + "Inconsistent (valores que deben concordar). Cada caso cambia uno o dos valores del manifiesto 'full'. Los largos de legalName y "
                + "reference se cuentan en unidades UTF-16. Las rutas admiten mayúsculas ASCII (LEEME.txt), pero ninguna es manifest.json ni "
                + "manifest.jws en ninguna combinación de mayúsculas (Malformed), y no hay dos iguales sin distinguir A-Z de a-z (NotSorted). Los hashes de 'files' son el SHA-256 del texto de la ruta: el manifiesto no se compara "
                + "aquí con archivos (eso es files.json).",
            ["valid"] = valid,
            ["cases"] = cases,
        };
    }

    private static JsonObject ValidManifest(string name, string manifest)
    {
        var reading = ManifestV1.Read(Bytes(manifest));
        if (!reading.IsValid)
        {
            throw new InvalidOperationException($"The manifest '{name}' is refused: {reading.Error}.");
        }

        return new JsonObject { ["name"] = name, ["fields"] = JsonNode.Parse(manifest), ["manifest"] = manifest };
    }

    private static JsonObject ManifestCase(string name, string manifest, ManifestError expected)
    {
        var reading = ManifestV1.Read(Bytes(manifest));
        if (reading.Error != expected)
        {
            throw new InvalidOperationException($"The manifest case '{name}' gives {reading.Error?.ToString() ?? "a valid manifest"}, not {expected}.");
        }

        return new JsonObject { ["name"] = name, ["manifest"] = manifest, ["expected"] = new JsonObject { ["error"] = expected.ToString() } };
    }

    private static ManifestV1 FullManifest()
    {
        string[] paths =
        [
            "LEEME.txt", "anclajes/2027-01-14.json", "anclajes/2027-01-15.json", "anclajes/2027-01-16.json", "anclajes/2027-01-17.json", "datos/jornadas.csv",
            "datos/marcajes.csv", $"ledger/{Worker3}.jsonl", $"ledger/{Worker5}.jsonl", "plantilla/jornada-propia-v1.json",
            $"pruebas/2027-01-14/{Worker3}.json", $"pruebas/2027-01-14/{Worker5}.json", $"pruebas/2027-01-15/{Worker3}.json",
            $"pruebas/2027-01-15/{Worker5}.json", $"pruebas/2027-01-17/{Worker3}.json",
        ];
        long?[] rows = [null, null, null, null, null, 3, 7, 20, 3, null, null, null, null, null, null];
        var files = paths.Select((path, index) => new ManifestFileV1(path, SHA256.HashData(Bytes(path)), 97L * path.Length + (index * 13), rows[index])).ToList();
        return new ManifestV1(
            Guid.Parse("0193f300-0000-7000-8000-000000000030"),
            "V7Q2-K9M4-XP3D",
            Guid.Parse(Tenant),
            new ManifestEmployerV1(Guid.Parse(EmployerA), "Comercializadora del Bajío \"El Ñandú\", S.A. de C.V.", "CBA0101015T3", ["A1234567890", "Y1234567101"]),
            new ManifestScopeV1(new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 17), [Guid.Parse("0193c1c6-0001-7000-8000-000000000001"), Guid.Parse("0193c1c6-0002-7000-8000-000000000002")], null),
            new ManifestReasonV1("Inspection", "Orden de inspección STPS/123/2027 \\ \"urgente\""),
            new ManifestSensitiveV1(false, false),
            new ManifestTemplateV1("JORNADA-PROPIA", 1, "plantilla/jornada-propia-v1.json"),
            ["3f1c9a0b7d2e4f6a8b0c1d2e3f4a5b6c", "a07b5e2d9c1f3a4b6d8e0f1a2b3c4d5e"],
            "2027-07-01T15:30:00.250Z",
            Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
            "Jornada.Worker/1.5.0",
            new ManifestCutoffV1(
                "2027-07-01T15:29:58.001Z",
                [
                    new ManifestChainV1(Guid.Parse(Worker3), 40, SHA256.HashData(Bytes("entry 40 of " + Worker3))),
                    new ManifestChainV1(Guid.Parse(Worker4), 0, LedgerV1.Genesis(Guid.Parse(Tenant), Guid.Parse(Worker4))),
                    new ManifestChainV1(Guid.Parse(Worker5), 12, SHA256.HashData(Bytes("entry 12 of " + Worker5))),
                ]),
            [
                new ManifestLedgerV1(Guid.Parse(Worker3), [new ManifestSegmentV1(1, 9, null), new ManifestSegmentV1(30, 40, new DateOnly(2027, 1, 14))]),
                new ManifestLedgerV1(Guid.Parse(Worker5), [new ManifestSegmentV1(10, 12, new DateOnly(2027, 1, 14))]),
            ],
            new ManifestAnchorsV1(new DateOnly(2027, 1, 14), new DateOnly(2027, 1, 17)),
            files);
    }

    private static ManifestV1 MinimalManifest() => new(
        Guid.Parse("0193f300-0000-7000-8000-000000000031"),
        "0000-0000-0000",
        Guid.Parse(Tenant),
        new ManifestEmployerV1(Guid.Parse(Employer0), "B", "XAXX010101000", []),
        new ManifestScopeV1(new DateOnly(2027, 1, 1), new DateOnly(2027, 6, 30), [], null),
        new ManifestReasonV1("Other", "-"),
        new ManifestSensitiveV1(true, true),
        new ManifestTemplateV1("STPS-2027", 3, "plantilla/stps-2027-v3.json"),
        [],
        "2027-07-01T00:00:00.000Z",
        Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
        "J",
        new ManifestCutoffV1("2027-07-01T00:00:00.000Z", []),
        [],
        null,
        [new ManifestFileV1("LEEME.txt", SHA256.HashData([0]), 1, null), new ManifestFileV1("plantilla/stps-2027-v3.json", SHA256.HashData([]), 0, null)]);

    private static ManifestV1 BoundsManifest()
    {
        var day = new DateOnly(2027, 1, 15);
        var csv = "datos/" + new string('a', 190) + ".csv";
        return new ManifestV1(
            Guid.Parse("0193f300-0000-7000-8000-000000000032"),
            "ZZZZ-YYYY-XXXX",
            Guid.Parse(Tenant),
            new ManifestEmployerV1(Guid.Parse(EmployerA), new string('A', 252) + Emoji, "ÑA&B270115XY9", ["Z9999999999"]),
            new ManifestScopeV1(day, day, [], [Guid.Parse(Worker3)]),
            new ManifestReasonV1(new string('z', 32), string.Concat(Enumerable.Repeat(Emoji, 250))),
            new ManifestSensitiveV1(true, false),
            new ManifestTemplateV1(new string('S', 64), int.MaxValue, "plantilla/s.json"),
            [new string('~', 32)],
            "9999-12-31T23:59:59.999Z",
            Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
            "Jornada.Worker/" + new string('9', 33),
            new ManifestCutoffV1("0001-01-01T00:00:00.000Z", [new ManifestChainV1(Guid.Parse(Worker3), Jcs.MaxSafeInteger, SHA256.HashData([]))]),
            [new ManifestLedgerV1(Guid.Parse(Worker3), [new ManifestSegmentV1(Jcs.MaxSafeInteger, Jcs.MaxSafeInteger, day.AddDays(-1))])],
            new ManifestAnchorsV1(day, day),
            [
                new ManifestFileV1("LEEME.txt", SHA256.HashData([0]), 0, null),
                new ManifestFileV1(csv, SHA256.HashData(Bytes(csv)), Jcs.MaxSafeInteger, 0),
                new ManifestFileV1($"ledger/{Worker3}.jsonl", SHA256.HashData([]), 0, Jcs.MaxSafeInteger),
                new ManifestFileV1("plantilla/s.json", SHA256.HashData([]), 0, null),
            ]);
    }

    private static ManifestV1 OrdinalManifest() => MinimalManifest() with
    {
        Employer = new ManifestEmployerV1(Guid.Parse(Employer0), "B", "XAXX010101000", ["01234567890", "A1234567890"]),
        Scope = new ManifestScopeV1(
            new DateOnly(2027, 1, 1),
            new DateOnly(2027, 6, 30),
            [Guid.Parse("0193c1c6-0000-7000-8000-ffffffffffff"), Guid.Parse("0193c1c6-aaaa-7000-8000-000000000001")],
            null),
        RuleSetVersions = ["Z", "a"],
        Files =
        [
            new ManifestFileV1("LEEME.txt", SHA256.HashData([0]), 1, null),
            new ManifestFileV1("Zeta.txt", SHA256.HashData([5]), 1, null),
            new ManifestFileV1("datos-extra.txt", SHA256.HashData([1]), 1, null),
            new ManifestFileV1("datos.txt", SHA256.HashData([2]), 1, null),
            new ManifestFileV1("datos/jornadas.csv", SHA256.HashData([3]), 1, 0),
            new ManifestFileV1("datos_x.txt", SHA256.HashData([4]), 1, null),
            new ManifestFileV1("plantilla/stps-2027-v3.json", SHA256.HashData([]), 0, null),
        ],
    };

    private static JsonObject FileNode(string path, long? rows) =>
        new() { ["bytes"] = 1, ["path"] = path, ["rows"] = rows, ["sha256"] = Hex(SHA256.HashData(Bytes(path))) };

    // --- The files of a package ---------------------------------------------------------------------------------------------------------------------

    private static JsonObject Files(JsonObject anchorChain, Dictionary<string, string> proofs, JsonObject ledgerChain)
    {
        var employee = ledgerChain["employee"]!.GetValue<string>();
        var entries = ledgerChain["entries"]!.AsArray();
        var lines = entries.Select(static entry => (ReadOnlyMemory<byte>)Bytes(entry!["canonical"]!.GetValue<string>())).ToList();
        var ledger = PackageV1.LedgerLines(lines);
        var jornadas = Bytes("\ufefffecha,trabajador,inicio,fin\r\n2027-01-15,0003,2027-01-15T09:00:00.000-06:00,2027-01-15T17:00:00.000-06:00\r\n"
            + "2027-01-17,000a,2027-01-17T08:58:00.000-06:00,2027-01-17T17:03:00.000-06:00\r\n");
        var marcajes = Bytes("\ufefffolio,tipo,hora,entryHash\r\nM-0001,Entrada,2027-01-15T15:00:00.000Z,152327bf\r\nM-0002,Salida,2027-01-15T23:00:00.000Z,81e00105\r\n"
            + "M-0003,Entrada,2027-01-17T14:58:00.000Z,97380f43\r\n");
        var leeme = Bytes("Paquete probatorio de jornada. Verifique cada archivo contra manifest.json con jornada-verify.\r\n");
        var template = Bytes("{\"files\":[{\"dataset\":\"workdays\",\"format\":\"Csv\",\"name\":\"jornadas\"},{\"dataset\":\"punches\",\"format\":\"Csv\",\"name\":\"marcajes\"}]}");
        var days = anchorChain["days"]!.AsArray();

        // The order of the entries of a ZIP is not the order of the manifest.
        var package = new List<(string Path, byte[] Content, long? Rows)>
        {
            ("LEEME.txt", leeme, null),
            ("plantilla/jornada-propia-v1.json", template, null),
            ("datos/jornadas.csv", jornadas, 2),
            ("datos/marcajes.csv", marcajes, 3),
            (PackageV1.LedgerPath(Guid.Parse(employee)), ledger, lines.Count),
        };
        foreach (var day in days)
        {
            package.Add((PackageV1.AnchorPath(DateOnly.ParseExact(day!["date"]!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture)), Bytes(day["anchor"]!.GetValue<string>()), null));
        }

        // One proof per day and employee: the one of the leaf with the highest seq (0193c1d0-0003 has a leaf under each employer on 2027-01-15).
        package.Add((PackageV1.ProofPath(new DateOnly(2027, 1, 15), Guid.Parse(Worker3)), Bytes(proofs[$"{Day1} {EmployerA} {Worker3}"]), null));
        package.Add((PackageV1.ProofPath(new DateOnly(2027, 1, 17), Guid.Parse("0193c1d0-000a-7000-8000-000000000002")), Bytes(proofs[$"{Day3} {Employer0} 0193c1d0-000a-7000-8000-000000000002"]), null));

        var head = entries[^1]!;
        var manifest = new ManifestV1(
            Guid.Parse("0193f300-0000-7000-8000-000000000045"),
            "K9M4-XP3D-V7Q2",
            Guid.Parse(Tenant),
            new ManifestEmployerV1(Guid.Parse(EmployerA), "Comercializadora del Bajío, S.A. de C.V.", "CBA0101015T3", ["Y1234567101"]),
            new ManifestScopeV1(new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 17), [], null),
            new ManifestReasonV1("Lawsuit", "Expediente 1234/2027"),
            new ManifestSensitiveV1(false, false),
            new ManifestTemplateV1("JORNADA-PROPIA", 1, "plantilla/jornada-propia-v1.json"),
            ["3f1c9a0b7d2e4f6a8b0c1d2e3f4a5b6c"],
            "2027-07-01T15:30:00.250Z",
            Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
            "Jornada.Worker/1.5.0",
            new ManifestCutoffV1(
                "2027-07-01T15:29:58.001Z",
                [new ManifestChainV1(Guid.Parse(employee), head["seq"]!.GetValue<long>(), Convert.FromHexString(head["entryHash"]!.GetValue<string>()))]),
            [new ManifestLedgerV1(Guid.Parse(employee), [new ManifestSegmentV1(1, entries.Count, null)])],
            new ManifestAnchorsV1(new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 17)),
            [.. package.Select(static file => ManifestFileV1.Create(file.Path, file.Content, file.Rows)).OrderBy(static file => file.Path, StringComparer.Ordinal)]);
        var manifestText = Text(manifest.Canonicalize());

        var cases = new JsonArray();
        var marcajesAltered = (byte[])marcajes.Clone();
        marcajesAltered[^5] ^= 0x01;
        var jornadasPath = "datos/jornadas.csv";
        var marcajesPath = "datos/marcajes.csv";
        var ledgerPath = PackageV1.LedgerPath(Guid.Parse(employee));
        var proofPath = PackageV1.ProofPath(new DateOnly(2027, 1, 15), Guid.Parse(Worker3));
        void Add(string name, FileBreak? expected, int count, string? path, string[]? remove = null, (string Path, byte[] Content)[]? add = null, (string Path, byte[] Content)[]? replace = null) =>
            cases.Add(FileCase(name, manifestText, package, remove ?? [], add ?? [], replace ?? [], count, path, expected));

        Add("intact", null, package.Count, null);
        Add("intact, with the manifest and its signature", null, package.Count, null, add: [(PackageV1.ManifestPath, Bytes(manifestText)), (PackageV1.SignaturePath, Bytes("eyJhbGciOiJFUzI1NiJ9..c2lnbmF0dXJl"))]);
        Add("one byte of marcajes.csv changed (TST-045)", FileBreak.Sha256Mismatch, 5, marcajesPath, replace: [(marcajesPath, marcajesAltered)]);
        Add("a file missing", FileBreak.MissingFile, 4, jornadasPath, remove: [jornadasPath]);
        Add("LEEME.txt missing", FileBreak.MissingFile, 0, "LEEME.txt", remove: ["LEEME.txt"]);
        Add("a file extra", FileBreak.ExtraFile, 4, "datos/extra.csv", add: [("datos/extra.csv", Bytes("a\r\n"))]);
        Add("a file with one byte more", FileBreak.SizeMismatch, 6, ledgerPath, replace: [(ledgerPath, [.. ledger, (byte)'\n'])]);
        Add("a file with one byte less", FileBreak.SizeMismatch, 8, proofPath, replace: [(proofPath, Bytes(proofs[$"{Day1} {EmployerA} {Worker3}"])[..^1])]);
        Add("a file emptied", FileBreak.SizeMismatch, 2, "anclajes/2027-01-16.json", replace: [("anclajes/2027-01-16.json", [])]);
        Add("an anchor replaced by another day's", FileBreak.SizeMismatch, 1, "anclajes/2027-01-15.json", replace: [("anclajes/2027-01-15.json", Bytes(days[2]!["anchor"]!.GetValue<string>()))]);
        Add("a listed file twice", FileBreak.ExtraFile, 4, jornadasPath, add: [(jornadasPath, jornadas)]);
        Add("the manifest twice", FileBreak.ExtraFile, 7, PackageV1.ManifestPath, add: [(PackageV1.ManifestPath, Bytes(manifestText)), (PackageV1.ManifestPath, Bytes(manifestText))]);
        Add("the signature twice", FileBreak.ExtraFile, 7, PackageV1.SignaturePath, add: [(PackageV1.SignaturePath, Bytes("a")), (PackageV1.SignaturePath, Bytes("b"))]);
        Add("the manifest in another case (Manifest.json)", FileBreak.ExtraFile, 1, "Manifest.json", add: [("Manifest.json", Bytes(manifestText))]);
        Add("the signature in another case (MANIFEST.JWS)", FileBreak.ExtraFile, 1, "MANIFEST.JWS", add: [("MANIFEST.JWS", Bytes("eyJhbGciOiJFUzI1NiJ9..c2lnbmF0dXJl"))]);
        Add("leeme.txt next to the listed LEEME.txt", FileBreak.ExtraFile, 7, "leeme.txt", add: [("leeme.txt", leeme)]);
        Add("LEEME.txt in another case instead of the listed one", FileBreak.MissingFile, 0, "LEEME.txt", remove: ["LEEME.txt"], add: [("Leeme.txt", leeme)]);
        Add("a file extra that differs only in case", FileBreak.ExtraFile, 0, "Datos/jornadas.csv", add: [("Datos/jornadas.csv", jornadas)]);
        Add("a directory entry", FileBreak.ExtraFile, 4, "datos/", add: [("datos/", [])]);
        Add("a file extra with an accent", FileBreak.ExtraFile, 4, "datos/a\u00f1o.csv", add: [("datos/a\u00f1o.csv", Bytes("a\r\n"))]);
        Add("a file extra outside the package", FileBreak.ExtraFile, 0, "../datos/jornadas.csv", add: [("../datos/jornadas.csv", jornadas)]);
        Add("extra files ordered by UTF-16 code units", FileBreak.ExtraFile, package.Count, Emoji + ".txt", add: [("\ufffd.txt", Bytes("a")), (Emoji + ".txt", Bytes("b"))]);
        Add("a file missing before one changed", FileBreak.MissingFile, 2, "anclajes/2027-01-16.json", remove: ["anclajes/2027-01-16.json"], replace: [(marcajesPath, marcajesAltered)]);
        Add("a file changed before one extra", FileBreak.Sha256Mismatch, 5, marcajesPath, add: [("zz.txt", Bytes("z"))], replace: [(marcajesPath, marcajesAltered)]);
        Add("an empty package", FileBreak.MissingFile, 0, "LEEME.txt", remove: [.. package.Select(static file => file.Path)]);

        var ledgerFiles = new JsonArray();
        void Lines(string name, byte[] file, int? count) => ledgerFiles.Add(LedgerFileCase(name, file, count));
        var first = Bytes(entries[0]!["canonical"]!.GetValue<string>());
        var second = Bytes(entries[1]!["canonical"]!.GetValue<string>());
        Lines("the chain of vectors/v1", ledger, lines.Count);
        Lines("empty", [], 0);
        Lines("without its final line feed", ledger[..^1], null);
        Lines("with an empty line", [.. first, (byte)'\n', (byte)'\n', .. second, (byte)'\n'], null);
        Lines("with an empty line at the end", [.. ledger, (byte)'\n'], null);
        Lines("only a line feed", [(byte)'\n'], null);
        Lines("with CRLF", [.. first, (byte)'\r', (byte)'\n'], null);
        Lines("with a line that is not canonical", [.. Bytes(Pretty(entries[0]!["canonical"]!.GetValue<string>()).ReplaceLineEndings("")), (byte)'\n'], null);
        Lines("with a line that is not JSON", Bytes("not an entry\n"), null);
        Lines("with a BOM", [0xEF, 0xBB, 0xBF, .. first, (byte)'\n'], null);
        Lines("with a canonical value that is not an entry (the chain refuses it, not the file)", Bytes("1\n"), 1);

        return new JsonObject
        {
            ["spec"] = ManifestV1.Specification + " files",
            ["description"] =
                "Los archivos de un paquete contra su manifiesto (ManifestV1.VerifyFiles, RF-AUT-003 CA1, TST-045). 'package': las entradas del ZIP "
                + "(ruta y bytes en base64url sin relleno), en su orden; 'manifest': su manifest.json. Cada caso quita ('remove', todas las entradas "
                + "de esa ruta), agrega ('add', una entrada más aunque la ruta exista) o reemplaza ('replace') entradas, y da el primer archivo, en "
                + "orden ordinal de unidades UTF-16 sobre las rutas del manifiesto y del paquete, que falta, sobra (o está dos veces) o no coincide "
                + "en tamaño o en SHA-256, con cuántos archivos coincidieron antes ('count'). manifest.json y manifest.jws no se comparan; en otra "
                + "combinación de mayúsculas (Manifest.json) sobran, como cualquier ruta que no está listada exactamente (leeme.txt junto a LEEME.txt). Los "
                + "archivos solo se comparan con el manifiesto: no son un paquete coherente (la cadena es la de vectors/v1, de otro tenant). "
                + "'ledgerFiles': archivos ledger/{employeeId}.jsonl con su número de líneas, o null si el lector estricto los rechaza.",
            ["manifest"] = manifestText,
            ["package"] = new JsonArray([.. package.Select(static file => (JsonNode)Array([file.Path, Base64Url.EncodeToString(file.Content)]))]),
            ["cases"] = cases,
            ["ledgerFiles"] = ledgerFiles,
        };
    }

    private static JsonObject FileCase(
        string name,
        string manifest,
        List<(string Path, byte[] Content, long? Rows)> package,
        string[] remove,
        (string Path, byte[] Content)[] add,
        (string Path, byte[] Content)[] replace,
        int count,
        string? path,
        FileBreak? expected)
    {
        var entries = package.Where(file => !remove.Contains(file.Path, StringComparer.Ordinal))
            .Select(file => replace.FirstOrDefault(change => change.Path == file.Path) is { Path: not null } change ? change : (file.Path, file.Content))
            .Concat(add)
            .ToList();
        var verdict = ManifestV1.VerifyFiles(
            ManifestV1.Parse(Bytes(manifest)),
            [.. entries.Select(static entry => entry.Path)],
            wanted => entries.Where(entry => entry.Path == wanted).Select(static entry => new MemoryStream(entry.Content)).FirstOrDefault());
        if (verdict.Break != expected || verdict.Path != path || verdict.Count != count)
        {
            throw new InvalidOperationException($"The files case '{name}' gives {verdict}, not {expected} at {path} after {count}.");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["remove"] = Array(remove),
            ["add"] = new JsonArray([.. add.Select(static entry => (JsonNode)Array([entry.Path, Base64Url.EncodeToString(entry.Content)]))]),
            ["replace"] = new JsonArray([.. replace.Select(static entry => (JsonNode)Array([entry.Path, Base64Url.EncodeToString(entry.Content)]))]),
            ["expected"] = new JsonObject { ["count"] = count, ["path"] = path, ["break"] = expected?.ToString() },
        };
    }

    private static JsonObject LedgerFileCase(string name, byte[] file, int? count)
    {
        int? lines;
        try
        {
            lines = PackageV1.ParseLedgerLines(file).Count;
        }
        catch (LedgerFormatException)
        {
            lines = null;
        }

        if (lines != count)
        {
            throw new InvalidOperationException($"The ledger file '{name}' gives {lines}, not {count}.");
        }

        return new JsonObject { ["name"] = name, ["file"] = Base64Url.EncodeToString(file), ["lines"] = count };
    }

    // --- Helpers ------------------------------------------------------------------------------------------------------------------------------------

    private static JsonObject Load(string directory, string file) =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", directory, file)))!.AsObject();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static JsonObject Object(string text) => JsonNode.Parse(text)!.AsObject();

    private static string Canonical(JsonNode node) => Text(Jcs.Canonicalize(node));

    private static string Mutate(string canonical, Action<JsonObject> change)
    {
        var node = Object(canonical);
        change(node);
        return Canonical(node);
    }

    private static string Pretty(string text) => JsonNode.Parse(text)!.ToJsonString(Format);

    private static List<string> Strings(JsonNode node) => [.. node.AsArray().Select(static item => item!.GetValue<string>())];

    private static JsonArray Array(IEnumerable<string> items) => new([.. items.Select(static item => (JsonNode)item)]);

    private static void Reverse(JsonNode list)
    {
        var items = list.AsArray().Select(static item => item?.DeepClone()).Reverse().ToList();
        list.AsArray().Clear();
        foreach (var item in items)
        {
            list.AsArray().Add(item);
        }
    }

    private static void Swap(JsonNode list, int left, int right)
    {
        var array = list.AsArray();
        var first = array[left]!.DeepClone();
        array[left] = array[right]!.DeepClone();
        array[right] = first;
    }
}
