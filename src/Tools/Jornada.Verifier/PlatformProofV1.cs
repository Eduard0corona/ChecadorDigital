using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier;

/// <summary>
/// The proof that the <c>anchor.json</c> of a tenant is a leaf of the <c>platform.json</c> of its day (<c>jornada-platform-anchor/v1</c>; 05 §5.6;
/// ADR-IMP-013): <c>{"v":1,"date","tenant","anchorSha256","leafIndex","leafCount","auditPath":[…],"platformSha256"}</c>. It is what the platform
/// publishes for each tenant instead of the list of leaves, so the public document never says which tenants it holds.
/// </summary>
/// <remarks>
/// <para>
/// As <c>jornada-proof/v1</c>, the proof carries no root: it names the <c>platform.json</c> of its day by its SHA-256 (<see cref="PlatformSha256"/>), and
/// the root is read from that document, so a proof can never declare a root other than the published one. <see cref="Tenant"/> is the hash of the id
/// (<see cref="PlatformAnchorV1.TenantHash"/>), never the id.
/// </para>
/// <para>
/// <see cref="LeafCount"/> is the size of the tree, which RFC 9162 needs to walk the path. The document does not carry it, so the proof is the only
/// place it appears (ADR-IMP-013). The bytes follow the rules of <c>jornada-anchor/v1</c>: JCS without whitespace or a final line feed, hashes as 64
/// lowercase hex digits and the day as <c>yyyy-MM-dd</c>. The reader is strict, and the verifications give a verdict for any bytes, never an exception.
/// </para>
/// </remarks>
/// <param name="Date">The UTC day of the documents.</param>
/// <param name="Tenant">The hash of the id of the tenant (32 bytes).</param>
/// <param name="AnchorSha256">The SHA-256 of the bytes of the <c>anchor.json</c> of the tenant that day (32 bytes).</param>
/// <param name="LeafIndex">The index of the leaf in the tree of the day (0 to 2³¹−2).</param>
/// <param name="LeafCount">How many leaves that tree has (1 to 2³¹−1).</param>
/// <param name="AuditPath">The audit path (RFC 6962 §2.1.1) from the leaf to the root: 32 bytes each.</param>
/// <param name="PlatformSha256">The SHA-256 of the bytes of the <c>platform.json</c> of the day (its <c>platformSha256</c>).</param>
public sealed record PlatformProofV1(
    DateOnly Date,
    ReadOnlyMemory<byte> Tenant,
    ReadOnlyMemory<byte> AnchorSha256,
    int LeafIndex,
    int LeafCount,
    IReadOnlyList<byte[]> AuditPath,
    ReadOnlyMemory<byte> PlatformSha256)
{
    private static readonly string[] Keys = ["anchorSha256", "auditPath", "date", "leafCount", "leafIndex", "platformSha256", "tenant", "v"];

    /// <summary>
    /// The proof of the tenant whose hash is <paramref name="tenant"/> in <paramref name="platform"/>, from the leaves of that day (in any order; they are
    /// the ones of its leaves file). It verifies against the canonical bytes of <paramref name="platform"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The leaves do not give the <c>root</c> of the document, the tenant has no leaf among them (it had no anchor
    /// that day), a tenant appears twice, a hash is not 32 bytes long, or the document is out of its form.</exception>
    public static PlatformProofV1 Create(PlatformDocumentV1 platform, IEnumerable<PlatformLeafV1> leaves, ReadOnlyMemory<byte> tenant)
    {
        ArgumentNullException.ThrowIfNull(platform);
        AnchorV1.RequireHash(tenant.Span, "The hash of a tenant has 32 bytes.", nameof(tenant));
        var platformSha256 = PlatformDocumentV1.Sha256(platform.Canonicalize());
        var ordered = PlatformAnchorV1.OrderLeaves(leaves);
        var hashes = PlatformAnchorV1.LeafHashes(ordered);
        if (!MerkleTree.Root(hashes).AsSpan().SequenceEqual(platform.Root.Span))
        {
            throw new ArgumentException("The leaves are not those of the tree of the document.", nameof(leaves));
        }

        var index = -1;
        for (var item = 0; item < ordered.Count; item++)
        {
            if (ordered[item].Tenant.Span.SequenceEqual(tenant.Span))
            {
                index = item;
                break;
            }
        }

        if (index < 0)
        {
            throw new ArgumentException("The tenant has no leaf that day: it had no anchor.", nameof(tenant));
        }

        return new PlatformProofV1(
            platform.Date,
            ordered[index].Tenant,
            ordered[index].AnchorSha256,
            index,
            ordered.Count,
            MerkleTree.AuditPath(index, hashes),
            platformSha256);
    }

    /// <summary>The leaf the proof proves: <c>{"anchorSha256","tenant"}</c>.</summary>
    public PlatformLeafV1 Leaf => new(Tenant, AnchorSha256);

    /// <summary>The canonical bytes of the proof: what <c>GET /anchors/platform/{date}/tenants/{hash}</c> would serve (ADR-IMP-013, a proposal for 07).</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long, or an index or a count is out of its range.</exception>
    public byte[] Canonicalize()
    {
        ArgumentNullException.ThrowIfNull(AuditPath);
        ArgumentOutOfRangeException.ThrowIfNegative(LeafIndex);
        ArgumentOutOfRangeException.ThrowIfLessThan(LeafCount, 1);
        AnchorV1.RequireHash(Tenant.Span, "The tenant of a proof has 32 bytes.", nameof(Tenant));
        AnchorV1.RequireHash(AnchorSha256.Span, "The anchorSha256 of a proof has 32 bytes.", nameof(AnchorSha256));
        AnchorV1.RequireHash(PlatformSha256.Span, "The platformSha256 of a proof has 32 bytes.", nameof(PlatformSha256));
        var path = new JsonArray();
        foreach (var node in AuditPath)
        {
            AnchorV1.RequireHash(node, "Each hash of an audit path has 32 bytes.", nameof(AuditPath));
            path.Add(AnchorV1.Hex(node));
        }

        return Jcs.Canonicalize(new JsonObject
        {
            ["v"] = PlatformAnchorV1.Version,
            ["date"] = AnchorDocumentV1.FormatDate(Date),
            ["tenant"] = AnchorV1.Hex(Tenant.Span),
            ["anchorSha256"] = AnchorV1.Hex(AnchorSha256.Span),
            ["leafIndex"] = LeafIndex,
            ["leafCount"] = LeafCount,
            ["auditPath"] = path,
            ["platformSha256"] = AnchorV1.Hex(PlatformSha256.Span),
        });
    }

    /// <summary>A proof read from its bytes. It does not check that they are canonical: the verifications do.</summary>
    /// <exception cref="PlatformAnchorFormatException">The bytes are not a proof of version 1: other keys, another version, a day that does not exist, a
    /// hash that is not 64 lowercase hex digits (the tenant too: never a UUID), a path that is not an array of hashes, an index below 0, a count below
    /// 1, or an index or a count above 2³¹−1.</exception>
    public static PlatformProofV1 Parse(ReadOnlyMemory<byte> canonicalBytes) => PlatformAnchorV1.Read(canonicalBytes, "proof", Read);

    /// <summary>
    /// Verifies the bytes of a proof against the bytes of the <c>platform.json</c> it names. The checks run in this order and the first one that fails
    /// is the verdict: the proof is canonical (<see cref="PlatformProofBreak.NotCanonical"/>) and a proof of version 1
    /// (<see cref="PlatformProofBreak.MalformedProof"/>); then <see cref="Verify(PlatformProofV1, ReadOnlyMemory{byte})"/>.
    /// </summary>
    public static PlatformProofVerification Verify(ReadOnlyMemory<byte> proofBytes, ReadOnlyMemory<byte> platformBytes)
    {
        var (broken, proof) = ReadProof(proofBytes);
        return new PlatformProofVerification(broken ?? proof!.CheckPlatform(platformBytes));
    }

    /// <summary>
    /// Verifies a proof against the bytes of the <c>platform.json</c> of its day. The checks run in this order, and the first one that fails is the
    /// verdict:
    /// <list type="number">
    /// <item>the SHA-256 of <paramref name="platformBytes"/> is <see cref="PlatformSha256"/> (<see cref="PlatformProofBreak.PlatformSha256Mismatch"/>), and
    /// the bytes are canonical (<see cref="PlatformProofBreak.PlatformNotCanonical"/>) and a document of version 1
    /// (<see cref="PlatformProofBreak.MalformedPlatform"/>);</item>
    /// <item>the day of the document is that of the proof (<see cref="PlatformProofBreak.WrongDate"/>);</item>
    /// <item>the leaf with <see cref="AuditPath"/> gives the <c>root</c> of the document (<see cref="PlatformProofBreak.PathMismatch"/>).</item>
    /// </list>
    /// A proof built by hand out of its form is <see cref="PlatformProofBreak.MalformedProof"/>.
    /// </summary>
    /// <remarks>
    /// The document does not carry the size of the tree, so <see cref="LeafCount"/> is not compared with anything: a path that reaches the root proves
    /// that the leaf is in the tree (the prefixes of RFC 6962 keep a node from passing for a leaf), whatever size it gives (ADR-IMP-013).
    /// </remarks>
    public static PlatformProofVerification Verify(PlatformProofV1 proof, ReadOnlyMemory<byte> platformBytes)
    {
        ArgumentNullException.ThrowIfNull(proof);
        return new PlatformProofVerification(proof.IsInForm() ? proof.CheckPlatform(platformBytes) : PlatformProofBreak.MalformedProof);
    }

    /// <summary>
    /// Whether the <c>anchor.json</c> of a tenant is in the root of the platform of its day: the link of <c>jornada-verify --online</c> (BLK-F1-031
    /// part 31h, step 7), from the bytes of the anchor as the evidence package holds them, the tenant of the manifest, and the proof and the document that
    /// <c>verify.</c> serves. The checks run in this order, and the first one that fails is the verdict:
    /// <list type="number">
    /// <item>the proof is canonical and of version 1 (<see cref="PlatformProofBreak.NotCanonical"/>, <see cref="PlatformProofBreak.MalformedProof"/>);</item>
    /// <item>it is the proof of <paramref name="tenantId"/> (<see cref="PlatformProofBreak.WrongTenant"/>);</item>
    /// <item>the SHA-256 of <paramref name="anchorBytes"/> is its <c>anchorSha256</c> (<see cref="PlatformProofBreak.AnchorSha256Mismatch"/>), and the bytes
    /// are canonical (<see cref="PlatformProofBreak.AnchorNotCanonical"/>), a document of <c>jornada-anchor/v1</c>
    /// (<see cref="PlatformProofBreak.MalformedAnchor"/>), of <paramref name="tenantId"/> (<see cref="PlatformProofBreak.AnchorWrongTenant"/>) and of the
    /// day of the proof (<see cref="PlatformProofBreak.AnchorWrongDate"/>);</item>
    /// <item>the checks of <see cref="Verify(PlatformProofV1, ReadOnlyMemory{byte})"/> against <paramref name="platformBytes"/>.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// It does not verify the chain of anchors of the tenant nor that of the platform: <see cref="AnchorVerifier"/> and <see cref="PlatformAnchorVerifier"/>
    /// do. It answers one question: whether this anchor, of this tenant and this day, is a leaf of this <c>platform.json</c>.
    /// </remarks>
    public static PlatformProofVerification VerifyAnchor(
        ReadOnlyMemory<byte> anchorBytes,
        Guid tenantId,
        ReadOnlyMemory<byte> proofBytes,
        ReadOnlyMemory<byte> platformBytes)
    {
        var (broken, proof) = ReadProof(proofBytes);
        return new PlatformProofVerification(broken ?? proof!.CheckAnchor(anchorBytes, tenantId) ?? proof.CheckPlatform(platformBytes));
    }

    private static (PlatformProofBreak? Break, PlatformProofV1? Proof) ReadProof(ReadOnlyMemory<byte> proofBytes)
    {
        if (!Jcs.IsCanonical(proofBytes))
        {
            return (PlatformProofBreak.NotCanonical, null);
        }

        try
        {
            return (null, Parse(proofBytes));
        }
        catch (PlatformAnchorFormatException)
        {
            return (PlatformProofBreak.MalformedProof, null);
        }
    }

    private bool IsInForm()
    {
        try
        {
            Canonicalize();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private PlatformProofBreak? CheckAnchor(ReadOnlyMemory<byte> anchorBytes, Guid tenantId)
    {
        if (!PlatformAnchorV1.TenantHash(tenantId).AsSpan().SequenceEqual(Tenant.Span))
        {
            return PlatformProofBreak.WrongTenant;
        }

        if (!AnchorDocumentV1.Sha256(anchorBytes.Span).AsSpan().SequenceEqual(AnchorSha256.Span))
        {
            return PlatformProofBreak.AnchorSha256Mismatch;
        }

        if (!Jcs.IsCanonical(anchorBytes))
        {
            return PlatformProofBreak.AnchorNotCanonical;
        }

        AnchorDocumentV1 anchor;
        try
        {
            anchor = AnchorDocumentV1.Parse(anchorBytes);
        }
        catch (AnchorFormatException)
        {
            return PlatformProofBreak.MalformedAnchor;
        }

        if (anchor.Tenant != tenantId)
        {
            return PlatformProofBreak.AnchorWrongTenant;
        }

        return anchor.Date != Date ? PlatformProofBreak.AnchorWrongDate : null;
    }

    private PlatformProofBreak? CheckPlatform(ReadOnlyMemory<byte> platformBytes)
    {
        if (!PlatformDocumentV1.Sha256(platformBytes.Span).AsSpan().SequenceEqual(PlatformSha256.Span))
        {
            return PlatformProofBreak.PlatformSha256Mismatch;
        }

        if (!Jcs.IsCanonical(platformBytes))
        {
            return PlatformProofBreak.PlatformNotCanonical;
        }

        PlatformDocumentV1 platform;
        try
        {
            platform = PlatformDocumentV1.Parse(platformBytes);
        }
        catch (PlatformAnchorFormatException)
        {
            return PlatformProofBreak.MalformedPlatform;
        }

        if (platform.Date != Date)
        {
            return PlatformProofBreak.WrongDate;
        }

        return MerkleTree.VerifyInclusion(Leaf.Hash(), LeafIndex, LeafCount, AuditPath, platform.Root.Span) ? null : PlatformProofBreak.PathMismatch;
    }

    private static PlatformProofV1 Read(JsonElement root)
    {
        AnchorV1.RequireKeys(root, Keys, "A proof has exactly the keys v, date, tenant, anchorSha256, leafIndex, leafCount, auditPath and platformSha256.");
        if (AnchorV1.Integer(root, "v", "The v of a proof is an integer.") != PlatformAnchorV1.Version)
        {
            throw new AnchorFormatException("The proof is not of version 1.");
        }

        var message = "The auditPath of a proof is an array of hashes of 64 lowercase hex digits.";
        return new PlatformProofV1(
            AnchorV1.DayValue(root.GetProperty("date"), "The date of a proof is a day that exists, as yyyy-MM-dd."),
            AnchorV1.HashText(root, "tenant", "The tenant of a proof is 64 lowercase hex digits."),
            AnchorV1.HashText(root, "anchorSha256", "The anchorSha256 of a proof is 64 lowercase hex digits."),
            Count(root, "leafIndex", 0),
            Count(root, "leafCount", 1),
            AnchorV1.Items(root.GetProperty("auditPath"), message, item => AnchorV1.HashValue(item, message)),
            AnchorV1.HashText(root, "platformSha256", "The platformSha256 of a proof is 64 lowercase hex digits."));
    }

    private static int Count(JsonElement root, string name, int minimum)
    {
        var value = AnchorV1.Integer(root, name, $"The {name} of a proof is an integer.");
        return value >= minimum && value <= int.MaxValue
            ? (int)value
            : throw new AnchorFormatException($"The {name} of a proof is between {minimum} and 2^31-1.");
    }
}

/// <summary>
/// The first thing that keeps a platform proof from proving its leaf, in the order of the checks of <see cref="PlatformProofV1.VerifyAnchor"/>
/// (<see cref="PlatformProofV1.Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte})"/> skips the four of the tenant and the five of its anchor). The names
/// are those of the vectors (<c>platform-anchor-v1/proof.json</c>) and of the reference verifier.
/// </summary>
public enum PlatformProofBreak
{
    /// <summary>The bytes of the proof are not their own canonical form.</summary>
    NotCanonical,

    /// <summary>The bytes are canonical JSON but not a proof of version 1, or a proof built by hand is out of its form.</summary>
    MalformedProof,

    /// <summary>The <c>tenant</c> of the proof is not the hash of the tenant expected: it is the proof of another tenant.</summary>
    WrongTenant,

    /// <summary>The SHA-256 of the anchor given is not the <c>anchorSha256</c> of the proof: it is another document, or it was altered.</summary>
    AnchorSha256Mismatch,

    /// <summary>The anchor the proof names is not its own canonical form.</summary>
    AnchorNotCanonical,

    /// <summary>The anchor the proof names is canonical JSON but not a document of <c>jornada-anchor/v1</c>.</summary>
    MalformedAnchor,

    /// <summary>The anchor the proof names is of another tenant than the one expected, although the proof names that tenant.</summary>
    AnchorWrongTenant,

    /// <summary>The anchor the proof names is of another day than the proof.</summary>
    AnchorWrongDate,

    /// <summary>The SHA-256 of the document given is not the <c>platformSha256</c> of the proof: it is another document, or it was altered.</summary>
    PlatformSha256Mismatch,

    /// <summary>The document the proof names is not its own canonical form.</summary>
    PlatformNotCanonical,

    /// <summary>The document the proof names is canonical JSON but not a <c>platform.json</c> of version 1.</summary>
    MalformedPlatform,

    /// <summary>The document is of another day than the proof.</summary>
    WrongDate,

    /// <summary>The leaf with its <c>auditPath</c> does not give the <c>root</c> of the document: the leaf, its index, its count or its path was altered.</summary>
    PathMismatch,
}

/// <summary>What the verification of a platform proof found.</summary>
/// <param name="Break">Why the proof does not prove its leaf, or null when it does.</param>
public sealed record PlatformProofVerification(PlatformProofBreak? Break)
{
    /// <summary>Whether the proof proves its leaf in the published <c>root</c>.</summary>
    public bool IsValid => Break is null;
}
