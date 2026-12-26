using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Idempotency;

/// <summary>
/// A row of <c>api.IdempotencyRecord</c> (06 §3.12, 07 §1.4): the outcome of a POST under an <c>Idempotency-Key</c>, kept 24 h. It belongs to a tenant (row-level
/// security): the same key in another tenant is another record.
/// </summary>
internal sealed class IdempotencyRecord : ITenantOwned
{
    /// <summary>The status of a request still in progress whose command has not committed: abandoned on a 5xx, taken over once its lease ends.</summary>
    public const short InProgress = 0;

    /// <summary>
    /// The status of a request whose command committed (in the transaction of the command) and whose response is not stored yet. It is never abandoned nor
    /// taken over: running the request again would repeat its effect.
    /// </summary>
    public const short Committed = 1;

    public TenantId TenantId { get; set; }

    public Guid IdempotencyKey { get; set; }

    public Guid? UserId { get; set; }

    /// <summary>
    /// SHA-256 of the canonical body of the request. Null only while a reservation of <c>POST /imports</c> reads its file, whose hash depends on the
    /// <c>fileSha256</c> it computes (07 §1.4, 06 ENT-IdempotencyRecord; CK: never null outside <see cref="InProgress"/>).
    /// </summary>
    public byte[]? RequestHash { get; set; }

    /// <summary>The HTTP status of the response, or <see cref="InProgress"/> or <see cref="Committed"/>.</summary>
    public short Status { get; set; }

    /// <summary>The body of the response, GZIP-compressed (the format of <c>COMPRESS</c>).</summary>
    public byte[]? ResponseBody { get; set; }

    /// <summary>The headers of the response that a replay repeats (<c>Content-Type</c>, <c>Location</c>), as JSON.</summary>
    public string? ResponseHeadersJson { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>
    /// The end of the lease of a key in progress (06 ENT-IdempotencyRecord): past it, the request is taken as dead and a retry takes the key over. Only
    /// <c>POST /imports</c> sets it, and renews it while it reads; on the other routes it is null and the lease is <c>CreatedAtUtc</c> plus
    /// <see cref="SqlIdempotencyStore.InProgressLease"/>.
    /// </summary>
    public DateTime? LeaseUntilUtc { get; set; }

    public DateTime ExpiresAtUtc { get; set; }
}
