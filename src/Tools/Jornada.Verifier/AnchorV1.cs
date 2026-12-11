using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Verifier;

/// <summary>
/// <c>jornada-anchor/v1</c>: the daily anchor of a tenant (05 §5.6, ADR-003 decisions 4 and 5; ADR-IMP-009). For each UTC day of <c>recordedAt</c>:
/// <list type="bullet">
/// <item>one leaf per (employer, employee) with entries that day, holding the last <c>seq</c> of the day and its <c>entryHash</c>
/// (<see cref="AnchorLeafV1"/>): proving the last entry proves every earlier one, since the chain links them;</item>
/// <item>an RFC 6962 tree per employer (<see cref="MerkleTree"/>) over its leaves sorted by employee;</item>
/// <item>a tree of the tenant over the elements of the employers (sorted by employer) followed by the head of the audit log at the end of the day;</item>
/// <item>the document <c>anchor.json</c> (<see cref="AnchorDocumentV1"/>), whose SHA-256 the next day's document carries as <c>prevAnchorSha256</c>.</item>
/// </list>
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 05 §5.6 fixes the tree, the leaf, the order of the leaves, the keys of the document and its chaining, but not how a hash is
/// written inside them, what the tenant tree hashes for each employer and for the audit head, the order of the employers, the <c>prevAnchorSha256</c>
/// of the first document, nor the bytes of the leaves file. This specification is the conservative reading (ADR-IMP-009, Propuesto): hashes in
/// lowercase hex (as 07 writes them in <c>GET /integrity/proofs</c>, whose <c>leaf</c> is exactly this object), the canonical form of each element as
/// the data of its leaf, ids sorted by their canonical text and a genesis of its own, like <c>jornada-audit/v1</c>.
/// </remarks>
public static class AnchorV1
{
    /// <summary>The name of the specification, which also opens the text of the genesis.</summary>
    public const string Specification = "jornada-anchor/v1";

    /// <summary>The value of <c>v</c> in every document of this version.</summary>
    public const int Version = 1;

    /// <summary>The value of <c>basis</c>: the day of a document is the UTC date of the <c>recordedAt</c> of its entries.</summary>
    public const string Basis = "UTC";

    /// <summary>The longest <c>generator</c> (06 ENT-DailyAnchor <c>Generator</c> vc(48)).</summary>
    public const int MaxGeneratorLength = 48;

    /// <summary>
    /// The <c>prevAnchorSha256</c> of the first document of a tenant: <c>SHA-256(UTF-8("jornada-anchor/v1|genesis|" + tenantId))</c>, with the id as a
    /// UUID in lowercase. A document of one tenant never chains to another's.
    /// </summary>
    public static byte[] Genesis(Guid tenantId) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(Specification + "|genesis|" + LedgerV1.FormatId(tenantId)));

    /// <summary>The order of employees in a tree and of employers in a document: by the canonical text of the id (a lowercase UUID), ordinal.</summary>
    /// <remarks>
    /// The text fixes the order for a verifier in any language. Not the order of a SQL Server <c>uniqueidentifier</c>, which compares the last group
    /// first: whoever builds a tree sorts the ids in memory with this function, never with an <c>ORDER BY</c> on the column.
    /// </remarks>
    public static int CompareIds(Guid left, Guid right) =>
        string.CompareOrdinal(LedgerV1.FormatId(left), LedgerV1.FormatId(right));

    /// <summary>The leaves of an employer in the order of its tree.</summary>
    /// <exception cref="ArgumentException">An employee appears twice: an employer has one leaf per employee.</exception>
    public static IReadOnlyList<AnchorLeafV1> OrderLeaves(IEnumerable<AnchorLeafV1> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        var ordered = leaves.ToList();
        ordered.Sort(static (left, right) => CompareIds(left.Employee, right.Employee));
        for (var index = 1; index < ordered.Count; index++)
        {
            if (ordered[index].Employee == ordered[index - 1].Employee)
            {
                throw new ArgumentException("An employer has one leaf per employee.", nameof(leaves));
            }
        }

        return ordered;
    }

    /// <summary>
    /// The element of an employer in the document: its id, how many leaves its tree has and its root, from its leaves in any order.
    /// </summary>
    /// <exception cref="ArgumentException">There are no leaves (an employer without entries that day is not in the document) or an employee appears twice.</exception>
    public static AnchorEmployerV1 Employer(Guid employer, IEnumerable<AnchorLeafV1> leaves)
    {
        var ordered = OrderLeaves(leaves);
        if (ordered.Count == 0)
        {
            throw new ArgumentException("An employer is in the document only with entries that day.", nameof(leaves));
        }

        return new AnchorEmployerV1(employer, ordered.Count, MerkleTree.Root(ordered.Select(static leaf => leaf.Hash()).ToList()));
    }

    /// <summary>
    /// The hashes of the leaves of the tenant tree: the element of each employer, in the order of the document, and the head of the audit log last.
    /// The tree always has a leaf, so the root of a day without activity is the hash of the audit head, never <see cref="MerkleTree.EmptyRoot"/>.
    /// </summary>
    public static IReadOnlyList<byte[]> TenantLeafHashes(IReadOnlyList<AnchorEmployerV1> employers, AnchorAuditHeadV1 audit)
    {
        ArgumentNullException.ThrowIfNull(employers);
        ArgumentNullException.ThrowIfNull(audit);
        var hashes = employers.Select(static employer => MerkleTree.LeafHash(employer.CanonicalBytes())).ToList();
        hashes.Add(MerkleTree.LeafHash(audit.CanonicalBytes()));
        return hashes;
    }

    /// <summary>The <c>tenantRoot</c>: the root of the tenant tree (<see cref="TenantLeafHashes"/>).</summary>
    public static byte[] TenantRoot(IReadOnlyList<AnchorEmployerV1> employers, AnchorAuditHeadV1 audit) =>
        MerkleTree.Root(TenantLeafHashes(employers, audit));

    /// <summary>
    /// The bytes of the leaves file of an employer (<c>…/leaves/{employerId}.jsonl.gz</c> before compressing it): the canonical form of each leaf, in the
    /// order of the tree, each one ended by a line feed. <c>LeavesSha256</c> (06 ENT-DailyMerkleRoot) is the SHA-256 of these bytes, so it does not
    /// depend on how the file is compressed.
    /// </summary>
    /// <exception cref="ArgumentException">An employee appears twice.</exception>
    public static byte[] LeavesFile(IEnumerable<AnchorLeafV1> leaves)
    {
        using var file = new MemoryStream();
        foreach (var leaf in OrderLeaves(leaves))
        {
            file.Write(leaf.CanonicalBytes());
            file.WriteByte((byte)'\n');
        }

        return file.ToArray();
    }

    /// <summary>The leaves of an employer read from the bytes of its leaves file, in the order of the file.</summary>
    /// <exception cref="AnchorFormatException">The bytes are not lines of canonical leaves ended by a line feed, sorted by employee without repeating any.</exception>
    public static IReadOnlyList<AnchorLeafV1> ParseLeavesFile(ReadOnlyMemory<byte> bytes)
    {
        var leaves = new List<AnchorLeafV1>();
        var rest = bytes;
        while (!rest.IsEmpty)
        {
            var end = rest.Span.IndexOf((byte)'\n');
            if (end < 0)
            {
                throw new AnchorFormatException("Each line of a leaves file ends with a line feed.");
            }

            var line = rest[..end];
            if (!Jcs.IsCanonical(line))
            {
                throw new AnchorFormatException("Each line of a leaves file is the canonical form of a leaf.");
            }

            var leaf = AnchorLeafV1.Parse(line);
            if (leaves.Count > 0 && CompareIds(leaves[^1].Employee, leaf.Employee) >= 0)
            {
                throw new AnchorFormatException("The leaves of a file are sorted by employee, without repeating any.");
            }

            leaves.Add(leaf);
            rest = rest[(end + 1)..];
        }

        return leaves;
    }

    internal static string Hex(ReadOnlySpan<byte> hash) => Convert.ToHexStringLower(hash);

    internal static void RequireHash(ReadOnlySpan<byte> hash, string message, string parameter)
    {
        if (hash.Length != LedgerV1.HashLength)
        {
            throw new ArgumentException(message, parameter);
        }
    }

    internal static void RequireKeys(JsonElement element, string[] keys, string message)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(keys, StringComparer.Ordinal))
        {
            throw new AnchorFormatException(message);
        }
    }

    internal static long Integer(JsonElement element, string name, string message) => IntegerValue(element.GetProperty(name), message);

    internal static string Text(JsonElement element, string name, string message) => TextValue(element.GetProperty(name), message);

    internal static Guid Id(JsonElement element, string name, string message) => IdValue(element.GetProperty(name), message);

    internal static byte[] HashText(JsonElement element, string name, string message) => HashValue(element.GetProperty(name), message);

    // The same readers for a value that is not a member (an item of an array, or a member that may be null), shared by jornada-proof/v1 and
    // jornada-manifest/v1, whose readers turn the AnchorFormatException into their own.
    internal static long IntegerValue(JsonElement value, string message) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : throw new AnchorFormatException(message);

    internal static string TextValue(JsonElement value, string message) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new AnchorFormatException(message);

    internal static Guid IdValue(JsonElement value, string message)
    {
        var text = TextValue(value, message);
        return LedgerEntryV1.LowercaseUuid().IsMatch(text) ? Guid.ParseExact(text, "D") : throw new AnchorFormatException(message);
    }

    internal static byte[] HashValue(JsonElement value, string message)
    {
        var text = TextValue(value, message);
        return text.Length == 2 * LedgerV1.HashLength && text.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
            ? Convert.FromHexString(text)
            : throw new AnchorFormatException(message);
    }

    internal static DateOnly DayValue(JsonElement value, string message)
    {
        var text = TextValue(value, message);
        return AnchorDocumentV1.DateText().IsMatch(text)
            && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : throw new AnchorFormatException(message);
    }

    internal static bool BooleanValue(JsonElement value, string message) =>
        value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new AnchorFormatException(message),
        };

    internal static IReadOnlyList<T> Items<T>(JsonElement value, string message, Func<JsonElement, T> read)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new AnchorFormatException(message);
        }

        return value.EnumerateArray().Select(read).ToList();
    }

    internal static JsonDocument ParseJson(ReadOnlyMemory<byte> bytes, string what)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException exception)
        {
            throw new AnchorFormatException($"The {what} is not JSON.", exception);
        }
    }
}

/// <summary>
/// A leaf of the tree of an employer: <c>{"employee","seq","entryHash"}</c> (05 §5.6), the last entry of the employee recorded that day under that
/// employer. Its data is <c>UTF-8(JCS(leaf))</c> and its hash <c>SHA-256(0x00 ‖ data)</c>.
/// </summary>
/// <param name="Employee">The employee who owns the chain.</param>
/// <param name="Seq">The <c>seq</c> of the last entry of the day under the employer (1 or more).</param>
/// <param name="EntryHash">The <c>entryHash</c> of that entry (32 bytes).</param>
public sealed record AnchorLeafV1(Guid Employee, long Seq, ReadOnlyMemory<byte> EntryHash)
{
    private static readonly string[] Keys = ["employee", "entryHash", "seq"];

    /// <summary>The data of the leaf: the canonical bytes of <c>{"employee","entryHash","seq"}</c>, with the hash in lowercase hex.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="Seq"/> is below 1 or above <see cref="Jcs.MaxSafeInteger"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="EntryHash"/> is not 32 bytes long.</exception>
    public byte[] CanonicalBytes() => Jcs.Canonicalize(ToJson());

    internal JsonObject ToJson()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Seq, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Seq, Jcs.MaxSafeInteger);
        AnchorV1.RequireHash(EntryHash.Span, "The entryHash of a leaf has 32 bytes.", nameof(EntryHash));
        return new JsonObject
        {
            ["employee"] = LedgerV1.FormatId(Employee),
            ["entryHash"] = AnchorV1.Hex(EntryHash.Span),
            ["seq"] = Seq,
        };
    }

    /// <summary>The hash of the leaf in the tree: <c>SHA-256(0x00 ‖ data)</c>.</summary>
    public byte[] Hash() => MerkleTree.LeafHash(CanonicalBytes());

    /// <summary>A leaf read from its data.</summary>
    /// <exception cref="AnchorFormatException">The bytes are not a leaf: other keys, an id that is not a lowercase UUID, a <c>seq</c> below 1 or a hash
    /// that is not 64 lowercase hex digits.</exception>
    public static AnchorLeafV1 Parse(ReadOnlyMemory<byte> canonicalBytes)
    {
        using var document = AnchorV1.ParseJson(canonicalBytes, "leaf");
        return Read(document.RootElement);
    }

    // A leaf as an object inside another document (the leaf of a jornada-proof/v1 proof), with the checks of Parse.
    internal static AnchorLeafV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "A leaf has exactly the keys employee, entryHash and seq.");
        var seq = AnchorV1.Integer(element, "seq", "The seq of a leaf is an integer.");
        if (seq < 1)
        {
            throw new AnchorFormatException("The seq of a leaf starts at 1.");
        }

        return new AnchorLeafV1(
            AnchorV1.Id(element, "employee", "The employee of a leaf is a UUID in lowercase."),
            seq,
            AnchorV1.HashText(element, "entryHash", "The entryHash of a leaf is 64 lowercase hex digits."));
    }
}

/// <summary>
/// The element of an employer in <c>anchor.json</c>: <c>{"employer","leafCount","root"}</c>. Its canonical bytes are also the data of its leaf in the
/// tenant tree, so the tenant root commits to the id and to the size of each tree, not only to its root.
/// </summary>
/// <param name="Employer">The employer (06 ENT-Employer).</param>
/// <param name="LeafCount">How many leaves its tree has (1 or more).</param>
/// <param name="Root">The root of its tree (32 bytes).</param>
public sealed record AnchorEmployerV1(Guid Employer, int LeafCount, ReadOnlyMemory<byte> Root)
{
    private static readonly string[] Keys = ["employer", "leafCount", "root"];

    /// <summary>The canonical bytes of the element, with the root in lowercase hex.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="LeafCount"/> is below 1.</exception>
    /// <exception cref="ArgumentException"><see cref="Root"/> is not 32 bytes long.</exception>
    public byte[] CanonicalBytes() => Jcs.Canonicalize(ToJson());

    internal JsonObject ToJson()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(LeafCount, 1);
        AnchorV1.RequireHash(Root.Span, "The root of an employer has 32 bytes.", nameof(Root));
        return new JsonObject
        {
            ["employer"] = LedgerV1.FormatId(Employer),
            ["leafCount"] = LeafCount,
            ["root"] = AnchorV1.Hex(Root.Span),
        };
    }

    internal static AnchorEmployerV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "An employer has exactly the keys employer, leafCount and root.");
        var count = AnchorV1.Integer(element, "leafCount", "The leafCount of an employer is an integer.");
        if (count is < 1 or > int.MaxValue)
        {
            throw new AnchorFormatException("The leafCount of an employer is 1 or more.");
        }

        return new AnchorEmployerV1(
            AnchorV1.Id(element, "employer", "The employer of an element is a UUID in lowercase."),
            (int)count,
            AnchorV1.HashText(element, "root", "The root of an employer is 64 lowercase hex digits."));
    }
}

/// <summary>
/// The head of the audit log of the tenant at the end of the day (<c>jornada-audit/v1</c>, 06 ENT-DailyAnchor <c>AuditSeq</c> and
/// <c>AuditEntryHash</c>): <c>{"seq","entryHash"}</c>. A tenant without audit entries yet has <c>seq</c> 0 and the genesis of its audit log
/// (<see cref="AuditV1.Genesis"/>), as its chain head would.
/// </summary>
/// <param name="Seq">The <c>seq</c> of the last audit entry recorded before the end of the day (0 when there is none).</param>
/// <param name="EntryHash">Its <c>entryHash</c> (32 bytes).</param>
public sealed record AnchorAuditHeadV1(long Seq, ReadOnlyMemory<byte> EntryHash)
{
    private static readonly string[] Keys = ["entryHash", "seq"];

    /// <summary>The canonical bytes of the head, with the hash in lowercase hex: also the data of the last leaf of the tenant tree.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="Seq"/> is negative or above <see cref="Jcs.MaxSafeInteger"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="EntryHash"/> is not 32 bytes long.</exception>
    public byte[] CanonicalBytes() => Jcs.Canonicalize(ToJson());

    internal JsonObject ToJson()
    {
        ArgumentOutOfRangeException.ThrowIfNegative(Seq);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Seq, Jcs.MaxSafeInteger);
        AnchorV1.RequireHash(EntryHash.Span, "The entryHash of the audit head has 32 bytes.", nameof(EntryHash));
        return new JsonObject { ["entryHash"] = AnchorV1.Hex(EntryHash.Span), ["seq"] = Seq };
    }

    internal static AnchorAuditHeadV1 Read(JsonElement element)
    {
        AnchorV1.RequireKeys(element, Keys, "The audit head has exactly the keys entryHash and seq.");
        var seq = AnchorV1.Integer(element, "seq", "The seq of the audit head is an integer.");
        if (seq < 0)
        {
            throw new AnchorFormatException("The seq of the audit head is 0 or more.");
        }

        return new AnchorAuditHeadV1(seq, AnchorV1.HashText(element, "entryHash", "The entryHash of the audit head is 64 lowercase hex digits."));
    }
}

/// <summary>Bytes that are not a document, a leaf or a leaves file of <c>jornada-anchor/v1</c>.</summary>
public sealed class AnchorFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public AnchorFormatException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public AnchorFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public AnchorFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
