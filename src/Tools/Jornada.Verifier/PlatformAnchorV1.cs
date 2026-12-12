using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier;

/// <summary>
/// <c>jornada-platform-anchor/v1</c>: the daily root of the platform (05 §5.6, "raíz de plataforma"; ADR-IMP-013), the public witness of the daily
/// anchors of every tenant. For each UTC day:
/// <list type="bullet">
/// <item>one leaf per tenant whose <c>anchor.json</c> of that day exists (<see cref="PlatformLeafV1"/>): the hash of its id and the
/// <c>anchorSha256</c> of its document, never the id itself;</item>
/// <item>an RFC 6962 tree (<see cref="MerkleTree"/>) over the leaves sorted by that hash; without tenants, the empty tree <c>SHA-256("")</c>;</item>
/// <item>the document <c>platform.json</c> (<see cref="PlatformDocumentV1"/>), chained to the previous day by <c>prevPlatformSha256</c>, written even
/// on a day without tenants, and without the number of leaves;</item>
/// <item>the proof of one tenant (<see cref="PlatformProofV1"/>), which is what is published instead of the list of leaves.</item>
/// </list>
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 05 §5.6 says only "Merkle de <c>(tenantId hasheado, anchorSha256)</c>" published as a public witness without personal data. The
/// rest follows <c>jornada-anchor/v1</c> (ADR-IMP-009): hashes in lowercase hex, the canonical form (JCS) as the data of each leaf, ids in their
/// canonical text, an instant with milliseconds in UTC and a genesis that names the specification (ADR-IMP-013, Propuesto).
/// </remarks>
public static class PlatformAnchorV1
{
    /// <summary>The name of the specification, which also opens the texts of the genesis and of the hash of a tenant.</summary>
    public const string Specification = "jornada-platform-anchor/v1";

    /// <summary>The value of <c>v</c> in every document and proof of this version.</summary>
    public const int Version = 1;

    /// <summary>The value of <c>basis</c>: the day of a document is the UTC day of the anchors it holds, which is the UTC day of their entries.</summary>
    public const string Basis = "UTC";

    /// <summary>
    /// The <c>prevPlatformSha256</c> of the first document of the platform: <c>SHA-256(UTF-8("jornada-platform-anchor/v1|genesis"))</c>. There is one
    /// chain per platform, so the text names no tenant.
    /// </summary>
    public static byte[] Genesis() => SHA256.HashData(Encoding.UTF8.GetBytes(Specification + "|genesis"));

    /// <summary>
    /// The <c>tenant</c> of a leaf and of a proof: <c>SHA-256(UTF-8("jornada-platform-anchor/v1|tenant|" + tenantId))</c>, with the id as a UUID in
    /// lowercase, the text <c>jornada-anchor/v1</c> writes in <c>tenant</c>. Whoever holds an <c>anchor.json</c> computes it; the public document
    /// never names a tenant.
    /// </summary>
    public static byte[] TenantHash(Guid tenantId) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(Specification + "|tenant|" + LedgerV1.FormatId(tenantId)));

    /// <summary>
    /// The order of the leaves: by the hash of the tenant, byte by byte, which is the ordinal order of its lowercase hex text. A verifier in any language
    /// sorts the text and gets the same tree.
    /// </summary>
    public static int CompareTenants(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right) => left.SequenceCompareTo(right);

    /// <summary>The leaves in the order of the tree.</summary>
    /// <exception cref="ArgumentException">A tenant appears twice (the platform has one leaf per tenant and day), or a hash is not 32 bytes long.</exception>
    public static IReadOnlyList<PlatformLeafV1> OrderLeaves(IEnumerable<PlatformLeafV1> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        var ordered = leaves.ToList();
        foreach (var leaf in ordered)
        {
            ArgumentNullException.ThrowIfNull(leaf, nameof(leaves));
            AnchorV1.RequireHash(leaf.Tenant.Span, "The tenant of a leaf has 32 bytes.", nameof(leaves));
            AnchorV1.RequireHash(leaf.AnchorSha256.Span, "The anchorSha256 of a leaf has 32 bytes.", nameof(leaves));
        }

        ordered.Sort(static (left, right) => CompareTenants(left.Tenant.Span, right.Tenant.Span));
        for (var index = 1; index < ordered.Count; index++)
        {
            if (CompareTenants(ordered[index].Tenant.Span, ordered[index - 1].Tenant.Span) == 0)
            {
                throw new ArgumentException("The platform has one leaf per tenant and day.", nameof(leaves));
            }
        }

        return ordered;
    }

    /// <summary>The <c>root</c> of a day: the RFC 6962 root of the leaves, in any order, sorted by <see cref="CompareTenants"/>; <c>SHA-256("")</c> without any.</summary>
    /// <exception cref="ArgumentException">A tenant appears twice, or a hash is not 32 bytes long.</exception>
    public static byte[] Root(IEnumerable<PlatformLeafV1> leaves) => MerkleTree.Root(LeafHashes(OrderLeaves(leaves)));

    /// <summary>
    /// The bytes of the leaves file of a day (<c>…/leaves.jsonl.gz</c> before compressing it): the canonical form of each leaf, in the order of the
    /// tree, each one ended by a line feed; empty on a day without tenants. The file is kept with the document and never published (ADR-IMP-013).
    /// </summary>
    /// <exception cref="ArgumentException">A tenant appears twice, or a hash is not 32 bytes long.</exception>
    public static byte[] LeavesFile(IEnumerable<PlatformLeafV1> leaves)
    {
        using var file = new MemoryStream();
        foreach (var leaf in OrderLeaves(leaves))
        {
            file.Write(leaf.CanonicalBytes());
            file.WriteByte((byte)'\n');
        }

        return file.ToArray();
    }

    /// <summary>The leaves of a day read from the bytes of its leaves file, in the order of the file.</summary>
    /// <exception cref="PlatformAnchorFormatException">The bytes are not lines of canonical leaves ended by a line feed, sorted by tenant without
    /// repeating any.</exception>
    public static IReadOnlyList<PlatformLeafV1> ParseLeavesFile(ReadOnlyMemory<byte> bytes)
    {
        var leaves = new List<PlatformLeafV1>();
        var rest = bytes;
        while (!rest.IsEmpty)
        {
            var end = rest.Span.IndexOf((byte)'\n');
            if (end < 0)
            {
                throw new PlatformAnchorFormatException("Each line of a leaves file ends with a line feed.");
            }

            var line = rest[..end];
            if (!Jcs.IsCanonical(line))
            {
                throw new PlatformAnchorFormatException("Each line of a leaves file is the canonical form of a leaf.");
            }

            var leaf = PlatformLeafV1.Parse(line);
            if (leaves.Count > 0 && CompareTenants(leaves[^1].Tenant.Span, leaf.Tenant.Span) >= 0)
            {
                throw new PlatformAnchorFormatException("The leaves of a file are sorted by tenant, without repeating any.");
            }

            leaves.Add(leaf);
            rest = rest[(end + 1)..];
        }

        return leaves;
    }

    internal static List<byte[]> LeafHashes(IReadOnlyList<PlatformLeafV1> ordered) => [.. ordered.Select(static leaf => leaf.Hash())];

    // The readers of jornada-anchor/v1 throw AnchorFormatException; this specification gives its own exception, as jornada-proof/v1 does.
    internal static T Read<T>(ReadOnlyMemory<byte> bytes, string what, Func<JsonElement, T> read)
    {
        try
        {
            using var document = AnchorV1.ParseJson(bytes, what);
            return read(document.RootElement);
        }
        catch (AnchorFormatException exception)
        {
            throw new PlatformAnchorFormatException(exception.Message, exception);
        }
        catch (InvalidOperationException exception)
        {
            // A string with a lone surrogate (only in bytes that are not canonical): the reader cannot give it as text.
            throw new PlatformAnchorFormatException($"A string of the {what} is not text.", exception);
        }
    }
}

/// <summary>
/// A leaf of the tree of the platform: <c>{"anchorSha256","tenant"}</c>, with <c>tenant</c> the hash of the id of the tenant
/// (<see cref="PlatformAnchorV1.TenantHash"/>) and <c>anchorSha256</c> the SHA-256 of the bytes of its <c>anchor.json</c> of the day. Its data is
/// <c>UTF-8(JCS(leaf))</c> and its hash <c>SHA-256(0x00 ‖ data)</c>.
/// </summary>
/// <param name="Tenant">The hash of the id of the tenant (32 bytes).</param>
/// <param name="AnchorSha256">The <c>anchorSha256</c> of its document of the day (32 bytes).</param>
public sealed record PlatformLeafV1(ReadOnlyMemory<byte> Tenant, ReadOnlyMemory<byte> AnchorSha256)
{
    private static readonly string[] Keys = ["anchorSha256", "tenant"];

    /// <summary>The leaf of a tenant from the bytes of its <c>anchor.json</c> of the day, as the blob holds them.</summary>
    public static PlatformLeafV1 Of(Guid tenantId, ReadOnlySpan<byte> anchorBytes) =>
        new(PlatformAnchorV1.TenantHash(tenantId), AnchorDocumentV1.Sha256(anchorBytes));

    /// <summary>The data of the leaf: the canonical bytes of <c>{"anchorSha256","tenant"}</c>, both hashes in lowercase hex.</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long.</exception>
    public byte[] CanonicalBytes() => Jcs.Canonicalize(ToJson());

    /// <summary>The hash of the leaf in the tree: <c>SHA-256(0x00 ‖ data)</c>.</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long.</exception>
    public byte[] Hash() => MerkleTree.LeafHash(CanonicalBytes());

    /// <summary>A leaf read from its data. It does not check that the bytes are canonical: the leaves file does.</summary>
    /// <exception cref="PlatformAnchorFormatException">The bytes are not a leaf: other keys, or a hash that is not 64 lowercase hex digits.</exception>
    public static PlatformLeafV1 Parse(ReadOnlyMemory<byte> canonicalBytes) => PlatformAnchorV1.Read(canonicalBytes, "leaf", Read);

    internal JsonObject ToJson()
    {
        AnchorV1.RequireHash(Tenant.Span, "The tenant of a leaf has 32 bytes.", nameof(Tenant));
        AnchorV1.RequireHash(AnchorSha256.Span, "The anchorSha256 of a leaf has 32 bytes.", nameof(AnchorSha256));
        return new JsonObject { ["anchorSha256"] = AnchorV1.Hex(AnchorSha256.Span), ["tenant"] = AnchorV1.Hex(Tenant.Span) };
    }

    private static PlatformLeafV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "A leaf has exactly the keys anchorSha256 and tenant.");
        return new PlatformLeafV1(
            AnchorV1.HashText(element, "tenant", "The tenant of a leaf is 64 lowercase hex digits."),
            AnchorV1.HashText(element, "anchorSha256", "The anchorSha256 of a leaf is 64 lowercase hex digits."));
    }
}

/// <summary>
/// The document <c>platform.json</c> of a UTC day (05 §5.6):
/// <c>{"v":1,"date","basis":"UTC","prevPlatformSha256","root","generatedAt","generator"}</c>. The blob holds exactly its canonical bytes, and
/// <c>platformSha256</c> is their SHA-256 (<see cref="Sha256"/>), which the next day's document carries as <c>prevPlatformSha256</c> and a proof
/// carries to name it. It does not carry the number of leaves (ADR-IMP-013).
/// </summary>
/// <param name="Date">The UTC day of the anchors it holds.</param>
/// <param name="PrevPlatformSha256">The <c>platformSha256</c> of the document of the day before, or <see cref="PlatformAnchorV1.Genesis"/> for the first one.</param>
/// <param name="Root">The root of the tree of the day (<see cref="PlatformAnchorV1.Root"/>).</param>
/// <param name="GeneratedAt">When the document was generated, as the canonical form writes an instant.</param>
/// <param name="Generator">What generated it (<c>Jornada.Worker/1.4.2</c>): printable ASCII without spaces, at most 48 characters.</param>
public sealed record PlatformDocumentV1(DateOnly Date, ReadOnlyMemory<byte> PrevPlatformSha256, ReadOnlyMemory<byte> Root, string GeneratedAt, string Generator)
{
    private static readonly string[] Keys = ["basis", "date", "generatedAt", "generator", "prevPlatformSha256", "root", "v"];

    /// <summary>A new document, with its <c>root</c> computed from the leaves of the day, in any order (none on a day without tenants).</summary>
    /// <exception cref="ArgumentException">A tenant appears twice, a hash is not 32 bytes long or the generator is not in its form.</exception>
    public static PlatformDocumentV1 Create(
        DateOnly date,
        ReadOnlyMemory<byte> prevPlatformSha256,
        IEnumerable<PlatformLeafV1> leaves,
        DateTimeOffset generatedAt,
        string generator)
    {
        ArgumentNullException.ThrowIfNull(generator);
        AnchorV1.RequireHash(prevPlatformSha256.Span, "The prevPlatformSha256 of a document has 32 bytes.", nameof(prevPlatformSha256));
        if (!AnchorDocumentV1.GeneratorText().IsMatch(generator))
        {
            throw new ArgumentException("A generator is printable ASCII without spaces, of 1 to 48 characters.", nameof(generator));
        }

        return new PlatformDocumentV1(date, prevPlatformSha256, PlatformAnchorV1.Root(leaves), LedgerV1.FormatInstant(generatedAt), generator);
    }

    /// <summary>The canonical bytes of the document: what the blob holds.</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long, or the instant or the generator is not in its form.</exception>
    public byte[] Canonicalize()
    {
        AnchorV1.RequireHash(PrevPlatformSha256.Span, "The prevPlatformSha256 of a document has 32 bytes.", nameof(PrevPlatformSha256));
        AnchorV1.RequireHash(Root.Span, "The root of a document has 32 bytes.", nameof(Root));
        if (GeneratedAt is null || !LedgerEntryV1.IsInstant(GeneratedAt))
        {
            throw new ArgumentException("The generatedAt of a document is RFC 3339 in UTC with milliseconds.", nameof(GeneratedAt));
        }

        if (Generator is null || !AnchorDocumentV1.GeneratorText().IsMatch(Generator))
        {
            throw new ArgumentException("A generator is printable ASCII without spaces, of 1 to 48 characters.", nameof(Generator));
        }

        return Jcs.Canonicalize(new JsonObject
        {
            ["v"] = PlatformAnchorV1.Version,
            ["date"] = AnchorDocumentV1.FormatDate(Date),
            ["basis"] = PlatformAnchorV1.Basis,
            ["prevPlatformSha256"] = AnchorV1.Hex(PrevPlatformSha256.Span),
            ["root"] = AnchorV1.Hex(Root.Span),
            ["generatedAt"] = GeneratedAt,
            ["generator"] = Generator,
        });
    }

    /// <summary>The <c>platformSha256</c> of a document: the SHA-256 of the bytes of its blob.</summary>
    public static byte[] Sha256(ReadOnlySpan<byte> canonicalBytes) => SHA256.HashData(canonicalBytes);

    /// <summary>A document read from the bytes of its blob. It does not check that they are canonical: <see cref="PlatformAnchorVerifier"/> does.</summary>
    /// <exception cref="PlatformAnchorFormatException">The bytes are not a document of version 1: other keys (also a <c>leafCount</c>), another version
    /// or basis, a day that does not exist, a hash that is not 64 lowercase hex digits, an instant not in the canonical format or a generator out of its
    /// form.</exception>
    public static PlatformDocumentV1 Parse(ReadOnlyMemory<byte> canonicalBytes) => PlatformAnchorV1.Read(canonicalBytes, "document", Read);

    private static PlatformDocumentV1 Read(JsonElement root)
    {
        AnchorV1.RequireKeys(root, Keys, "A document has exactly the keys v, date, basis, prevPlatformSha256, root, generatedAt and generator.");
        if (AnchorV1.Integer(root, "v", "The v of a document is an integer.") != PlatformAnchorV1.Version)
        {
            throw new AnchorFormatException("The document is not of version 1.");
        }

        if (AnchorV1.Text(root, "basis", "The basis of a document is a string.") != PlatformAnchorV1.Basis)
        {
            throw new AnchorFormatException("The basis of a document is UTC.");
        }

        var generatedAt = AnchorV1.Text(root, "generatedAt", "The generatedAt of a document is a string.");
        if (!LedgerEntryV1.IsInstant(generatedAt))
        {
            throw new AnchorFormatException("The generatedAt of a document is RFC 3339 in UTC with milliseconds.");
        }

        var generator = AnchorV1.Text(root, "generator", "The generator of a document is a string.");
        if (!AnchorDocumentV1.GeneratorText().IsMatch(generator))
        {
            throw new AnchorFormatException("The generator of a document is printable ASCII without spaces, of 1 to 48 characters.");
        }

        return new PlatformDocumentV1(
            AnchorV1.DayValue(root.GetProperty("date"), "The date of a document is a day that exists, as yyyy-MM-dd."),
            AnchorV1.HashText(root, "prevPlatformSha256", "The prevPlatformSha256 of a document is 64 lowercase hex digits."),
            AnchorV1.HashText(root, "root", "The root of a document is 64 lowercase hex digits."),
            generatedAt,
            generator);
    }
}

/// <summary>Bytes that are not a document, a leaf, a leaves file or a proof of <c>jornada-platform-anchor/v1</c>.</summary>
public sealed class PlatformAnchorFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public PlatformAnchorFormatException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public PlatformAnchorFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public PlatformAnchorFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
