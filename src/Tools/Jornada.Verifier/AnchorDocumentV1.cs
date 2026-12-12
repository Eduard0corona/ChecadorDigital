using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// The document <c>anchor.json</c> of a tenant and a UTC day (05 §5.6):
/// <c>{"v":1,"tenant","date","basis":"UTC","prevAnchorSha256","employers":[{"employer","leafCount","root"}],"audit":{"seq","entryHash"},"tenantRoot","generatedAt","generator"}</c>.
/// The blob holds exactly its canonical bytes, and <c>anchorSha256</c> is their SHA-256 (<see cref="Sha256"/>), which the next day's document carries
/// as <c>prevAnchorSha256</c>: a day missing or rewritten breaks the chain of documents.
/// </summary>
/// <param name="Tenant">The tenant.</param>
/// <param name="Date">The UTC day of the <c>recordedAt</c> of the entries it anchors.</param>
/// <param name="PrevAnchorSha256">The <c>anchorSha256</c> of the document of the day before, or <see cref="AnchorV1.Genesis"/> for the first one.</param>
/// <param name="Employers">The employers with entries that day, sorted by id (<see cref="AnchorV1.CompareIds"/>); empty on a day without activity.</param>
/// <param name="Audit">The head of the audit log of the tenant at the end of the day.</param>
/// <param name="TenantRoot">The root of the tenant tree (<see cref="AnchorV1.TenantRoot"/>).</param>
/// <param name="GeneratedAt">When the document was generated, as the canonical form writes an instant.</param>
/// <param name="Generator">What generated it (<c>Jornada.Worker/1.4.2</c>): printable ASCII without spaces, at most 48 characters.</param>
public sealed partial record AnchorDocumentV1(
    Guid Tenant,
    DateOnly Date,
    ReadOnlyMemory<byte> PrevAnchorSha256,
    IReadOnlyList<AnchorEmployerV1> Employers,
    AnchorAuditHeadV1 Audit,
    ReadOnlyMemory<byte> TenantRoot,
    string GeneratedAt,
    string Generator)
{
    private static readonly string[] Keys = ["audit", "basis", "date", "employers", "generatedAt", "generator", "prevAnchorSha256", "tenant", "tenantRoot", "v"];

    /// <summary>A new document, with its employers sorted and its <c>tenantRoot</c> computed from them and from the audit head.</summary>
    /// <exception cref="ArgumentException">An employer appears twice, a hash is not 32 bytes long or the generator is not in its form.</exception>
    public static AnchorDocumentV1 Create(
        Guid tenant,
        DateOnly date,
        ReadOnlyMemory<byte> prevAnchorSha256,
        IEnumerable<AnchorEmployerV1> employers,
        AnchorAuditHeadV1 audit,
        DateTimeOffset generatedAt,
        string generator)
    {
        ArgumentNullException.ThrowIfNull(employers);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(generator);
        AnchorV1.RequireHash(prevAnchorSha256.Span, "The prevAnchorSha256 of a document has 32 bytes.", nameof(prevAnchorSha256));
        if (!GeneratorText().IsMatch(generator))
        {
            throw new ArgumentException("A generator is printable ASCII without spaces, of 1 to 48 characters.", nameof(generator));
        }

        var ordered = employers.ToList();
        ordered.Sort(static (left, right) => AnchorV1.CompareIds(left.Employer, right.Employer));
        for (var index = 1; index < ordered.Count; index++)
        {
            if (ordered[index].Employer == ordered[index - 1].Employer)
            {
                throw new ArgumentException("An employer appears once in a document.", nameof(employers));
            }
        }

        return new AnchorDocumentV1(
            tenant, date, prevAnchorSha256, ordered, audit, AnchorV1.TenantRoot(ordered, audit), LedgerV1.FormatInstant(generatedAt), generator);
    }

    /// <summary>The canonical bytes of the document: what the blob holds.</summary>
    /// <exception cref="ArgumentException">A hash is not 32 bytes long, the employers are not sorted without repeating any, or the instant or the
    /// generator is not in its form.</exception>
    public byte[] Canonicalize()
    {
        AnchorV1.RequireHash(PrevAnchorSha256.Span, "The prevAnchorSha256 of a document has 32 bytes.", nameof(PrevAnchorSha256));
        AnchorV1.RequireHash(TenantRoot.Span, "The tenantRoot of a document has 32 bytes.", nameof(TenantRoot));
        ArgumentNullException.ThrowIfNull(Employers);
        ArgumentNullException.ThrowIfNull(Audit);
        if (!LedgerEntryV1.IsInstant(GeneratedAt))
        {
            throw new ArgumentException("The generatedAt of a document is RFC 3339 in UTC with milliseconds.", nameof(GeneratedAt));
        }

        if (Generator is null || !GeneratorText().IsMatch(Generator))
        {
            throw new ArgumentException("A generator is printable ASCII without spaces, of 1 to 48 characters.", nameof(Generator));
        }

        var employers = new JsonArray();
        for (var index = 0; index < Employers.Count; index++)
        {
            if (index > 0 && AnchorV1.CompareIds(Employers[index - 1].Employer, Employers[index].Employer) >= 0)
            {
                throw new ArgumentException("The employers of a document are sorted by id, without repeating any.", nameof(Employers));
            }

            employers.Add(Employers[index].ToJson());
        }

        return Jcs.Canonicalize(new JsonObject
        {
            ["v"] = AnchorV1.Version,
            ["tenant"] = LedgerV1.FormatId(Tenant),
            ["date"] = FormatDate(Date),
            ["basis"] = AnchorV1.Basis,
            ["prevAnchorSha256"] = AnchorV1.Hex(PrevAnchorSha256.Span),
            ["employers"] = employers,
            ["audit"] = Audit.ToJson(),
            ["tenantRoot"] = AnchorV1.Hex(TenantRoot.Span),
            ["generatedAt"] = GeneratedAt,
            ["generator"] = Generator,
        });
    }

    /// <summary>The <c>anchorSha256</c> of a document: the SHA-256 of the bytes of its blob.</summary>
    public static byte[] Sha256(ReadOnlySpan<byte> canonicalBytes) => SHA256.HashData(canonicalBytes);

    /// <summary>A day as the document writes it: <c>yyyy-MM-dd</c>.</summary>
    public static string FormatDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A document read from the bytes of its blob.</summary>
    /// <exception cref="AnchorFormatException">The bytes are not a document of version 1: other keys (in the document, an employer or the audit head),
    /// another version or basis, an id that is not a lowercase UUID, a day that does not exist, a hash that is not 64 lowercase hex digits, employers
    /// not sorted or repeated, an instant not in the canonical format or a generator out of its form.</exception>
    public static AnchorDocumentV1 Parse(ReadOnlyMemory<byte> canonicalBytes)
    {
        using var document = AnchorV1.ParseJson(canonicalBytes, "document");
        var root = document.RootElement;
        AnchorV1.RequireKeys(
            root,
            Keys,
            "A document has exactly the keys v, tenant, date, basis, prevAnchorSha256, employers, audit, tenantRoot, generatedAt and generator.");
        if (AnchorV1.Integer(root, "v", "The v of a document is an integer.") != AnchorV1.Version)
        {
            throw new AnchorFormatException("The document is not of version 1.");
        }

        if (AnchorV1.Text(root, "basis", "The basis of a document is a string.") != AnchorV1.Basis)
        {
            throw new AnchorFormatException("The basis of a document is UTC.");
        }

        var dateText = AnchorV1.Text(root, "date", "The date of a document is a string.");
        if (!DateText().IsMatch(dateText)
            || !DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new AnchorFormatException("The date of a document is a day that exists, as yyyy-MM-dd.");
        }

        var generatedAt = AnchorV1.Text(root, "generatedAt", "The generatedAt of a document is a string.");
        if (!LedgerEntryV1.IsInstant(generatedAt))
        {
            throw new AnchorFormatException("The generatedAt of a document is RFC 3339 in UTC with milliseconds.");
        }

        var generator = AnchorV1.Text(root, "generator", "The generator of a document is a string.");
        if (!GeneratorText().IsMatch(generator))
        {
            throw new AnchorFormatException("The generator of a document is printable ASCII without spaces, of 1 to 48 characters.");
        }

        var list = root.GetProperty("employers");
        if (list.ValueKind != JsonValueKind.Array)
        {
            throw new AnchorFormatException("The employers of a document are an array.");
        }

        var employers = new List<AnchorEmployerV1>();
        foreach (var element in list.EnumerateArray())
        {
            var employer = AnchorEmployerV1.Read(element);
            if (employers.Count > 0 && AnchorV1.CompareIds(employers[^1].Employer, employer.Employer) >= 0)
            {
                throw new AnchorFormatException("The employers of a document are sorted by id, without repeating any.");
            }

            employers.Add(employer);
        }

        return new AnchorDocumentV1(
            AnchorV1.Id(root, "tenant", "The tenant of a document is a UUID in lowercase."),
            date,
            AnchorV1.HashText(root, "prevAnchorSha256", "The prevAnchorSha256 of a document is 64 lowercase hex digits."),
            employers,
            AnchorAuditHeadV1.Read(root.GetProperty("audit")),
            AnchorV1.HashText(root, "tenantRoot", "The tenantRoot of a document is 64 lowercase hex digits."),
            generatedAt,
            generator);
    }

    // \z and never $, as in the other envelopes: the same verdict as the reference verifier on the same bytes.
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z", RegexOptions.CultureInvariant)]
    internal static partial Regex DateText();

    [GeneratedRegex(@"^[!-~]{1,48}\z", RegexOptions.CultureInvariant)]
    internal static partial Regex GeneratorText();
}
