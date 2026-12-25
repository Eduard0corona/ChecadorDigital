using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Idempotency;

/// <summary>What <see cref="IUploadIdempotencyKeys.ReserveAsync"/> found for the <c>Idempotency-Key</c> of an upload (07 §1.4, <c>POST /imports</c>).</summary>
public enum UploadKeyState
{
    /// <summary>Free (new, expired, or in progress with its lease ended): reserved now for this request, without a hash, with a lease.</summary>
    Reserved,

    /// <summary>In progress with its lease in force: 409 with <c>Retry-After</c>, without reading the body.</summary>
    InProgress,

    /// <summary>Confirmed: the file is read to compute its hash, and the request is a replay when the hash matches (<see cref="UploadKey.Matches"/>).</summary>
    Confirmed,

    /// <summary>A live key of another person of the tenant: 422 <c>IdempotencyKeyReused</c>, never a replay of a response generated for someone else.</summary>
    OtherPerson,
}

/// <summary>The outcome of <see cref="IUploadIdempotencyKeys.ReserveAsync"/>.</summary>
/// <param name="State">What was found.</param>
/// <param name="StartedAtUtc">For <see cref="UploadKeyState.Reserved"/>, the identity of the reservation of this request (its <c>CreatedAtUtc</c>).</param>
/// <param name="RequestHash">For <see cref="UploadKeyState.Confirmed"/>, the hash of the request that confirmed it.</param>
/// <param name="Response">For <see cref="UploadKeyState.Confirmed"/>, its stored response.</param>
public sealed record UploadKey(UploadKeyState State, DateTime StartedAtUtc = default, byte[]? RequestHash = null, StoredResponse? Response = null)
{
    /// <summary>Whether a request with <paramref name="requestHash"/> is the one that confirmed the key (then its response is repeated).</summary>
    public bool Matches(byte[] requestHash) =>
        State == UploadKeyState.Confirmed && RequestHash is { } stored && stored.AsSpan().SequenceEqual(requestHash);
}

/// <summary>
/// The <c>Idempotency-Key</c> of <c>POST /imports</c> (07 §1.4, 06 ENT-IdempotencyRecord; D57, BLK-F1-009 part 9f-2a). The body is multipart and never
/// copied to memory, so the hash of the request is not that of its body: it is the SHA-256 of the JCS of the operation, the person, the kind and the hash
/// of the file (<see cref="ImportRequestHash"/>), known only once the file was read. Hence the key is reserved without a hash and with a lease that the
/// upload renews while it reads, and its hash and response are written in the transaction that creates the import, as a compare-and-set on the
/// reservation this request took: a retry that took the key over (its lease ended) is never touched.
/// </summary>
public interface IUploadIdempotencyKeys
{
    /// <summary>
    /// Looks the key up and, when it is free, reserves it for <paramref name="subject"/> until <paramref name="leaseUntilUtc"/>. Saves on its own, outside
    /// any transaction: a concurrent request with the same key finds the reservation (or collides on the key) and gets 409.
    /// </summary>
    Task<UploadKey> ReserveAsync(Guid key, Guid subject, DateTime nowUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Renews the lease of the reservation of this request (<paramref name="startedAtUtc"/>), in the transaction in progress; false when it is no longer
    /// its own or its lease already ended (the upload aborts).
    /// </summary>
    Task<bool> RenewAsync(Guid key, DateTime startedAtUtc, DateTime nowUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Confirms the reservation of this request with the hash of the request and its response, in the transaction that creates the import; false when it
    /// is no longer its own, or its lease ended, and then that transaction rolls back.
    /// </summary>
    Task<bool> ConfirmAsync(Guid key, DateTime startedAtUtc, DateTime nowUtc, byte[] requestHash, StoredResponse response, CancellationToken cancellationToken);

    /// <summary>Frees the key of an upload aborted without effects, only while it is the reservation of this request; saves on its own.</summary>
    Task ReleaseAsync(Guid key, DateTime startedAtUtc, CancellationToken cancellationToken);
}

/// <summary>
/// The hash of a request of <c>POST /imports</c> (07 §1.4): the SHA-256 of the JCS (RFC 8785) of
/// <c>{"operation": "Imports_Create", "userId": …, "kind": …, "fileSha256": …}</c>, the operation, the person and every parameter that changes the result.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c>: <c>userId</c> is the UUID in lower case with hyphens and <c>fileSha256</c> the 64 hexadecimal digits in lower case; 07 does not fix
/// their text. Both only compare two requests of the same deployment, so another text later would only fail to replay a key of the day of the change.
/// </remarks>
public static class ImportRequestHash
{
    /// <summary>The operation of the hash (the <c>operationId</c> of <c>POST /imports</c>).</summary>
    public const string Operation = "Imports_Create";

    /// <summary>The hash of a request of <paramref name="userId"/> that uploads a file of <paramref name="kind"/> whose SHA-256 is <paramref name="fileSha256"/>.</summary>
    public static byte[] Compute(Guid userId, string kind, ReadOnlySpan<byte> fileSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        if (fileSha256.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("The hash of a file is a SHA-256.", nameof(fileSha256));
        }

        var canonical = Jcs.Canonicalize(new JsonObject
        {
            ["operation"] = Operation,
            ["userId"] = userId.ToString("D"),
            ["kind"] = kind,
            ["fileSha256"] = Convert.ToHexStringLower(fileSha256),
        });
        return SHA256.HashData(canonical);
    }
}

/// <summary><see cref="IUploadIdempotencyKeys"/> over <c>api.IdempotencyRecord</c>, with the row-level security of the tenant of the scope.</summary>
internal sealed class SqlUploadIdempotencyKeys(ApiDbContext context) : IUploadIdempotencyKeys
{
    // SQL Server error of a duplicate key (the primary key of the record).
    private const int DuplicateKey = 2627;

    public async Task<UploadKey> ReserveAsync(Guid key, Guid subject, DateTime nowUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken)
    {
        var existing = await context.IdempotencyRecords.AsNoTracking()
            .SingleOrDefaultAsync(record => record.IdempotencyKey == key, cancellationToken).ConfigureAwait(false);
        if (existing is not null && existing.ExpiresAtUtc > nowUtc && existing.UserId != subject)
        {
            return new UploadKey(UploadKeyState.OtherPerson);
        }

        if (existing is not null && !SqlIdempotencyStore.Replaceable(existing, nowUtc))
        {
            return Found(existing);
        }

        if (existing is not null)
        {
            // Only the row that was read: when a concurrent request replaced it first, this deletes nothing and the insert below collides with its row.
            await context.IdempotencyRecords
                .Where(record => record.IdempotencyKey == key && record.CreatedAtUtc == existing.CreatedAtUtc && record.Status == existing.Status)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var reservation = new IdempotencyRecord
        {
            IdempotencyKey = key,
            UserId = subject,
            RequestHash = null,
            Status = IdempotencyRecord.InProgress,
            CreatedAtUtc = nowUtc,
            LeaseUntilUtc = leaseUntilUtc,
            ExpiresAtUtc = nowUtc + SqlIdempotencyStore.Lifetime,
        };
        context.IdempotencyRecords.Add(reservation);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new UploadKey(UploadKeyState.Reserved, nowUtc);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateKey })
        {
            // Another request reserved the same key between the lookup and the insert: it is in progress (or already confirmed).
            var winner = await context.IdempotencyRecords.AsNoTracking().SingleAsync(r => r.IdempotencyKey == key, cancellationToken).ConfigureAwait(false);
            return winner.UserId == subject ? Found(winner) : new UploadKey(UploadKeyState.OtherPerson);
        }
        finally
        {
            context.Entry(reservation).State = EntityState.Detached;
        }
    }

    public async Task<bool> RenewAsync(Guid key, DateTime startedAtUtc, DateTime nowUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken) =>
        await Own(key, startedAtUtc, nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(record => record.LeaseUntilUtc, leaseUntilUtc), cancellationToken)
            .ConfigureAwait(false) == 1;

    public async Task<bool> ConfirmAsync(
        Guid key, DateTime startedAtUtc, DateTime nowUtc, byte[] requestHash, StoredResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requestHash);
        ArgumentNullException.ThrowIfNull(response);
        var body = SqlIdempotencyStore.Compress(response.Body);
        var headers = JsonSerializer.Serialize(response.Headers);
        var status = (short)response.Status;
        return await Own(key, startedAtUtc, nowUtc)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(record => record.RequestHash, requestHash)
                    .SetProperty(record => record.Status, status)
                    .SetProperty(record => record.ResponseBody, body)
                    .SetProperty(record => record.ResponseHeadersJson, headers)
                    .SetProperty(record => record.LeaseUntilUtc, (DateTime?)null),
                cancellationToken)
            .ConfigureAwait(false) == 1;
    }

    public Task ReleaseAsync(Guid key, DateTime startedAtUtc, CancellationToken cancellationToken) =>
        context.IdempotencyRecords
            .Where(record => record.IdempotencyKey == key
                && record.CreatedAtUtc == startedAtUtc
                && record.Status == IdempotencyRecord.InProgress
                && record.RequestHash == null)
            .ExecuteDeleteAsync(cancellationToken);

    // The reservation this request took (its CreatedAtUtc), still in progress, without a hash and with its lease in force.
    private IQueryable<IdempotencyRecord> Own(Guid key, DateTime startedAtUtc, DateTime nowUtc) =>
        context.IdempotencyRecords.Where(record => record.IdempotencyKey == key
            && record.CreatedAtUtc == startedAtUtc
            && record.Status == IdempotencyRecord.InProgress
            && record.RequestHash == null
            && record.LeaseUntilUtc > nowUtc);

    private static UploadKey Found(IdempotencyRecord record)
    {
        // In progress, or committed by a command whose response was lost: either way the key is not free, and running again could repeat the effect.
        if (record.Status is IdempotencyRecord.InProgress or IdempotencyRecord.Committed || record.RequestHash is null)
        {
            return new UploadKey(UploadKeyState.InProgress);
        }

        var headers = record.ResponseHeadersJson is { Length: > 0 } json
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []
            : [];
        return new UploadKey(UploadKeyState.Confirmed, RequestHash: record.RequestHash, Response: new StoredResponse(record.Status, headers, SqlIdempotencyStore.Decompress(record.ResponseBody)));
    }
}
