using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier;

/// <summary>
/// <c>jornada-proof/v1</c>: the proof that the chain of an employee reached a leaf of the daily anchor of a day (05 §5.6, §5.7; 04 REP-028;
/// ADR-IMP-010), the file <c>pruebas/{date}/{employeeId}.json</c> of the evidence package:
/// <c>{"v":1,"tenant","date","employer","leaf":{"employee","entryHash","seq"},"leafIndex","leafCount","auditPath":[…],"employerIndex","tenantLeafCount","tenantPath":[…],"anchorSha256"}</c>.
/// </summary>
/// <remarks>
/// <para>
/// It is the proof of <c>GET /integrity/proofs</c> (BLK-F1-015 part 15f-2) without the roots: the roots are read from the <c>anchor.json</c> of the
/// day, which travels in the package and which the proof names by its SHA-256 (<see cref="AnchorSha256"/>), so a proof can never declare a root other
/// than the anchored one. <see cref="Leaf"/> is the leaf of <c>jornada-anchor/v1</c>: the last entry of the employee recorded that UTC day under that
/// employer; proving it proves every earlier entry of the chain, which links them.
/// </para>
/// <para>
/// The bytes follow the rules of <c>jornada-anchor/v1</c>: the canonical form (JCS) without whitespace or a final line feed, ids as lowercase UUIDs,
/// hashes as 64 lowercase hex digits, the day as <c>yyyy-MM-dd</c>. The reader is strict (exactly its keys), and <see cref="Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte})"/>
/// gives a verdict for any bytes, never an exception.
/// </para>
/// </remarks>
/// <param name="Tenant">The tenant of the anchor.</param>
/// <param name="Date">The UTC day of the anchor.</param>
/// <param name="Employer">The employer whose tree holds the leaf.</param>
/// <param name="Leaf">The leaf: the last entry of the employee that day under <paramref name="Employer"/>.</param>
/// <param name="LeafIndex">The index of the leaf in the tree of the employer (0 to 2³¹−2).</param>
/// <param name="LeafCount">How many leaves that tree has (1 to 2³¹−1): the <c>leafCount</c> of the employer in the document.</param>
/// <param name="AuditPath">The audit path (RFC 6962 §2.1.1) from the leaf to the root of the employer: 32 bytes each.</param>
/// <param name="EmployerIndex">The index of the employer in the <c>employers</c> of the document, which is also its leaf in the tenant tree (0 to 2³¹−2).</param>
/// <param name="TenantLeafCount">How many leaves the tenant tree has (1 to 2³¹−1): the employers of the document plus the head of the audit log.</param>
/// <param name="TenantPath">The audit path from the element of the employer to the <c>tenantRoot</c>: 32 bytes each.</param>
/// <param name="AnchorSha256">The SHA-256 of the bytes of the <c>anchor.json</c> of the day (its <c>anchorSha256</c>).</param>
public sealed record ProofV1(
    Guid Tenant,
    DateOnly Date,
    Guid Employer,
    AnchorLeafV1 Leaf,
    int LeafIndex,
    int LeafCount,
    IReadOnlyList<byte[]> AuditPath,
    int EmployerIndex,
    int TenantLeafCount,
    IReadOnlyList<byte[]> TenantPath,
    ReadOnlyMemory<byte> AnchorSha256)
{
    /// <summary>The name of the specification.</summary>
    public const string Specification = "jornada-proof/v1";

    /// <summary>The value of <c>v</c> in every proof of this version.</summary>
    public const int Version = 1;

    private static readonly string[] Keys =
        ["anchorSha256", "auditPath", "date", "employer", "employerIndex", "leaf", "leafCount", "leafIndex", "tenant", "tenantLeafCount", "tenantPath", "v"];

    /// <summary>
    /// The proof of the leaf of <paramref name="employee"/> under <paramref name="employer"/> in <paramref name="anchor"/>, from the leaves of that
    /// employer (in any order; they are the ones of its leaves file). It verifies against the canonical bytes of <paramref name="anchor"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The employer is not in the document, its leaves do not give its <c>leafCount</c> and its root, the employee
    /// has no leaf among them, the document does not give its own <c>tenantRoot</c>, or the document is out of its form.</exception>
    public static ProofV1 Create(AnchorDocumentV1 anchor, Guid employer, IEnumerable<AnchorLeafV1> leaves, Guid employee)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(leaves);
        var anchorSha256 = AnchorDocumentV1.Sha256(anchor.Canonicalize());
        var employerIndex = -1;
        for (var index = 0; index < anchor.Employers.Count; index++)
        {
            if (anchor.Employers[index].Employer == employer)
            {
                employerIndex = index;
                break;
            }
        }

        if (employerIndex < 0)
        {
            throw new ArgumentException("The employer is not in the document: it had no entries that day.", nameof(employer));
        }

        var element = anchor.Employers[employerIndex];
        var ordered = AnchorV1.OrderLeaves(leaves);
        var hashes = ordered.Select(static leaf => leaf.Hash()).ToList();
        if (ordered.Count != element.LeafCount || !MerkleTree.Root(hashes).AsSpan().SequenceEqual(element.Root.Span))
        {
            throw new ArgumentException("The leaves are not those of the tree of the employer in the document.", nameof(leaves));
        }

        var leafIndex = -1;
        for (var index = 0; index < ordered.Count; index++)
        {
            if (ordered[index].Employee == employee)
            {
                leafIndex = index;
                break;
            }
        }

        if (leafIndex < 0)
        {
            throw new ArgumentException("The employee has no leaf under the employer that day.", nameof(employee));
        }

        var tenantHashes = AnchorV1.TenantLeafHashes(anchor.Employers, anchor.Audit);
        if (!MerkleTree.Root(tenantHashes).AsSpan().SequenceEqual(anchor.TenantRoot.Span))
        {
            throw new ArgumentException("The tenantRoot of the document is not the root of the employers and the audit head it lists.", nameof(anchor));
        }

        return new ProofV1(
            anchor.Tenant,
            anchor.Date,
            employer,
            ordered[leafIndex],
            leafIndex,
            ordered.Count,
            MerkleTree.AuditPath(leafIndex, hashes),
            employerIndex,
            tenantHashes.Count,
            MerkleTree.AuditPath(employerIndex, tenantHashes),
            anchorSha256);
    }

    /// <summary>The canonical bytes of the proof: what <c>pruebas/{date}/{employeeId}.json</c> holds.</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long, an index or a count is out of its range, or the leaf is out of its form.</exception>
    public byte[] Canonicalize()
    {
        ArgumentNullException.ThrowIfNull(Leaf);
        ArgumentNullException.ThrowIfNull(AuditPath);
        ArgumentNullException.ThrowIfNull(TenantPath);
        ArgumentOutOfRangeException.ThrowIfNegative(LeafIndex);
        ArgumentOutOfRangeException.ThrowIfLessThan(LeafCount, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(EmployerIndex);
        ArgumentOutOfRangeException.ThrowIfLessThan(TenantLeafCount, 1);
        AnchorV1.RequireHash(AnchorSha256.Span, "The anchorSha256 of a proof has 32 bytes.", nameof(AnchorSha256));
        return Jcs.Canonicalize(new JsonObject
        {
            ["v"] = Version,
            ["tenant"] = LedgerV1.FormatId(Tenant),
            ["date"] = AnchorDocumentV1.FormatDate(Date),
            ["employer"] = LedgerV1.FormatId(Employer),
            ["leaf"] = Leaf.ToJson(),
            ["leafIndex"] = LeafIndex,
            ["leafCount"] = LeafCount,
            ["auditPath"] = PathNodes(AuditPath, nameof(AuditPath)),
            ["employerIndex"] = EmployerIndex,
            ["tenantLeafCount"] = TenantLeafCount,
            ["tenantPath"] = PathNodes(TenantPath, nameof(TenantPath)),
            ["anchorSha256"] = AnchorV1.Hex(AnchorSha256.Span),
        });
    }

    /// <summary>A proof read from its bytes. It does not check that they are canonical: <see cref="Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte})"/> does.</summary>
    /// <exception cref="ProofFormatException">The bytes are not a proof of version 1: other keys (in the proof or its leaf), another version, an id that
    /// is not a lowercase UUID, a day that does not exist, a hash that is not 64 lowercase hex digits, a path that is not an array of hashes, an index
    /// below 0, a count below 1, or an index or a count above 2³¹−1 (an index above 2³¹−2 has no tree to be in, and fails its verification).</exception>
    public static ProofV1 Parse(ReadOnlyMemory<byte> canonicalBytes)
    {
        try
        {
            using var document = AnchorV1.ParseJson(canonicalBytes, "proof");
            return Read(document.RootElement);
        }
        catch (AnchorFormatException exception)
        {
            throw new ProofFormatException(exception.Message, exception);
        }
        catch (InvalidOperationException exception)
        {
            // A string with a lone surrogate (only in bytes that are not canonical): the reader cannot give it as text.
            throw new ProofFormatException("A string of the proof is not text.", exception);
        }
    }

    /// <summary>
    /// Verifies the bytes of a proof against the bytes of the <c>anchor.json</c> of its day. The checks run in this order and the first one that fails
    /// is the verdict, so every verifier reports the same break: the proof is canonical (<see cref="ProofBreak.NotCanonical"/>) and a proof of version 1
    /// (<see cref="ProofBreak.MalformedProof"/>); then <see cref="Verify(ProofV1, ReadOnlyMemory{byte})"/>.
    /// </summary>
    public static ProofVerification Verify(ReadOnlyMemory<byte> proofBytes, ReadOnlyMemory<byte> anchorBytes)
    {
        if (!Jcs.IsCanonical(proofBytes))
        {
            return new ProofVerification(ProofBreak.NotCanonical);
        }

        ProofV1 proof;
        try
        {
            proof = Parse(proofBytes);
        }
        catch (ProofFormatException)
        {
            return new ProofVerification(ProofBreak.MalformedProof);
        }

        return Verify(proof, anchorBytes);
    }

    /// <summary>
    /// Verifies a proof against the bytes of the <c>anchor.json</c> of its day (ADR-IMP-010). The checks run in this order, and the first one that fails
    /// is the verdict:
    /// <list type="number">
    /// <item>the SHA-256 of <paramref name="anchorBytes"/> is <see cref="AnchorSha256"/> (<see cref="ProofBreak.AnchorSha256Mismatch"/>), and the bytes are
    /// canonical (<see cref="ProofBreak.AnchorNotCanonical"/>) and a document of <c>jornada-anchor/v1</c> (<see cref="ProofBreak.MalformedAnchor"/>);</item>
    /// <item>the tenant (<see cref="ProofBreak.WrongTenant"/>) and the day (<see cref="ProofBreak.WrongDate"/>) of the document are those of the proof;</item>
    /// <item>the element <see cref="EmployerIndex"/> of the document is <see cref="Employer"/> (<see cref="ProofBreak.WrongEmployer"/>), with
    /// <see cref="LeafCount"/> leaves (<see cref="ProofBreak.LeafCountMismatch"/>), and <see cref="TenantLeafCount"/> is the number of employers plus
    /// one, the head of the audit log (<see cref="ProofBreak.TenantLeafCountMismatch"/>);</item>
    /// <item>the leaf with <see cref="AuditPath"/> gives the root of that employer (<see cref="ProofBreak.LeafPathMismatch"/>);</item>
    /// <item>the element with <see cref="TenantPath"/> gives the <c>tenantRoot</c> of the document (<see cref="ProofBreak.TenantPathMismatch"/>).</item>
    /// </list>
    /// A proof built by hand out of its form is <see cref="ProofBreak.MalformedProof"/>.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> the SHA-256 is compared before the anchor is read, so a verifier given another <c>anchor.json</c> says so before judging that
    /// document. The <c>tenantRoot</c> is not recomputed from the employers of the document here: the chain of anchors does it
    /// (<see cref="AnchorVerifier"/>), and the proof only needs the anchored root.
    /// </remarks>
    public static ProofVerification Verify(ProofV1 proof, ReadOnlyMemory<byte> anchorBytes)
    {
        ArgumentNullException.ThrowIfNull(proof);
        try
        {
            proof.Canonicalize();
        }
        catch (ArgumentException)
        {
            return new ProofVerification(ProofBreak.MalformedProof);
        }

        return new ProofVerification(proof.Check(anchorBytes));
    }

    private ProofBreak? Check(ReadOnlyMemory<byte> anchorBytes)
    {
        if (!AnchorDocumentV1.Sha256(anchorBytes.Span).AsSpan().SequenceEqual(AnchorSha256.Span))
        {
            return ProofBreak.AnchorSha256Mismatch;
        }

        if (!Jcs.IsCanonical(anchorBytes))
        {
            return ProofBreak.AnchorNotCanonical;
        }

        AnchorDocumentV1 anchor;
        try
        {
            anchor = AnchorDocumentV1.Parse(anchorBytes);
        }
        catch (AnchorFormatException)
        {
            return ProofBreak.MalformedAnchor;
        }

        if (anchor.Tenant != Tenant)
        {
            return ProofBreak.WrongTenant;
        }

        if (anchor.Date != Date)
        {
            return ProofBreak.WrongDate;
        }

        if (EmployerIndex >= anchor.Employers.Count || anchor.Employers[EmployerIndex].Employer != Employer)
        {
            return ProofBreak.WrongEmployer;
        }

        var element = anchor.Employers[EmployerIndex];
        if (element.LeafCount != LeafCount)
        {
            return ProofBreak.LeafCountMismatch;
        }

        if (TenantLeafCount != anchor.Employers.Count + 1)
        {
            return ProofBreak.TenantLeafCountMismatch;
        }

        if (!MerkleTree.VerifyInclusion(Leaf.Hash(), LeafIndex, LeafCount, AuditPath, element.Root.Span))
        {
            return ProofBreak.LeafPathMismatch;
        }

        return MerkleTree.VerifyInclusion(MerkleTree.LeafHash(element.CanonicalBytes()), EmployerIndex, TenantLeafCount, TenantPath, anchor.TenantRoot.Span)
            ? null
            : ProofBreak.TenantPathMismatch;
    }

    private static ProofV1 Read(JsonElement root)
    {
        AnchorV1.RequireKeys(
            root,
            Keys,
            "A proof has exactly the keys v, tenant, date, employer, leaf, leafIndex, leafCount, auditPath, employerIndex, tenantLeafCount, tenantPath and anchorSha256.");
        if (AnchorV1.Integer(root, "v", "The v of a proof is an integer.") != Version)
        {
            throw new AnchorFormatException("The proof is not of version 1.");
        }

        return new ProofV1(
            AnchorV1.Id(root, "tenant", "The tenant of a proof is a UUID in lowercase."),
            AnchorV1.DayValue(root.GetProperty("date"), "The date of a proof is a day that exists, as yyyy-MM-dd."),
            AnchorV1.Id(root, "employer", "The employer of a proof is a UUID in lowercase."),
            AnchorLeafV1.Read(root.GetProperty("leaf")),
            Count(root, "leafIndex", 0),
            Count(root, "leafCount", 1),
            Hashes(root, "auditPath"),
            Count(root, "employerIndex", 0),
            Count(root, "tenantLeafCount", 1),
            Hashes(root, "tenantPath"),
            AnchorV1.HashText(root, "anchorSha256", "The anchorSha256 of a proof is 64 lowercase hex digits."));
    }

    private static int Count(JsonElement root, string name, int minimum)
    {
        var value = AnchorV1.Integer(root, name, $"The {name} of a proof is an integer.");
        return value >= minimum && value <= int.MaxValue
            ? (int)value
            : throw new AnchorFormatException($"The {name} of a proof is between {minimum} and 2^31-1.");
    }

    private static IReadOnlyList<byte[]> Hashes(JsonElement root, string name)
    {
        var message = $"The {name} of a proof is an array of hashes of 64 lowercase hex digits.";
        return AnchorV1.Items(root.GetProperty(name), message, item => AnchorV1.HashValue(item, message));
    }

    private static JsonArray PathNodes(IReadOnlyList<byte[]> path, string parameter)
    {
        var nodes = new JsonArray();
        foreach (var node in path)
        {
            AnchorV1.RequireHash(node, "Each hash of an audit path has 32 bytes.", parameter);
            nodes.Add(AnchorV1.Hex(node));
        }

        return nodes;
    }
}

/// <summary>The first thing that keeps a proof from proving its leaf. The names are those of the vectors (<c>package-v1/proof.json</c>) and of the reference verifier.</summary>
public enum ProofBreak
{
    /// <summary>The bytes of the proof are not their own canonical form.</summary>
    NotCanonical,

    /// <summary>The bytes are canonical JSON but not a proof of version 1, or a proof built by hand is out of its form.</summary>
    MalformedProof,

    /// <summary>The SHA-256 of the anchor given is not the <c>anchorSha256</c> of the proof: it is another document, or it was altered.</summary>
    AnchorSha256Mismatch,

    /// <summary>The anchor the proof names is not its own canonical form.</summary>
    AnchorNotCanonical,

    /// <summary>The anchor the proof names is canonical JSON but not a document of <c>jornada-anchor/v1</c>.</summary>
    MalformedAnchor,

    /// <summary>The document is of another tenant.</summary>
    WrongTenant,

    /// <summary>The document is of another day.</summary>
    WrongDate,

    /// <summary>The element <c>employerIndex</c> of the document does not exist or is another employer.</summary>
    WrongEmployer,

    /// <summary>The <c>leafCount</c> of the proof is not the one of its employer in the document.</summary>
    LeafCountMismatch,

    /// <summary>The <c>tenantLeafCount</c> of the proof is not the number of employers of the document plus one.</summary>
    TenantLeafCountMismatch,

    /// <summary>The leaf with its <c>auditPath</c> does not give the root of its employer: the leaf, its index or its path was altered.</summary>
    LeafPathMismatch,

    /// <summary>The element of the employer with the <c>tenantPath</c> does not give the <c>tenantRoot</c> of the document.</summary>
    TenantPathMismatch,
}

/// <summary>What the verification of a proof found.</summary>
/// <param name="Break">Why the proof does not prove its leaf, or null when it does.</param>
public sealed record ProofVerification(ProofBreak? Break)
{
    /// <summary>Whether the proof proves its leaf in the anchored <c>tenantRoot</c>.</summary>
    public bool IsValid => Break is null;
}

/// <summary>Bytes that are not a proof of <c>jornada-proof/v1</c>.</summary>
public sealed class ProofFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public ProofFormatException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public ProofFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public ProofFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
