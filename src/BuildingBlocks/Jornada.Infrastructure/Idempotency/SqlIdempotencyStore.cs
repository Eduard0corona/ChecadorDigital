using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Idempotency;

/// <summary>
/// The store of the API (07 §1.4) over <c>api.IdempotencyRecord</c>. Each call saves on its own, outside the transaction of the command: the in-progress row is
/// committed before the request runs, so a concurrent request with the same key finds it (or collides on the key) and gets 409 instead of running twice.
/// </summary>
/// <remarks>
/// The commands of the request mark the row <see cref="IdempotencyRecord.Committed"/> in their own transaction (<see cref="IdempotencyCommitParticipant"/>). So
/// a request that fails after its command committed keeps its key (a retry gets 409, never a second effect), and a row still
/// <see cref="IdempotencyRecord.InProgress"/> after <see cref="InProgressLease"/> belongs to a request that died before committing (a crash of the process),
/// which a retry takes over instead of waiting 24 h.
/// </remarks>
internal sealed class SqlIdempotencyStore(ApiDbContext context, IdempotencyClaim claim, TimeProvider timeProvider) : IIdempotencyStore
{
    /// <summary>How long a key is kept (07 §1.4: 24 h).</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// How long a request may stay in progress without committing before a retry takes its key over. SUPUESTO: well above the longest request of the API
    /// (the long work is asynchronous, 202 + job).
    /// </summary>
    internal static readonly TimeSpan InProgressLease = TimeSpan.FromMinutes(5);

    // SQL Server error of a duplicate key (the primary key of the record).
    private const int DuplicateKey = 2627;

    public async Task<IdempotencyBegin> BeginAsync(Guid key, byte[] requestHash, Guid? subject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requestHash);
        // Whole milliseconds, as datetime2(3) stores them: CreatedAtUtc is the identity of the record of this request.
        var ticks = timeProvider.GetUtcNow().UtcTicks;
        var now = new DateTime(ticks - (ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var existing = await context.IdempotencyRecords.AsNoTracking()
            .SingleOrDefaultAsync(record => record.IdempotencyKey == key, cancellationToken).ConfigureAwait(false);
        // A live key of another subject of the tenant is never theirs: no replay of a response generated for someone else, and no takeover either.
        if (existing is not null && existing.ExpiresAtUtc > now && existing.UserId != subject)
        {
            return new IdempotencyBegin(IdempotencyOutcome.Mismatch);
        }

        if (existing is not null && !Replaceable(existing, now))
        {
            return Found(existing, requestHash, subject);
        }

        if (existing is not null)
        {
            // Only the row that was read: when a concurrent request replaced it first, this deletes nothing and the insert below collides with its row.
            await context.IdempotencyRecords
                .Where(record => record.IdempotencyKey == key && record.CreatedAtUtc == existing.CreatedAtUtc && record.Status == existing.Status)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var record = new IdempotencyRecord
        {
            IdempotencyKey = key,
            UserId = subject,
            RequestHash = requestHash,
            Status = IdempotencyRecord.InProgress,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + Lifetime,
        };
        context.IdempotencyRecords.Add(record);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            context.Entry(record).State = EntityState.Detached;
            claim.Key = key;
            claim.StartedAtUtc = now;
            return new IdempotencyBegin(IdempotencyOutcome.Started, StartedAtUtc: now);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateKey })
        {
            // Another request inserted the same key between the lookup and the insert.
            context.Entry(record).State = EntityState.Detached;
            var winner = await context.IdempotencyRecords.AsNoTracking().SingleAsync(r => r.IdempotencyKey == key, cancellationToken).ConfigureAwait(false);
            return Found(winner, requestHash, subject);
        }
    }

    public async Task CompleteAsync(Guid key, DateTime startedAtUtc, StoredResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        claim.Key = null;

        // Only its own record: a request that outlived its lease lost the key to a retry, whose response must not be overwritten.
        var record = await context.IdempotencyRecords
            .SingleOrDefaultAsync(r => r.IdempotencyKey == key && r.CreatedAtUtc == startedAtUtc, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return;
        }

        // An error response with no committed command had no effect (a rate limit, a permission, a validation): it is forgotten, as after a 5xx, so the
        // retry runs again instead of repeating a refusal that may no longer hold. After a commit every response is the outcome of the operation and stays.
        if (record.Status == IdempotencyRecord.InProgress && response.Status >= 400)
        {
            context.IdempotencyRecords.Remove(record);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        record.Status = (short)response.Status;
        record.ResponseBody = Compress(response.Body);
        record.ResponseHeadersJson = JsonSerializer.Serialize(response.Headers);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        context.Entry(record).State = EntityState.Detached;
    }

    public async Task AbandonAsync(Guid key, DateTime startedAtUtc, CancellationToken cancellationToken)
    {
        // Only a request whose command never committed: after a commit, running it again would repeat the effect, so the key stays (409 until it expires).
        // And only its own record: after its lease a retry may own the key.
        claim.Key = null;
        await context.IdempotencyRecords
            .Where(record => record.IdempotencyKey == key && record.CreatedAtUtc == startedAtUtc && record.Status == IdempotencyRecord.InProgress)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    // An expired key is free (07 §1.4); a key in progress whose lease ended belongs to a request that died before its command committed. The lease is
    // LeaseUntilUtc when the request set one (POST /imports, 06 ENT-IdempotencyRecord), and otherwise CreatedAtUtc plus InProgressLease.
    internal static bool Replaceable(IdempotencyRecord record, DateTime now) =>
        record.ExpiresAtUtc <= now || (record.Status == IdempotencyRecord.InProgress && LeaseEnd(record) <= now);

    /// <summary>The end of the lease of a key in progress.</summary>
    internal static DateTime LeaseEnd(IdempotencyRecord record) => record.LeaseUntilUtc ?? record.CreatedAtUtc + InProgressLease;

    private static IdempotencyBegin Found(IdempotencyRecord record, byte[] requestHash, Guid? subject)
    {
        // A reservation of POST /imports still reading its file has no hash yet: no other request is the same one.
        if (record.UserId != subject || record.RequestHash is not { } stored || !stored.AsSpan().SequenceEqual(requestHash))
        {
            return new IdempotencyBegin(IdempotencyOutcome.Mismatch);
        }

        if (record.Status == IdempotencyRecord.Committed)
        {
            return new IdempotencyBegin(IdempotencyOutcome.AppliedWithoutResponse);
        }

        if (record.Status == IdempotencyRecord.InProgress)
        {
            return new IdempotencyBegin(IdempotencyOutcome.InProgress);
        }

        var headers = record.ResponseHeadersJson is { Length: > 0 } json
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []
            : [];
        return new IdempotencyBegin(IdempotencyOutcome.Replay, new StoredResponse(record.Status, headers, Decompress(record.ResponseBody)));
    }

    internal static byte[] Compress(byte[] body)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(body);
        }

        return output.ToArray();
    }

    internal static byte[] Decompress(byte[]? body)
    {
        if (body is null || body.Length == 0)
        {
            return [];
        }

        using var input = new MemoryStream(body);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }
}
