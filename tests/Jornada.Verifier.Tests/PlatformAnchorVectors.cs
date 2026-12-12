using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The generator of the golden vectors of <c>vectors/platform-anchor-v1</c> (<c>jornada-platform-anchor/v1</c>, BLK-F1-031 part 31g-1;
/// ADR-IMP-013). Every case is built here, deterministically, with the builders of <c>Jornada.Verifier</c>: four days of the platform (no tenant, one,
/// five and four), whose tenants are the one of <c>vectors/anchor-v1</c> (with its real anchors) and six more with anchors built here. The expected
/// verdict of each case is written here by hand: the generator refuses to write a case whose verdict is another.
/// <see cref="PlatformAnchorGoldenVectorTests"/> checks that the committed files are exactly what this builds, and rewrites them with
/// <c>JORNADA_WRITE_VECTORS=1</c>. The reference verifier in Python recomputes every byte and every verdict on its own, without this code.
/// </summary>
internal static class PlatformAnchorVectors
{
    internal const string TenantA = "0193c1c4-1111-7000-8000-000000000001";
    internal const string TenantB = "0193c1c4-2222-7000-8000-000000000001";
    private const string TenantC = "0193c1c4-3333-7000-8000-000000000001";
    private const string TenantD = "0193c1c4-4444-7000-8000-000000000001";
    private const string TenantE = "0193c1c4-5555-7000-8000-000000000001";
    private const string TenantF = "0193c1c4-6666-7000-8000-000000000001";
    private const string TenantG = "0193c1c4-7777-7000-8000-000000000001";
    private const string Generator = "Jornada.Worker/1.0.0";
    private const string Day14 = "2027-01-14";
    private const string Day15 = "2027-01-15";
    private const string Day16 = "2027-01-16";
    private const string Day17 = "2027-01-17";

    private static readonly string[] Tenants = [TenantA, TenantB, TenantC, TenantD, TenantE, TenantF, TenantG];

    // The tenants with an anchor each day, in the order the job would find them (not the order of the tree). C, D and E have none on the 17th, so
    // they are not in that day's tree; the 14th has no tenant at all and is the first document of the platform.
    private static readonly (string Date, string[] Tenants)[] Days =
    [
        (Day14, []),
        (Day15, [TenantA]),
        (Day16, [TenantC, TenantA, TenantE, TenantB, TenantD]),
        (Day17, [TenantG, TenantB, TenantA, TenantF]),
    ];

    /// <summary>The three files of the vectors, by name.</summary>
    internal static IReadOnlyDictionary<string, JsonObject> Build()
    {
        var anchors = Anchors();
        var days = Platform(anchors);
        return new Dictionary<string, JsonObject>(StringComparer.Ordinal)
        {
            ["chain.json"] = Chain(days),
            ["broken.json"] = Broken(days, anchors),
            ["proof.json"] = Proofs(days, anchors),
        };
    }

    // --- The days ---------------------------------------------------------------------------------------------------------------------------------

    private sealed record BuiltDay(
        string Date,
        string GeneratedAt,
        IReadOnlyList<(string Tenant, string Anchor)> Anchors,
        IReadOnlyList<PlatformLeafV1> Leaves,
        string Text,
        string LeavesText,
        IReadOnlyDictionary<string, string> Proofs);

    // The anchor.json of each tenant and day: those of anchor-v1 for A, and for the others a chain from their genesis on the days they appear.
    private static Dictionary<(string Tenant, string Date), string> Anchors()
    {
        var texts = new Dictionary<(string Tenant, string Date), string>();
        foreach (var day in Load("anchor-v1", "chain.json")["days"]!.AsArray())
        {
            texts[(TenantA, day!["date"]!.GetValue<string>())] = day["anchor"]!.GetValue<string>();
        }

        foreach (var tenant in Tenants.Where(static tenant => tenant != TenantA))
        {
            var id = Guid.Parse(tenant);
            var previous = AnchorV1.Genesis(id);
            var audit = new AnchorAuditHeadV1(0, AuditV1.Genesis(id));
            foreach (var (date, _) in Days.Where(day => day.Tenants.Contains(tenant)))
            {
                var day = Date(date);
                var bytes = AnchorDocumentV1.Create(id, day, previous, [], audit, At(day.AddDays(1), 10, texts.Count), Generator).Canonicalize();
                texts[(tenant, date)] = Text(bytes);
                previous = AnchorDocumentV1.Sha256(bytes);
            }
        }

        return texts;
    }

    private static List<BuiltDay> Platform(Dictionary<(string Tenant, string Date), string> anchors)
    {
        var days = new List<BuiltDay>();
        var previous = PlatformAnchorV1.Genesis();
        foreach (var (date, present) in Days)
        {
            var day = Date(date);
            var dayAnchors = present.Select(tenant => (Tenant: tenant, Anchor: anchors[(tenant, date)])).ToList();
            var leaves = dayAnchors.Select(static item => PlatformLeafV1.Of(Guid.Parse(item.Tenant), Bytes(item.Anchor))).ToList();
            var generatedAt = At(day.AddDays(1), 40, days.Count);
            var document = PlatformDocumentV1.Create(day, previous, leaves, generatedAt, Generator);
            var bytes = document.Canonicalize();
            var proofs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var tenant in present)
            {
                proofs[tenant] = Text(PlatformProofV1.Create(document, leaves, PlatformAnchorV1.TenantHash(Guid.Parse(tenant))).Canonicalize());
            }

            days.Add(new BuiltDay(date, LedgerV1.FormatInstant(generatedAt), dayAnchors, leaves, Text(bytes), Text(PlatformAnchorV1.LeavesFile(leaves)), proofs));
            previous = PlatformDocumentV1.Sha256(bytes);
        }

        return days;
    }

    private static JsonObject Chain(List<BuiltDay> days)
    {
        var list = new JsonArray();
        foreach (var day in days)
        {
            var ordered = PlatformAnchorV1.OrderLeaves(day.Leaves);
            var byHash = Tenants.ToDictionary(static tenant => Hex(PlatformAnchorV1.TenantHash(Guid.Parse(tenant))), static tenant => tenant, StringComparer.Ordinal);
            list.Add(new JsonObject
            {
                ["date"] = day.Date,
                ["generatedAt"] = day.GeneratedAt,
                ["generator"] = Generator,
                ["anchors"] = new JsonArray([.. day.Anchors.Select(static item => (JsonNode)new JsonObject { ["tenant"] = item.Tenant, ["anchor"] = item.Anchor })]),
                ["leaves"] = new JsonArray([.. ordered.Select(static leaf => (JsonNode)new JsonObject
                {
                    ["tenant"] = Hex(leaf.Tenant.ToArray()),
                    ["anchorSha256"] = Hex(leaf.AnchorSha256.ToArray()),
                    ["leaf"] = Text(leaf.CanonicalBytes()),
                    ["leafHash"] = Hex(leaf.Hash()),
                })]),
                ["leavesFile"] = day.LeavesText,
                ["leavesSha256"] = Hex(SHA256.HashData(Bytes(day.LeavesText))),
                ["root"] = Object(day.Text)["root"]!.GetValue<string>(),
                ["platform"] = day.Text,
                ["platformSha256"] = Hex(SHA256.HashData(Bytes(day.Text))),
                ["proofs"] = new JsonArray([.. ordered.Select(leaf => (JsonNode)new JsonObject
                {
                    ["tenant"] = byHash[Hex(leaf.Tenant.ToArray())],
                    ["proof"] = day.Proofs[byHash[Hex(leaf.Tenant.ToArray())]],
                })]),
            });
        }

        return new JsonObject
        {
            ["spec"] = PlatformAnchorV1.Specification,
            ["genesis"] = Hex(PlatformAnchorV1.Genesis()),
            ["emptyRoot"] = Hex(MerkleTree.EmptyRoot()),
            ["tenants"] = new JsonArray([.. Tenants.Select(static tenant => (JsonNode)new JsonObject
            {
                ["tenant"] = tenant,
                ["hash"] = Hex(PlatformAnchorV1.TenantHash(Guid.Parse(tenant))),
            })]),
            ["days"] = list,
        };
    }

    // --- broken.json: the chain of documents ------------------------------------------------------------------------------------------------------

    private static JsonObject Broken(List<BuiltDay> days, Dictionary<(string Tenant, string Date), string> anchors)
    {
        var cases = new JsonArray();
        var (p14, p15, p16, p17) = (days[0].Text, days[1].Text, days[2].Text, days[3].Text);
        var (l14, l15, l16, l17) = (days[0].LeavesText, days[1].LeavesText, days[2].LeavesText, days[3].LeavesText);
        string Sha(string text) => Hex(SHA256.HashData(Bytes(text)));
        var lines16 = l16.Split('\n')[..^1];
        string File(IEnumerable<string> lines) => string.Concat(lines.Select(static line => line + "\n"));

        void Add(string name, (string Platform, string? Leaves)[] documents, int count, string? brokenAt, PlatformAnchorBreak? expected,
            string? fromDate = null, string? previous = null, string? throughDate = null) =>
            cases.Add(ChainCase(name, documents, count, brokenAt, expected, fromDate, previous, throughDate));
        void First(string name, string platform, PlatformAnchorBreak expected) => Add(name, [(platform, null)], 0, null, expected);
        void Malformed(string name, Action<JsonObject> change) => First(name, Mutate(p14, change), PlatformAnchorBreak.MalformedPlatform);

        // Intact.
        Add("intact-without-leaves", [(p14, null), (p15, null), (p16, null), (p17, null)], 4, null, null, throughDate: Day17);
        Add("intact-with-leaves", [(p14, l14), (p15, l15), (p16, l16), (p17, l17)], 4, null, null, throughDate: Day17);
        Add("intact-range-after-a-trusted-day", [(p16, l16), (p17, null)], 2, null, null, Day16, Sha(p15), Day17);
        Add("intact-day-without-tenants-with-its-empty-leaves", [(p14, "")], 1, null, null, throughDate: Day14);

        // The genesis and the trusted start.
        Add("range-without-its-trusted-start", [(p16, null), (p17, null)], 0, Day16, PlatformAnchorBreak.PrevPlatformMismatch);
        Add(
            "first-document-chained-to-the-genesis-of-a-tenant",
            [(Mutate(p14, node => node["prevPlatformSha256"] = Hex(AnchorV1.Genesis(Guid.Parse(TenantA)))), null)],
            0,
            Day14,
            PlatformAnchorBreak.PrevPlatformMismatch);
        Add(
            "first-document-chained-to-zeros",
            [(Mutate(p14, node => node["prevPlatformSha256"] = new string('0', 64)), null)],
            0,
            Day14,
            PlatformAnchorBreak.PrevPlatformMismatch);

        // Days.
        Add("missing-day", [(p14, null), (p16, null)], 1, Day15, PlatformAnchorBreak.DayGap);
        Add("repeated-day", [(p14, null), (p14, null)], 1, Day15, PlatformAnchorBreak.DayGap);
        Add("days-out-of-order", [(p14, null), (p15, null), (p17, null), (p16, null)], 2, Day16, PlatformAnchorBreak.DayGap);
        Add("ends-before-the-last-day-expected", [(p14, null), (p15, null)], 2, Day16, PlatformAnchorBreak.DayGap, throughDate: Day17);
        Add("no-document-at-all", [], 0, Day14, PlatformAnchorBreak.DayGap, throughDate: Day14);

        // Links and roots.
        var rewritten15 = Mutate(p15, node => node["generatedAt"] = "2027-01-16T00:41:00.000Z");
        Add("rewritten-day-breaks-the-next-link", [(p14, null), (rewritten15, null), (p16, null), (p17, null)], 2, Day16, PlatformAnchorBreak.PrevPlatformMismatch);
        var altered16 = AlterRoot(p16);
        Add("root-altered-in-the-middle-without-leaves", [(p14, null), (p15, null), (altered16, null), (p17, null)], 3, Day17, PlatformAnchorBreak.PrevPlatformMismatch);
        Add("root-altered-in-the-last-day-without-leaves", [(p14, null), (p15, null), (p16, null), (AlterRoot(p17), null)], 4, null, null, throughDate: Day17);
        Add("root-altered-with-its-leaves", [(p14, l14), (p15, l15), (altered16, l16)], 2, Day16, PlatformAnchorBreak.RootMismatch);
        var unsortedRoot = Hex(MerkleTree.Root([.. days[2].Leaves.Select(static leaf => leaf.Hash())]));
        Add(
            "root-of-the-leaves-in-the-order-they-were-found",
            [(p14, l14), (p15, l15), (Mutate(p16, node => node["root"] = unsortedRoot), l16)],
            2,
            Day16,
            PlatformAnchorBreak.RootMismatch);

        // The leaves file of the 16th (or of another day).
        void Leaves(string name, string leaves, PlatformAnchorBreak expected) =>
            Add(name, [(p14, l14), (p15, l15), (p16, leaves)], 2, Day16, expected);
        Leaves("leaves-reordered", File([lines16[1], lines16[0], .. lines16[2..]]), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaves-in-the-order-they-were-found", File(days[2].Leaves.Select(static leaf => Text(leaf.CanonicalBytes()))), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaf-repeated", File([lines16[0], .. lines16]), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaf-removed", File([.. lines16[..2], .. lines16[3..]]), PlatformAnchorBreak.RootMismatch);
        Leaves("leaf-with-another-anchor", File([.. lines16[..2], Mutate(lines16[2], node => node["anchorSha256"] = Sha(anchors[(TenantA, Day15)])), .. lines16[3..]]), PlatformAnchorBreak.RootMismatch);
        Leaves("leaves-not-canonical", File([lines16[0].Replace(",", ", ", StringComparison.Ordinal), .. lines16[1..]]), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaves-without-the-last-line-feed", l16[..^1], PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaves-with-crlf", l16.Replace("\n", "\r\n", StringComparison.Ordinal), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaves-with-an-uppercase-hash", File([Mutate(lines16[0], node => node["anchorSha256"] = node["anchorSha256"]!.GetValue<string>().ToUpperInvariant()), .. lines16[1..]]), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaf-with-the-tenant-id-in-clear", File([Mutate(lines16[0], node => node["tenant"] = TenantE), .. lines16[1..]]), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaf-with-an-extra-key", File([Mutate(lines16[0], node => node["date"] = Day16), .. lines16[1..]]), PlatformAnchorBreak.MalformedLeaves);
        Leaves("leaves-of-another-day", l17, PlatformAnchorBreak.RootMismatch);
        var withC = PlatformAnchorV1.LeavesFile([.. days[3].Leaves, PlatformLeafV1.Of(Guid.Parse(TenantC), Bytes(anchors[(TenantC, Day16)]))]);
        Add("leaf-of-a-tenant-without-an-anchor-that-day", [(p14, l14), (p15, l15), (p16, l16), (p17, Text(withC))], 3, Day17, PlatformAnchorBreak.RootMismatch);
        Add("leaves-on-a-day-without-tenants", [(p14, l15)], 0, Day14, PlatformAnchorBreak.RootMismatch);

        // The bytes of the document.
        First("document-not-canonical", Pretty(p14), PlatformAnchorBreak.NotCanonical);
        First("document-with-a-final-line-feed", p14 + "\n", PlatformAnchorBreak.NotCanonical);
        First("document-not-json", "not a platform document", PlatformAnchorBreak.NotCanonical);
        First("document-with-a-float", p14.Replace("\"v\":1}", "\"v\":1.0}", StringComparison.Ordinal), PlatformAnchorBreak.NotCanonical);
        First("document-empty", "", PlatformAnchorBreak.NotCanonical);

        // Canonical JSON that is not a document of version 1.
        Malformed("malformed-version-2", node => node["v"] = 2);
        Malformed("malformed-v-as-a-string", node => node["v"] = "1");
        Malformed("malformed-basis-local", node => node["basis"] = "America/Mexico_City");
        Malformed("malformed-date-that-does-not-exist", node => node["date"] = "2027-02-30");
        Malformed("malformed-date-with-time", node => node["date"] = "2027-01-14T00:00:00.000Z");
        Malformed("malformed-prev-in-uppercase", node => node["prevPlatformSha256"] = node["prevPlatformSha256"]!.GetValue<string>().ToUpperInvariant());
        Malformed("malformed-root-in-base64url", node => node["root"] = Base64Url.EncodeToString(MerkleTree.EmptyRoot()));
        Malformed("malformed-generated-at-without-milliseconds", node => node["generatedAt"] = "2027-01-15T00:40:00Z");
        Malformed("malformed-generator-with-a-space", node => node["generator"] = "Jornada Worker/1.0.0");
        Malformed("malformed-generator-too-long", node => node["generator"] = new string('J', 49));
        Malformed("malformed-with-a-leaf-count", node => node["leafCount"] = 0);
        Malformed("malformed-with-a-tenant", node => node["tenant"] = TenantA);
        Malformed("malformed-with-the-leaves", node => node["leaves"] = new JsonArray());
        Malformed("malformed-without-root", node => node.Remove("root"));
        First("malformed-that-is-an-array", "[" + p14 + "]", PlatformAnchorBreak.MalformedPlatform);
        First("anchor-of-a-tenant-in-place-of-the-document", anchors[(TenantA, Day15)], PlatformAnchorBreak.MalformedPlatform);
        Add("malformed-second-day", [(p14, null), (Mutate(p15, node => node["v"] = 2), null)], 1, Day15, PlatformAnchorBreak.MalformedPlatform);

        // The last day a document can carry.
        var last = Mutate(p14, node => node["date"] = "9999-12-31");
        Add("last-representable-day", [(last, null)], 1, null, null, throughDate: "9999-12-31");
        Add("document-after-the-last-representable-day", [(last, null), (p15, null)], 1, "9999-12-31", PlatformAnchorBreak.DayGap);

        return new JsonObject { ["spec"] = PlatformAnchorV1.Specification, ["cases"] = cases };
    }

    private static JsonObject ChainCase(
        string name,
        (string Platform, string? Leaves)[] documents,
        int count,
        string? brokenAt,
        PlatformAnchorBreak? expected,
        string? fromDate,
        string? previous,
        string? throughDate)
    {
        var stored = documents.Select(static item => new StoredPlatformAnchor(Bytes(item.Platform), item.Leaves is null ? null : Bytes(item.Leaves))).ToList();
        var through = throughDate is null ? (DateOnly?)null : Date(throughDate);
        var verdict = previous is null
            ? PlatformAnchorVerifier.Verify(stored, through)
            : PlatformAnchorVerifier.Verify(stored, fromDate is null ? null : Date(fromDate), Convert.FromHexString(previous), through);
        var brokenText = verdict.BrokenAt is { } day ? AnchorDocumentV1.FormatDate(day) : null;
        if (verdict.Count != count || brokenText != brokenAt || verdict.Break != expected)
        {
            throw new InvalidOperationException(
                $"The chain case '{name}' gives ({verdict.Count}, {brokenText ?? "null"}, {verdict.Break?.ToString() ?? "null"}), not ({count}, {brokenAt ?? "null"}, {expected?.ToString() ?? "null"}).");
        }

        var vector = new JsonObject
        {
            ["name"] = name,
            ["platforms"] = new JsonArray([.. documents.Select(static item =>
            {
                var node = new JsonObject { ["platform"] = item.Platform };
                if (item.Leaves is not null)
                {
                    node["leaves"] = item.Leaves;
                }

                return (JsonNode)node;
            })]),
        };
        if (fromDate is not null)
        {
            vector["fromDate"] = fromDate;
        }

        if (previous is not null)
        {
            vector["previousPlatformSha256"] = previous;
        }

        if (throughDate is not null)
        {
            vector["throughDate"] = throughDate;
        }

        vector["expected"] = new JsonObject { ["count"] = count, ["brokenAt"] = brokenAt, ["break"] = expected?.ToString() };
        return vector;
    }

    // --- proof.json: a proof against its document, and an anchor of a tenant against the platform ----------------------------------------------------

    private static JsonObject Proofs(List<BuiltDay> days, Dictionary<(string Tenant, string Date), string> anchors)
    {
        var cases = new JsonArray();
        var links = new JsonArray();
        var (p14, p15, p16, p17) = (days[0].Text, days[1].Text, days[2].Text, days[3].Text);
        string Sha(string text) => Hex(SHA256.HashData(Bytes(text)));
        string Altered(string hash) => (hash[0] == '0' ? "1" : "0") + hash[1..];
        string Named(string proof, string platform) => Mutate(proof, node => node["platformSha256"] = Sha(platform));

        void Add(string name, string proof, string platform, PlatformProofBreak? expected) => cases.Add(ProofCase(name, proof, platform, expected));
        void Malformed(string name, Action<JsonObject> change) => Add(name, Mutate(days[2].Proofs[TenantA], change), p16, PlatformProofBreak.MalformedProof);
        void Link(string name, string tenant, string anchor, string proof, string platform, PlatformProofBreak? expected) =>
            links.Add(LinkCase(name, tenant, anchor, proof, platform, expected));

        // Every proof of every day proves its leaf, and links the anchor of its tenant.
        foreach (var day in days)
        {
            foreach (var (tenant, anchor) in day.Anchors)
            {
                Add($"valid {day.Date} {tenant}", day.Proofs[tenant], day.Text, null);
                Link($"valid {day.Date} {tenant}", tenant, anchor, day.Proofs[tenant], day.Text, null);
            }
        }

        var p = days[2].Proofs[TenantA];
        var single = days[1].Proofs[TenantA];
        var path = Strings(Object(p)["auditPath"]!);
        var hashB = Hex(PlatformAnchorV1.TenantHash(Guid.Parse(TenantB)));
        var a15 = anchors[(TenantA, Day15)];
        var a16 = anchors[(TenantA, Day16)];
        var b16 = anchors[(TenantB, Day16)];

        // The bytes of the proof.
        Add("proof with whitespace", Pretty(p), p16, PlatformProofBreak.NotCanonical);
        Add("proof with its keys out of order", "{\"v\":1," + p[1..].Replace(",\"v\":1}", "}", StringComparison.Ordinal), p16, PlatformProofBreak.NotCanonical);
        Add("proof with a final line feed", p + "\n", p16, PlatformProofBreak.NotCanonical);
        Add("proof that is not JSON", "not a proof", p16, PlatformProofBreak.NotCanonical);
        Add("proof with an index written 2.0", p.Replace("\"leafIndex\":2,", "\"leafIndex\":2.0,", StringComparison.Ordinal), p16, PlatformProofBreak.NotCanonical);
        Add("proof that is an empty file", "", p16, PlatformProofBreak.NotCanonical);

        // Canonical JSON that is not a proof of version 1.
        Malformed("proof with the root", node => node["root"] = Object(p16)["root"]!.DeepClone());
        Malformed("proof without platformSha256", node => node.Remove("platformSha256"));
        Malformed("proof of version 2", node => node["v"] = 2);
        Malformed("proof with v as a string", node => node["v"] = "1");
        Add("proof that is an array", "[" + p + "]", p16, PlatformProofBreak.MalformedProof);
        Malformed("tenant as the id in clear", node => node["tenant"] = TenantA);
        Malformed("tenant in uppercase", node => node["tenant"] = node["tenant"]!.GetValue<string>().ToUpperInvariant());
        Malformed("date that does not exist", node => node["date"] = "2027-02-30");
        Malformed("date as an instant", node => node["date"] = "2027-01-16T00:00:00.000Z");
        Malformed("leafIndex -1", node => node["leafIndex"] = -1);
        Malformed("leafIndex 2^31", node => node["leafIndex"] = 2_147_483_648L);
        Malformed("leafCount 0", node => node["leafCount"] = 0);
        Malformed("auditPath as one string", node => node["auditPath"] = string.Concat(path));
        Malformed("auditPath with a hash of 63 digits", node => node["auditPath"]![0] = path[0][..63]);
        Malformed("auditPath with a hash in uppercase", node => node["auditPath"]![1] = path[1].ToUpperInvariant());
        Malformed("auditPath with a null", node => node["auditPath"]![0] = null);
        Malformed("anchorSha256 in base64url", node => node["anchorSha256"] = Base64Url.EncodeToString(SHA256.HashData(Bytes(a16))));
        Malformed("platformSha256 in uppercase", node => node["platformSha256"] = node["platformSha256"]!.GetValue<string>().ToUpperInvariant());
        Malformed("proof with the leaf of jornada-proof/v1", node => node["leaf"] = new JsonObject { ["tenant"] = node["tenant"]!.DeepClone() });

        // The document the proof names.
        Add("document of another day", p, p17, PlatformProofBreak.PlatformSha256Mismatch);
        Add("document with one hex digit of its root changed", p, AlterRoot(p16), PlatformProofBreak.PlatformSha256Mismatch);
        Add("document with a final line feed", p, p16 + "\n", PlatformProofBreak.PlatformSha256Mismatch);
        Add("document not canonical, named by its hash", Named(p, Pretty(p16)), Pretty(p16), PlatformProofBreak.PlatformNotCanonical);
        Add("document that is not JSON, named by its hash", Named(p, "not a platform document"), "not a platform document", PlatformProofBreak.PlatformNotCanonical);
        var version2 = Mutate(p16, node => node["v"] = 2);
        Add("document of version 2, named by its hash", Named(p, version2), version2, PlatformProofBreak.MalformedPlatform);
        var counted = Mutate(p16, node => node["leafCount"] = 5);
        Add("document with a leafCount, named by its hash", Named(p, counted), counted, PlatformProofBreak.MalformedPlatform);
        Add("anchor of the tenant in place of the document, named by its hash", Named(p, a16), a16, PlatformProofBreak.MalformedPlatform);
        Add("proof of another day", Mutate(p, node => node["date"] = Day17), p16, PlatformProofBreak.WrongDate);
        Add("document of another day, named by its hash", Named(p, p17), p17, PlatformProofBreak.WrongDate);

        // The path.
        Add("proof of another tenant with the path of this one", Mutate(p, node => node["tenant"] = hashB), p16, PlatformProofBreak.PathMismatch);
        Add("leaf with another anchorSha256", Mutate(p, node => node["anchorSha256"] = Altered(node["anchorSha256"]!.GetValue<string>())), p16, PlatformProofBreak.PathMismatch);
        Add("leaf with the anchor of the day before", Mutate(p, node => node["anchorSha256"] = Sha(a15)), p16, PlatformProofBreak.PathMismatch);
        Add("leafIndex of the leaf before", Mutate(p, node => node["leafIndex"] = 1), p16, PlatformProofBreak.PathMismatch);
        Add("leafIndex outside the tree", Mutate(p, node => node["leafIndex"] = 5), p16, PlatformProofBreak.PathMismatch);
        Add("leafIndex 2^31-1", Mutate(p, node => node["leafIndex"] = int.MaxValue), p16, PlatformProofBreak.PathMismatch);
        Add("leafCount one less", Mutate(p, node => node["leafCount"] = 4), p16, PlatformProofBreak.PathMismatch);
        Add("leafCount 9", Mutate(p, node => node["leafCount"] = 9), p16, PlatformProofBreak.PathMismatch);

        // SUPUESTO (ADR-IMP-013): the document does not carry the size of the tree, so a count from 5 to 8 walks the same path to the same root. The
        // leaf is in the tree all the same: the count only guides the walk.
        Add("leafCount one more still proves the leaf: the count is not in the document", Mutate(p, node => node["leafCount"] = 6), p16, null);
        Add("leafCount 8 still proves the leaf: the count is not in the document", Mutate(p, node => node["leafCount"] = 8), p16, null);
        Add("auditPath with a node changed", Mutate(p, node => node["auditPath"]![1] = Altered(path[1])), p16, PlatformProofBreak.PathMismatch);
        Add("auditPath without its last node", Mutate(p, node => node["auditPath"] = Array(path[..^1])), p16, PlatformProofBreak.PathMismatch);
        Add("auditPath with one node more", Mutate(p, node => node["auditPath"] = Array([.. path, path[0]])), p16, PlatformProofBreak.PathMismatch);
        Add("auditPath empty", Mutate(p, node => node["auditPath"] = new JsonArray()), p16, PlatformProofBreak.PathMismatch);
        Add("auditPath in reverse", Mutate(p, node => node["auditPath"] = Array([.. Enumerable.Reverse(path)])), p16, PlatformProofBreak.PathMismatch);
        Add("single tenant with a node in its auditPath", Mutate(single, node => node["auditPath"] = Array([Hex(MerkleTree.EmptyRoot())])), p15, PlatformProofBreak.PathMismatch);
        Add(
            "proof against the day without tenants, named by its hash",
            Mutate(Named(single, p14), node => node["date"] = Day14),
            p14,
            PlatformProofBreak.PathMismatch);

        // Two faults at once: the first check that fails is the verdict.
        Add("proof not canonical against a document of another day", Pretty(p), p17, PlatformProofBreak.NotCanonical);
        Add("document of another day and a node changed", Mutate(p, node => node["auditPath"]![0] = Altered(path[0])), p17, PlatformProofBreak.PlatformSha256Mismatch);

        // --- The link of an anchor to the platform (VerifyAnchor). ---
        var pb = days[2].Proofs[TenantB];
        Link("proof not canonical", TenantA, a16, Pretty(p), p16, PlatformProofBreak.NotCanonical);
        Link("proof with the tenant id in clear", TenantA, a16, Mutate(p, node => node["tenant"] = TenantA), p16, PlatformProofBreak.MalformedProof);
        Link("proof of another tenant", TenantA, a16, pb, p16, PlatformProofBreak.WrongTenant);
        Link("proof of this tenant for another tenant", TenantB, b16, p, p16, PlatformProofBreak.WrongTenant);
        Link("anchor of the day before", TenantA, a15, p, p16, PlatformProofBreak.AnchorSha256Mismatch);
        Link("anchor with one hex digit of its tenantRoot changed", TenantA, AlterHash(a16, "tenantRoot"), p, p16, PlatformProofBreak.AnchorSha256Mismatch);
        Link("anchor with a final line feed", TenantA, a16 + "\n", p, p16, PlatformProofBreak.AnchorSha256Mismatch);
        Link("anchor of another tenant with this proof", TenantA, b16, p, p16, PlatformProofBreak.AnchorSha256Mismatch);
        var prettyAnchor = Pretty(a16);
        Link("anchor not canonical, named by its hash", TenantA, prettyAnchor, Mutate(p, node => node["anchorSha256"] = Sha(prettyAnchor)), p16, PlatformProofBreak.AnchorNotCanonical);
        var anchor2 = Mutate(a16, node => node["v"] = 2);
        Link("anchor of version 2, named by its hash", TenantA, anchor2, Mutate(p, node => node["anchorSha256"] = Sha(anchor2)), p16, PlatformProofBreak.MalformedAnchor);
        Link("platform document in place of the anchor, named by its hash", TenantA, p16, Mutate(p, node => node["anchorSha256"] = Sha(p16)), p16, PlatformProofBreak.MalformedAnchor);

        // A platform that binds the hash of A to an anchor that is not A's of that day: its proof reaches its root, and only the anchor gives it away.
        var (boundB, proofBoundB) = Rebound(days, 2, TenantA, b16);
        Link("platform that binds the hash of A to the anchor of B", TenantA, b16, proofBoundB, boundB, PlatformProofBreak.AnchorWrongTenant);
        var (bound15, proofBound15) = Rebound(days, 2, TenantA, a15);
        Link("platform that binds the anchor of A of the day before", TenantA, a15, proofBound15, bound15, PlatformProofBreak.AnchorWrongDate);

        Link("document of another day", TenantA, a16, p, p17, PlatformProofBreak.PlatformSha256Mismatch);
        Link("document not canonical, named by its hash", TenantA, a16, Named(p, Pretty(p16)), Pretty(p16), PlatformProofBreak.PlatformNotCanonical);
        Link("document of version 2, named by its hash", TenantA, a16, Named(p, version2), version2, PlatformProofBreak.MalformedPlatform);
        Link("document of another day, named by its hash", TenantA, a16, Named(p, p17), p17, PlatformProofBreak.WrongDate);
        Link("auditPath with a node changed", TenantA, a16, Mutate(p, node => node["auditPath"]![1] = Altered(path[1])), p16, PlatformProofBreak.PathMismatch);
        var withoutA = Text(PlatformDocumentV1.Create(
                Date(Day16),
                SHA256.HashData(Bytes(p15)),
                days[2].Leaves.Where(static leaf => !leaf.Tenant.Span.SequenceEqual(PlatformAnchorV1.TenantHash(Guid.Parse(TenantA)))),
                DateTimeOffset.Parse(days[2].GeneratedAt, CultureInfo.InvariantCulture),
                Generator)
            .Canonicalize());
        Link("document of the day without the tenant, named by its hash", TenantA, a16, Named(p, withoutA), withoutA, PlatformProofBreak.PathMismatch);

        // Two faults at once.
        Link("proof of another tenant and an anchor of another day", TenantA, a15, pb, p16, PlatformProofBreak.WrongTenant);
        Link("anchor of the day before and a document of another day", TenantA, a15, p, p17, PlatformProofBreak.AnchorSha256Mismatch);

        return new JsonObject { ["spec"] = PlatformAnchorV1.Specification, ["cases"] = cases, ["links"] = links };
    }

    // A platform document of the day whose leaf of tenant holds the SHA-256 of anchor instead, with the proof of that leaf.
    private static (string Platform, string Proof) Rebound(List<BuiltDay> days, int index, string tenant, string anchor)
    {
        var hash = PlatformAnchorV1.TenantHash(Guid.Parse(tenant));
        var leaves = days[index].Leaves
            .Select(leaf => leaf.Tenant.Span.SequenceEqual(hash) ? new PlatformLeafV1(hash, SHA256.HashData(Bytes(anchor))) : leaf)
            .ToList();
        var document = PlatformDocumentV1.Create(
            Date(days[index].Date),
            SHA256.HashData(Bytes(days[index - 1].Text)),
            leaves,
            DateTimeOffset.Parse(days[index].GeneratedAt, CultureInfo.InvariantCulture),
            Generator);
        return (Text(document.Canonicalize()), Text(PlatformProofV1.Create(document, leaves, hash).Canonicalize()));
    }

    private static JsonObject ProofCase(string name, string proof, string platform, PlatformProofBreak? expected)
    {
        var verdict = PlatformProofV1.Verify(Bytes(proof), Bytes(platform)).Break;
        if (verdict != expected)
        {
            throw new InvalidOperationException($"The proof case '{name}' gives {verdict?.ToString() ?? "a valid proof"}, not {expected?.ToString() ?? "a valid proof"}.");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["proof"] = proof,
            ["platform"] = platform,
            ["expected"] = new JsonObject { ["break"] = expected?.ToString() },
        };
    }

    private static JsonObject LinkCase(string name, string tenant, string anchor, string proof, string platform, PlatformProofBreak? expected)
    {
        var verdict = PlatformProofV1.VerifyAnchor(Bytes(anchor), Guid.Parse(tenant), Bytes(proof), Bytes(platform)).Break;
        if (verdict != expected)
        {
            throw new InvalidOperationException($"The link case '{name}' gives {verdict?.ToString() ?? "a valid link"}, not {expected?.ToString() ?? "a valid link"}.");
        }

        return new JsonObject
        {
            ["name"] = name,
            ["tenant"] = tenant,
            ["anchor"] = anchor,
            ["proof"] = proof,
            ["platform"] = platform,
            ["expected"] = new JsonObject { ["break"] = expected?.ToString() },
        };
    }

    // --- Helpers ------------------------------------------------------------------------------------------------------------------------------------

    private static string AlterRoot(string platform) => AlterHash(platform, "root");

    private static string AlterHash(string canonical, string key) => Mutate(canonical, node =>
    {
        var hash = node[key]!.GetValue<string>();
        node[key] = (hash[0] == '0' ? "1" : "0") + hash[1..];
    });

    // When a document was generated: the next day at 00:{minute} UTC, with seconds and milliseconds that differ between documents.
    private static DateTimeOffset At(DateOnly day, int minute, int ordinal) =>
        new(day.ToDateTime(new TimeOnly(0, minute, 7 + (ordinal % 50), 101 + (17 * ordinal % 800))), TimeSpan.Zero);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Load(string directory, string file) =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", directory, file)))!.AsObject();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static JsonObject Object(string text) => JsonNode.Parse(text)!.AsObject();

    private static string Mutate(string canonical, Action<JsonObject> change)
    {
        var node = Object(canonical);
        change(node);
        return Text(Jcs.Canonicalize(node));
    }

    private static string Pretty(string text) => JsonNode.Parse(text)!.ToJsonString(PackageVectors.Format);

    private static List<string> Strings(JsonNode node) => [.. node.AsArray().Select(static item => item!.GetValue<string>())];

    private static JsonArray Array(IEnumerable<string> items) => new([.. items.Select(static item => (JsonNode)item)]);
}
