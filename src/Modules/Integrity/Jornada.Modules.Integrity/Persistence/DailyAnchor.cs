using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// The SQL index of the <c>anchor.json</c> of a tenant and a UTC day (06 ENT-DailyAnchor, 05 §5.6): the document itself is the WORM blob at
/// <see cref="BlobPath"/>, and this row keeps its hash, its ETag and its version for a quick lookup. <c>AnchorDailyRootsJob</c> writes the blobs first and
/// then this row with its <see cref="DailyMerkleRoot"/> rows in one transaction (06 §10.3). Only <see cref="VerifiedAtUtc"/> and
/// <see cref="VerificationStatus"/> change, when <c>VerifyIntegrityJob</c> compares the row with the blob (<c>db/security/table-classes.json</c>).
/// </summary>
internal sealed class DailyAnchor : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The UTC day of the <c>recordedAt</c> of the entries it anchors (05 §5.6).</summary>
    public DateOnly AnchorDate { get; set; }

    /// <summary>The SHA-256 of the canonical bytes of the document, which are the bytes of the blob.</summary>
    public byte[] AnchorSha256 { get; set; } = [];

    /// <summary>The <c>prevAnchorSha256</c> of the document: the hash of the document of the day before, or the genesis of the tenant.</summary>
    public byte[] PrevAnchorSha256 { get; set; } = [];

    /// <summary>The <c>tenantRoot</c> of the document.</summary>
    public byte[] TenantRoot { get; set; } = [];

    /// <summary>The <c>audit.seq</c> of the document: the last entry of the audit log of the tenant that day; 0 while the log is empty.</summary>
    public long AuditSeq { get; set; }

    /// <summary>The <c>audit.entryHash</c> of the document: that entry, or the genesis of the log while it is empty.</summary>
    public byte[] AuditEntryHash { get; set; } = [];

    /// <summary>The leaves of all the employers of the document.</summary>
    public int LeafTotal { get; set; }

    /// <summary><c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json</c> (05 §5.6); its check constraint ties it to the tenant and the day of the row.</summary>
    public string BlobPath { get; set; } = "";

    /// <summary>The version of the blob, when the account keeps versions.</summary>
    public string? BlobVersionId { get; set; }

    public string BlobETag { get; set; } = "";

    /// <summary>The <c>generatedAt</c> of the document.</summary>
    public DateTime GeneratedAtUtc { get; set; }

    /// <summary>The <c>generator</c> of the document (<c>Jornada.Worker/1.4.2</c>).</summary>
    public string Generator { get; set; } = "";

    /// <summary>When <c>VerifyIntegrityJob</c> last compared the row with the blob; null while <see cref="VerificationStatus"/> is <c>Pending</c>.</summary>
    public DateTime? VerifiedAtUtc { get; set; }

    /// <summary>One of <see cref="AnchorVerificationStatuses.All"/>.</summary>
    public string VerificationStatus { get; set; } = AnchorVerificationStatuses.Pending;
}

/// <summary>The values of <see cref="DailyAnchor.VerificationStatus"/> (06 ENT-DailyAnchor).</summary>
internal static class AnchorVerificationStatuses
{
    /// <summary>Written, not yet compared with its blob.</summary>
    public const string Pending = "Pending";

    /// <summary>The blob has the hash of the row.</summary>
    public const string Ok = "Ok";

    /// <summary>The blob is missing or has another hash: an alert P1 (RNF-026).</summary>
    public const string Mismatch = "Mismatch";

    public static readonly IReadOnlyList<string> All = [Pending, Ok, Mismatch];
}
