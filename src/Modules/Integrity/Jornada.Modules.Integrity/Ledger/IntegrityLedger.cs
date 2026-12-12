using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using LedgerEntryTypes = Jornada.Modules.Integrity.Contracts.Ledger.LedgerEntryTypes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>
/// Chains the facts of each worker (05 §5.5) with the one implementation of <c>jornada-ledger/v1</c> (<see cref="LedgerEntryV1"/>, <see cref="LedgerV1"/>),
/// inside the transaction of the command that records them (05 §3.5): it locks the head of the chain, computes the entry in the application and writes it
/// with the head. One read with a lock and two writes per fact; the lock is per worker, so two workers never wait for each other.
/// </summary>
internal sealed class IntegrityLedger(IntegrityDbContext context, ITenantContext tenantContext, IClock clock) : IIntegrityLedger
{
    // SQL Server errors of a duplicate key. 2601 is of a unique index, and the one of these tables is UQ_LedgerEntry_TenantId_EntryType_SourceId (one fact,
    // one entry). 2627 is of a primary key or a unique constraint, and these tables have only PK_LedgerEntry and PK_ChainHead: a seq or a head that already
    // exists, which the lock of the head rules out unless the head was moved outside the application.
    private const int DuplicateIndexKey = 2601;
    private const int DuplicateConstraintKey = 2627;

    public async Task<IReadOnlyDictionary<long, string>> GetFingerprintsAsync(
        EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seqs);
        if (seqs.Count > IIntegrityLedger.MaxFingerprints)
        {
            throw new ArgumentException($"At most {IIntegrityLedger.MaxFingerprints} seqs are read at once.", nameof(seqs));
        }

        if (seqs.Count == 0)
        {
            return new Dictionary<long, string>();
        }

        long[] wanted = [.. seqs.Distinct()];
        var entries = await context.LedgerEntries.AsNoTracking()
            .Where(entry => entry.EmployeeId == employee && wanted.Contains(entry.Seq))
            .Select(static entry => new { entry.Seq, entry.EntryHash })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entries.ToDictionary(static entry => entry.Seq, static entry => LedgerV1.Fingerprint(entry.EntryHash));
    }

    public async Task<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>> GetEntryHashesAsync(
        EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seqs);

        // A seq repeated counts once (the contract): the limit is on the distinct seqs, which is what the read asks SQL for.
        long[] wanted = [.. seqs.Distinct()];
        if (wanted.Length > IIntegrityLedger.MaxEntryHashes)
        {
            throw new ArgumentException($"At most {IIntegrityLedger.MaxEntryHashes} entry hashes are read at once.", nameof(seqs));
        }

        if (wanted.Length == 0)
        {
            return new Dictionary<long, ReadOnlyMemory<byte>>();
        }

        // The hash as the entry stores it: the read of the ledger of the package compares it with its bytes (SEC-006), not this one.
        var entries = await context.LedgerEntries.AsNoTracking()
            .Where(entry => entry.EmployeeId == employee && wanted.Contains(entry.Seq))
            .Select(static entry => new { entry.Seq, entry.EntryHash })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entries.ToDictionary(static entry => entry.Seq, static entry => (ReadOnlyMemory<byte>)entry.EntryHash);
    }

    public async Task<ChainedFact?> GetFactAsync(EmployeeId employee, long seq, CancellationToken cancellationToken)
    {
        var entry = await context.LedgerEntries.AsNoTracking()
            .Where(entry => entry.EmployeeId == employee && entry.Seq == seq)
            .Select(static entry => new { entry.CanonicalBytes, entry.EntryHash })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (entry is null)
        {
            return null;
        }

        var parsed = LedgerEntryV1.Parse(entry.CanonicalBytes);
        var body = JsonNode.Parse(entry.CanonicalBytes)!["body"] as JsonObject
            ?? throw new InvalidOperationException("An entry of jornada-ledger/v1 has an object as its body.");
        return new ChainedFact(parsed.Type, parsed.Source, parsed.Employer, body.DeepClone().AsObject(), LedgerV1.Fingerprint(entry.EntryHash));
    }

    public async Task<IReadOnlyDictionary<EmployeeId, ChainCut>> GetChainHeadsAsync(
        IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employees);
        if (employees.Count > IIntegrityLedger.MaxChainHeads)
        {
            throw new ArgumentException($"At most {IIntegrityLedger.MaxChainHeads} chain heads are read at once.", nameof(employees));
        }

        if (employees.Count == 0)
        {
            return new Dictionary<EmployeeId, ChainCut>();
        }

        EmployeeId[] wanted = [.. employees.Distinct()];
        var heads = await context.ChainHeads.AsNoTracking()
            .Where(head => wanted.Contains(head.EmployeeId))
            .Select(static head => new { head.EmployeeId, head.LastSeq, head.LastEntryHash })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return heads.ToDictionary(static head => head.EmployeeId, static head => new ChainCut(head.LastSeq, head.LastEntryHash));
    }

    public async Task<LedgerReceipt> AppendAsync(LedgerFact fact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentNullException.ThrowIfNull(fact.Body);
        ArgumentNullException.ThrowIfNull(fact.Type);
        if (!LedgerEntryTypes.V1.Contains(fact.Type, StringComparer.Ordinal))
        {
            throw new ArgumentException($"'{fact.Type}' is not a type of entry of jornada-ledger/v1.", nameof(fact));
        }

        if (fact.Employee.Value == Guid.Empty || fact.EmployerId == Guid.Empty || fact.SourceId == Guid.Empty)
        {
            throw new ArgumentException("A fact names its worker, its employer and its source.", nameof(fact));
        }

        var tenant = tenantContext.TenantId
            ?? throw new InvalidOperationException("Chaining a fact needs a tenant scope and there is none (05 §4.3).");
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "A fact is chained inside the transaction of the command that records it (05 §3.5): call the ledger from a command handler.");
        }

        // The body first: a body the canonical form refuses fails before anything is locked.
        var body = Jcs.Canonicalize(fact.Body);

        // 05 §5.5 (1): the head of the worker, locked until the transaction ends. HOLDLOCK also locks the key while it does not exist, so two first facts of
        // one worker never create two heads.
        var head = await context.ChainHeads
            .FromSql($"""
                SELECT TenantId, EmployeeId, LastSeq, LastEntryHash, GenesisHash, UpdatedAtUtc
                FROM integ.ChainHead WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
                WHERE TenantId = {tenant.Value} AND EmployeeId = {fact.Employee.Value}
                """)
            .AsTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // The same fact again (a retry) gives back its entry, after the lock: a retry of a fact of this worker waits for the first to end.
        if (await FindAsync(fact, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            Detach(head);
            return Replay(existing, fact, body);
        }

        var now = LedgerV1.TruncateToMilliseconds(clock.GetCurrentInstant().ToDateTimeOffset());
        if (head is null)
        {
            var genesis = LedgerV1.Genesis(tenant.Value, fact.Employee.Value);
            head = new ChainHead { EmployeeId = fact.Employee, LastSeq = 0, LastEntryHash = genesis, GenesisHash = genesis, UpdatedAtUtc = now.UtcDateTime };
            context.ChainHeads.Add(head);
        }

        LedgerEntry? entry = null;
        try
        {
            // 05 §5.5 (2): the entry, computed here with the next seq.
            var seq = head.LastSeq + 1;
            var bytes = LedgerEntryV1.Canonicalize(tenant.Value, fact.EmployerId, fact.Employee.Value, seq, fact.Type, fact.SourceId, now, fact.Body);
            if (bytes.Length > IntegrityDbContext.MaxEntryBytes)
            {
                throw new ArgumentException($"The entry takes {bytes.Length} bytes and the chain keeps at most {IntegrityDbContext.MaxEntryBytes}.", nameof(fact));
            }

            var hash = LedgerV1.EntryHash(head.LastEntryHash, bytes);
            entry = new LedgerEntry
            {
                EmployeeId = fact.Employee,
                Seq = seq,
                EntryType = fact.Type,
                SourceId = fact.SourceId,
                EmployerId = fact.EmployerId,
                RecordedAtUtc = now.UtcDateTime,
                CanonicalBytes = bytes,
                PrevHash = head.LastEntryHash,
                EntryHash = hash,
            };
            context.LedgerEntries.Add(entry);
            head.LastSeq = seq;
            head.LastEntryHash = hash;
            head.UpdatedAtUtc = now.UtcDateTime;

            // 05 §5.5 (3): the entry and the head, in the transaction of the command, which commits them with the fact (4).
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new LedgerReceipt(seq, hash, LedgerV1.Fingerprint(hash), Instant.FromDateTimeOffset(now), AlreadyChained: false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateIndexKey })
        {
            // The same fact in the chain of another worker at the same time: the one of this worker waited for the lock and found the entry above.
            throw new InvalidOperationException(
                $"The fact {fact.Type} {fact.SourceId} was chained at the same time in the chain of another worker: one fact, one entry.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateConstraintKey })
        {
            // The seq the head gives is taken (or its head appeared under the lock): the head is behind its entries, an integrity incident (SEC-006).
            throw new ChainHeadMismatchException(
                "The head of a chain is behind its entries: the next seq is already taken. The chain was moved or rewritten outside the application (SEC-006).",
                exception);
        }
        finally
        {
            Detach(entry);
            Detach(head);
        }
    }

    private Task<LedgerEntry?> FindAsync(LedgerFact fact, CancellationToken cancellationToken) => context.LedgerEntries
        .AsNoTracking()
        .Where(entry => entry.EntryType == fact.Type && entry.SourceId == fact.SourceId)
        .SingleOrDefaultAsync(cancellationToken);

    /// <summary>The entry of a fact already chained, when it is the same fact: the same worker, employer and body (06 ENT-LedgerEntry).</summary>
    private static LedgerReceipt Replay(LedgerEntry existing, LedgerFact fact, byte[] body)
    {
        var stored = JsonNode.Parse(existing.CanonicalBytes)!["body"];
        if (existing.EmployeeId != fact.Employee || existing.EmployerId != fact.EmployerId || !Jcs.Canonicalize(stored).AsSpan().SequenceEqual(body))
        {
            throw new InvalidOperationException(
                $"The fact {fact.Type} {fact.SourceId} is already chained with another worker, employer or body: one fact, one entry, never two versions.");
        }

        var recordedAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind(existing.RecordedAtUtc, DateTimeKind.Utc));
        return new LedgerReceipt(existing.Seq, existing.EntryHash, LedgerV1.Fingerprint(existing.EntryHash), recordedAt, AlreadyChained: true);
    }

    // The context keeps nothing between facts: the next append reads the head again under its lock.
    private void Detach(object? entity)
    {
        if (entity is not null)
        {
            context.Entry(entity).State = EntityState.Detached;
        }
    }
}
