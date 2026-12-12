using System.Runtime.CompilerServices;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Integrity.Evidence;

/// <summary>
/// The evidence of a package from the ledger, the index of the anchors and the WORM account (BLK-F1-030 part 30c). Every read is in the tenant of the scope
/// (row-level security and the filters of the context), is materialized before anything is given (nothing stays open on the connection of a
/// <c>SNAPSHOT</c> read between two items) and is batched: one plan per page of workers, one page of entries at a time, one read of the leaves per day for
/// every worker and one read of each <c>anchor.json</c>.
/// </summary>
/// <param name="context">The context of the module.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="store">The WORM account of the anchors; registered only where <c>Anchors:ContainerUri</c> is set (the hosts that anchor and export).</param>
internal sealed class IntegrityEvidence(IntegrityDbContext context, ITenantContext tenantContext, IAnchorBlobStore? store = null) : IIntegrityEvidence
{
    /// <summary>The entries of one page of <see cref="ReadLedgerAsync"/>: verified as a whole before they are given.</summary>
    internal const int LedgerPageSize = 1000;

    /// <summary>The UTC days of one read of the index (<see cref="ReadProofsAsync"/>, <see cref="GetAnchorsAsync"/>).</summary>
    private const int DaysPerQuery = 31;

    public async Task<IReadOnlyList<ChainEvidence>> GetChainsAsync(
        EvidenceDays days, IReadOnlyCollection<ChainEvidenceRequest> chains, CancellationToken cancellationToken)
    {
        EvidencePlanner.Validate(days, chains);
        _ = Tenant();
        if (chains.Count == 0)
        {
            return [];
        }

        var anchored = await AnchoredRangeAsync(cancellationToken).ConfigureAwait(false);
        return await EvidencePlanner.PlanAsync(days, chains, anchored, new LedgerChainDays(context), cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadLedgerAsync(ChainEvidence chain, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateSegments(chain);
        var tenant = Tenant();
        var employee = chain.Employee;
        foreach (var segment in chain.Segments)
        {
            // The hash the segment links to: the entry before it, which the proof of its base day proves, or the genesis.
            ReadOnlyMemory<byte> previous;
            if (segment.FromSeq == 1)
            {
                previous = LedgerV1.Genesis(tenant.Value, employee.Value);
            }
            else
            {
                var baseSeq = segment.FromSeq - 1;
                var before = await context.LedgerEntries.AsNoTracking()
                    .Where(entry => entry.EmployeeId == employee && entry.Seq == baseSeq)
                    .Select(static entry => entry.EntryHash)
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                previous = before ?? throw Missing(employee, baseSeq);
            }

            for (var from = segment.FromSeq; from <= segment.ToSeq; from += LedgerPageSize)
            {
                var first = from;
                var last = Math.Min(segment.ToSeq, from + LedgerPageSize - 1);
                var page = await context.LedgerEntries.AsNoTracking()
                    .Where(entry => entry.EmployeeId == employee && entry.Seq >= first && entry.Seq <= last)
                    .OrderBy(static entry => entry.Seq)
                    .Select(static entry => new { entry.Seq, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                var verification = ChainVerifier.Verify(
                    tenant.Value,
                    employee.Value,
                    page.Select(static entry => new StoredLedgerEntry(entry.Seq, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash)),
                    first,
                    previous);
                if (!verification.IsValid || verification.Count != last - first + 1)
                {
                    var broken = verification.BrokenAtSeq ?? first + verification.Count;
                    throw new EvidenceIntegrityException(
                        $"The entry {broken} of a chain is missing or does not verify ({verification.Break?.ToString() ?? "Missing"}).", null, employee, broken);
                }

                previous = verification.LastEntryHash;
                foreach (var entry in page)
                {
                    yield return entry.CanonicalBytes;
                }
            }

            // The segment that ends at the cut ends at the head the manifest declares (cutoff.chains[].entryHash).
            if (segment.ToSeq == chain.Cut.LastSeq && !previous.Span.SequenceEqual(chain.Cut.LastEntryHash.Span))
            {
                throw new EvidenceIntegrityException(
                    $"The entry {segment.ToSeq} of a chain is not the one of its cut.", null, employee, segment.ToSeq);
            }
        }
    }

    public async IAsyncEnumerable<EvidenceProof> ReadProofsAsync(
        IReadOnlyCollection<ChainEvidence> chains, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        RequireDistinct(chains);
        _ = Tenant();
        var byDay = new SortedDictionary<DateOnly, List<(EmployeeId Employee, long Seq)>>();
        foreach (var chain in chains)
        {
            foreach (var proven in chain.ProvenDays)
            {
                var day = proven.Date.ToDateOnly();
                if (!byDay.TryGetValue(day, out var leaves))
                {
                    byDay[day] = leaves = [];
                }

                leaves.Add((chain.Employee, proven.LeafSeq));
            }
        }

        var byId = Comparer<Guid>.Create(AnchorV1.CompareIds);
        foreach (var page in byDay.Keys.Chunk(DaysPerQuery))
        {
            var anchors = await context.DailyAnchors.AsNoTracking()
                .Where(row => page.Contains(row.AnchorDate))
                .ToDictionaryAsync(static row => row.AnchorDate, cancellationToken)
                .ConfigureAwait(false);
            var roots = (await context.DailyMerkleRoots.AsNoTracking()
                    .Where(row => page.Contains(row.AnchorDate))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .ToLookup(static row => row.AnchorDate);
            foreach (var day in page)
            {
                var date = LocalDate.FromDateOnly(day);
                if (!anchors.TryGetValue(day, out var row) || AnchoredDay.Create(row, roots[day]) is not { } anchored)
                {
                    throw new EvidenceIntegrityException(
                        $"The day {AnchorDocumentV1.FormatDate(day)} is not anchored, or its index no longer gives its tenantRoot.", date);
                }

                // The leaves of the day, of every employer, with the query of the anchor: the leaf of a worker is its last entry of the day, under the
                // employer of that entry (a worker who changed employer that day has a leaf under each one; ADR-IMP-010 point 3).
                var employers = await DailyLeaves.ReadAsync(context, day, cancellationToken).ConfigureAwait(false);
                var leafOf = new Dictionary<Guid, (Guid Employer, long Seq)>();
                foreach (var (employer, leaves) in employers)
                {
                    foreach (var leaf in leaves)
                    {
                        if (!leafOf.TryGetValue(leaf.Employee, out var current) || leaf.Seq > current.Seq)
                        {
                            leafOf[leaf.Employee] = (employer, leaf.Seq);
                        }
                    }
                }

                var trees = new Dictionary<Guid, AnchoredDay.AnchoredEmployer>();
                foreach (var (employee, seq) in byDay[day].OrderBy(static wanted => wanted.Employee.Value, byId))
                {
                    if (!leafOf.TryGetValue(employee.Value, out var leaf) || leaf.Seq != seq)
                    {
                        throw new EvidenceIntegrityException(
                            $"The leaf of a worker on {AnchorDocumentV1.FormatDate(day)} is not the entry {seq} of its plan.", date, employee, seq);
                    }

                    if (!trees.TryGetValue(leaf.Employer, out var tree))
                    {
                        tree = anchored.Employer(leaf.Employer, employers.First(pair => pair.Employer == leaf.Employer).Leaves)
                            ?? throw new EvidenceIntegrityException(
                                $"The ledger of {AnchorDocumentV1.FormatDate(day)} no longer gives the anchored root of an employer.", date);
                        trees[leaf.Employer] = tree;
                    }

                    var proof = tree.Prove(employee.Value, seq)
                        ?? throw new EvidenceIntegrityException(
                            $"The leaf of a worker on {AnchorDocumentV1.FormatDate(day)} has no proof.", date, employee, seq);
                    yield return new EvidenceProof(date, employee, proof.Canonicalize());
                }
            }
        }
    }

    public async Task<EvidenceAnchors?> GetAnchorsAsync(EvidenceDays days, IReadOnlyCollection<ChainEvidence> chains, CancellationToken cancellationToken)
    {
        EvidencePlanner.ValidateDays(days);
        ArgumentNullException.ThrowIfNull(chains);
        var tenant = Tenant();

        // The days of the package: the period with its margin, the days with entries in a segment and the base days.
        var first = days.From;
        var last = days.To;
        foreach (var chain in chains)
        {
            ArgumentNullException.ThrowIfNull(chain, nameof(chains));
            foreach (var date in chain.ProvenDays.Select(static proven => proven.Date).Concat(chain.UnprovenDays))
            {
                first = LocalDate.Min(first, date);
                last = LocalDate.Max(last, date);
            }
        }

        var anchored = await AnchoredRangeAsync(cancellationToken).ConfigureAwait(false);
        if (anchored is null)
        {
            return null;
        }

        var from = first.ToDateOnly() < anchored.First ? anchored.First : first.ToDateOnly();
        var to = last.ToDateOnly() > anchored.Last ? anchored.Last : last.ToDateOnly();
        if (from > to)
        {
            return null;
        }

        if (store is null)
        {
            throw new InvalidOperationException("The anchors of a package are read from the WORM account, and this host has none (Anchors:ContainerUri).");
        }

        // The link of the first day: the genesis of the tenant, or the day before it, which the index has (the range of the index has no holes).
        ReadOnlyMemory<byte> previous;
        if (from == anchored.First)
        {
            previous = AnchorV1.Genesis(tenant.Value);
        }
        else
        {
            var before = from.AddDays(-1);
            previous = await context.DailyAnchors.AsNoTracking()
                .Where(row => row.AnchorDate == before)
                .Select(static row => row.AnchorSha256)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        List<EvidenceAnchor> anchors = [];
        for (var pageFrom = from; pageFrom <= to; pageFrom = pageFrom.AddDays(DaysPerQuery))
        {
            var start = pageFrom;
            var end = pageFrom.AddDays(DaysPerQuery - 1) < to ? pageFrom.AddDays(DaysPerQuery - 1) : to;
            var rows = await context.DailyAnchors.AsNoTracking()
                .Where(row => row.AnchorDate >= start && row.AnchorDate <= end)
                .OrderBy(static row => row.AnchorDate)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var roots = (await context.DailyMerkleRoots.AsNoTracking()
                    .Where(row => row.AnchorDate >= start && row.AnchorDate <= end)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .ToLookup(static row => row.AnchorDate);
            var expected = start;
            foreach (var row in rows)
            {
                var date = LocalDate.FromDateOnly(row.AnchorDate);
                if (row.AnchorDate != expected)
                {
                    throw new EvidenceIntegrityException($"The index of the anchors skips the day {AnchorDocumentV1.FormatDate(expected)}.", LocalDate.FromDateOnly(expected));
                }

                // The checks of VerifyIntegrityJob: the SHA-256 of the blob is the AnchorSha256 of the row, it is the canonical document of this tenant and
                // day chained to the day before, and it says what the row and its roots say; so the proofs built from the index verify against it.
                var blob = await store.ReadAsync(store.AnchorPath(row.AnchorDate), cancellationToken).ConfigureAwait(false);
                if (blob is null || VerifyIntegrityJob.Indexed(tenant.Value, row, [.. roots[row.AnchorDate]], previous, blob.Content) is null)
                {
                    throw new EvidenceIntegrityException(
                        $"The anchor.json of {AnchorDocumentV1.FormatDate(row.AnchorDate)} in the WORM account is missing or is not the one its index says.", date);
                }

                anchors.Add(new EvidenceAnchor(date, blob.Content));
                previous = row.AnchorSha256;
                expected = expected.AddDays(1);
            }

            if (expected != end.AddDays(1))
            {
                throw new EvidenceIntegrityException($"The index of the anchors skips the day {AnchorDocumentV1.FormatDate(expected)}.", LocalDate.FromDateOnly(expected));
            }
        }

        return new EvidenceAnchors(LocalDate.FromDateOnly(from), LocalDate.FromDateOnly(to), anchors);
    }

    /// <summary>
    /// The anchored days of the tenant: <c>AnchorDailyRootsJob</c> anchors them one after the other from the first, so the index has every day from its
    /// first row to its last; one that it skips is a finding, and the package would not chain its anchors.
    /// </summary>
    private async Task<AnchoredRange?> AnchoredRangeAsync(CancellationToken cancellationToken)
    {
        var first = await context.DailyAnchors.AsNoTracking().MinAsync(static row => (DateOnly?)row.AnchorDate, cancellationToken).ConfigureAwait(false);
        if (first is not { } firstDay)
        {
            return null;
        }

        var last = (await context.DailyAnchors.AsNoTracking().MaxAsync(static row => (DateOnly?)row.AnchorDate, cancellationToken).ConfigureAwait(false))!.Value;
        var count = await context.DailyAnchors.AsNoTracking().CountAsync(cancellationToken).ConfigureAwait(false);
        if (count != last.DayNumber - firstDay.DayNumber + 1)
        {
            throw new EvidenceIntegrityException(
                $"The index of the anchors skips days between {AnchorDocumentV1.FormatDate(firstDay)} and {AnchorDocumentV1.FormatDate(last)}.");
        }

        return new AnchoredRange(firstDay, last);
    }

    private TenantId Tenant() =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The evidence of a package needs a tenant scope and there is none (05 §4.3).");

    private static EvidenceIntegrityException Missing(EmployeeId employee, long seq) =>
        new($"The entry {seq} of a chain is missing although its cut is after it (SEC-006).", null, employee, seq);

    // A chain as GetChainsAsync gives it: segments by fromSeq, apart, up to the cut, with a base day unless they start at the genesis.
    private static void ValidateSegments(ChainEvidence chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(chain.Cut, nameof(chain));
        ArgumentNullException.ThrowIfNull(chain.Segments, nameof(chain));
        if (chain.Cut.LastEntryHash.Length != LedgerV1.HashLength)
        {
            throw new ArgumentException("The cut of a chain has the hash of 32 bytes of its last entry.", nameof(chain));
        }

        long after = 0;
        foreach (var segment in chain.Segments)
        {
            ArgumentNullException.ThrowIfNull(segment, nameof(chain));
            if (segment.FromSeq <= after || segment.ToSeq < segment.FromSeq || segment.ToSeq > chain.Cut.LastSeq
                || (segment.FromSeq == 1) != (segment.BaseDate is null))
            {
                throw new ArgumentException(
                    "The segments of a chain are by fromSeq, apart and up to its cut, with a base day unless they start at the genesis.", nameof(chain));
            }

            after = segment.ToSeq;
        }
    }

    private static void RequireDistinct(IReadOnlyCollection<ChainEvidence> chains)
    {
        ArgumentNullException.ThrowIfNull(chains);
        var employees = new HashSet<EmployeeId>();
        foreach (var chain in chains)
        {
            ArgumentNullException.ThrowIfNull(chain, nameof(chains));
            ArgumentNullException.ThrowIfNull(chain.ProvenDays, nameof(chains));
            if (!employees.Add(chain.Employee))
            {
                throw new ArgumentException("Each worker is given once.", nameof(chains));
            }
        }
    }
}
