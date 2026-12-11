using System.Globalization;
using System.Security.Cryptography;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Modules.Integrity.Contracts.IntegrationEvents;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// <c>VerifyIntegrityJob</c> (05 §5.7, §9.2: 01:00 UTC, queue <c>critical</c>, one per tenant; RNF-026, SEC-009; BLK-F1-015 parts 15e-1 and 15e-2): verifies
/// every anchored day of its tenant that is still <c>Pending</c>, in order, and leaves it <c>Ok</c> or <c>Mismatch</c>; then the weekly rotation. For each day
/// it checks three things:
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>The anchor, SQL vs WORM.</b> The blob <c>anchor.json</c> exists, has the <c>AnchorSha256</c> of its row, is a canonical document of the tenant and
/// the day that chains to the anchor of the day before (or the genesis) and whose <c>tenantRoot</c> holds, and says what <c>integ.DailyAnchor</c> and its
/// <c>integ.DailyMerkleRoot</c> rows say.</item>
/// <item><b>The ledger vs the anchor.</b> The leaves that <c>integ.LedgerEntry</c> gives for the day now are the ones anchored: an entry inserted, removed or
/// rewritten after the anchor changes the root of its employer (TST-042). The first leaf that differs comes from the leaves file in WORM; when that file
/// does not give the root of the document, the finding names no worker and the file is an <c>Anchor</c> finding too. For each employer whose leaves give the
/// root of the document, its leaves file in WORM, uncompressed, must also be the file of those leaves, with the <c>LeavesSha256</c> the index keeps; otherwise
/// the finding is <c>Anchor</c>.</item>
/// <item><b>The entries of the day.</b> The chain of every worker with entries that day is recomputed from the entry before its first one of the day, which
/// must be pinned by the leaf anchored in WORM for the worker on the day of that entry ("su enlace con las cabezas del anclaje previo"): the leaf is that
/// entry, or a later entry of the same day when the clocks of two hosts left the instants out of the order of <c>seq</c>, and the chain is then verified up to
/// it. The columns of each entry must say what its bytes say, since the leaves are read from the columns.</item>
/// </list>
/// <para>
/// Every finding is a <see cref="IntegrityMismatchDetectedV1"/> in the transaction that marks the day (at most <see cref="MaxEventsPerDay"/> per day) and a
/// log at <see cref="LogLevel.Critical"/> for the alert P1, without identifiers. A day already marked by another run is left alone, so a retry or two runs at
/// once publish nothing twice. <c>SUPUESTO:</c> a day marked <c>Mismatch</c> is never set back to <c>Ok</c> by a later run: the discrepancy waits for someone.
/// </para>
/// <para>
/// <b>The weekly rotation</b> (05 §5.7, "muestra rotatoria de 1/7 de los trabajadores con recálculo completo"): the run of a day takes the slot of its date
/// (<see cref="Slot"/>). The anchors <c>Ok</c> of the days of that slot go through checks 1 and 2 again, and the chain of every worker of that slot
/// (<see cref="Bucket"/>) is recomputed from its genesis to the head of <c>integ.ChainHead</c>, with its columns. So every anchor and every chain is verified
/// again once a week. A finding on a day <c>Ok</c> makes it <c>Mismatch</c> with its events, as above; on a day already <c>Mismatch</c> it adds nothing; on a
/// day not verified yet there is no row to mark, so it is only the alert (the daily part verifies that day once it is anchored).
/// <c>SUPUESTO:</c> the rotation has no cap per run: a slot is a seventh of the history of the tenant, and a cap would leave part of it unverified.
/// </para>
/// </remarks>
internal sealed partial class VerifyIntegrityJob(
    IntegrityDbContext context,
    IAnchorBlobStore store,
    IUnitOfWork unitOfWork,
    IOutbox outbox,
    IClock clock,
    ILogger<VerifyIntegrityJob> logger)
{
    /// <summary>The most events of one day; the log counts all of them.</summary>
    internal const int MaxEventsPerDay = 100;

    private readonly Dictionary<DateOnly, AnchorDocumentV1?> _documents = [];

    private readonly Dictionary<(DateOnly Day, Guid Employer), IReadOnlyList<AnchorLeafV1>?> _leaves = [];

    /// <summary>The most days it verifies in one run; the next run goes on. The tests lower it.</summary>
    internal int MaxDaysPerRun { get; init; } = 62;

    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>How many days it marked: the days <c>Pending</c> it verified, and the days <c>Ok</c> the rotation made <c>Mismatch</c>.</returns>
    /// <remarks>Retried by Hangfire: a retry starts again from the first day still <c>Pending</c>, and runs the rotation of the day again.</remarks>
    [AutomaticRetry(Attempts = 3)]
    public async Task<int> RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var pending = await context.DailyAnchors
            .AsNoTracking()
            .Where(static anchor => anchor.VerificationStatus == AnchorVerificationStatuses.Pending)
            .OrderBy(static anchor => anchor.AnchorDate)
            .Select(static anchor => anchor.AnchorDate)
            .Take(MaxDaysPerRun + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var marked = 0;
        var markedNow = new HashSet<DateOnly>();
        foreach (var day in pending.Take(MaxDaysPerRun))
        {
            var findings = await VerifyAsync(tenant, day, cancellationToken).ConfigureAwait(false);
            if (await MarkAsync(day, AnchorVerificationStatuses.Pending, findings, cancellationToken).ConfigureAwait(false))
            {
                marked++;
                markedNow.Add(day);
                var date = AnchorDocumentV1.FormatDate(day);
                foreach (var (kind, count) in findings.CountBy(static finding => finding.Kind).OrderBy(static pair => pair.Key))
                {
                    LogMismatch(logger, date, kind, count);
                }
            }
        }

        if (pending.Count > MaxDaysPerRun)
        {
            var next = AnchorDocumentV1.FormatDate(pending[^1]);
            LogBehind(logger, marked, next);
        }

        return marked + await RotateAsync(tenant, markedNow, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The document in WORM when the row of <c>integ.DailyAnchor</c> and its <c>integ.DailyMerkleRoot</c> rows index it exactly; null when the blob is missing,
    /// has another hash, is not a canonical document of the tenant and the day chained to <paramref name="previousAnchorSha256"/> with a <c>tenantRoot</c> that
    /// holds, or says anything other than the rows.
    /// </summary>
    /// <param name="tenant">The tenant of the run.</param>
    /// <param name="row">The row of the day.</param>
    /// <param name="roots">The roots of the day.</param>
    /// <param name="previousAnchorSha256">The <c>AnchorSha256</c> of the day before, the genesis for the first day of the tenant, or null when the index skips a day.</param>
    /// <param name="blob">The bytes of <c>anchor.json</c>, or null when there is no blob.</param>
    internal static AnchorDocumentV1? Indexed(
        Guid tenant, DailyAnchor row, IReadOnlyList<DailyMerkleRoot> roots, ReadOnlyMemory<byte>? previousAnchorSha256, ReadOnlyMemory<byte>? blob)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(roots);
        if (blob is not { } bytes || previousAnchorSha256 is not { } previous || !AnchorDocumentV1.Sha256(bytes.Span).AsSpan().SequenceEqual(row.AnchorSha256))
        {
            return null;
        }

        // The checks of jornada-verify, in its order: the bytes, the document, its tenant, its day, its link and its root.
        if (!AnchorVerifier.Verify(tenant, [new StoredAnchor(bytes)], row.AnchorDate, previous).IsValid)
        {
            return null;
        }

        var document = AnchorDocumentV1.Parse(bytes);
        if (!document.PrevAnchorSha256.Span.SequenceEqual(row.PrevAnchorSha256)
            || !document.TenantRoot.Span.SequenceEqual(row.TenantRoot)
            || document.Audit.Seq != row.AuditSeq
            || !document.Audit.EntryHash.Span.SequenceEqual(row.AuditEntryHash)
            || document.Employers.Sum(static employer => (long)employer.LeafCount) != row.LeafTotal
            || !string.Equals(document.Generator, row.Generator, StringComparison.Ordinal)
            || !string.Equals(document.GeneratedAt, FormatGeneratedAt(row.GeneratedAtUtc), StringComparison.Ordinal)
            || document.Employers.Count != roots.Count)
        {
            return null;
        }

        foreach (var employer in document.Employers)
        {
            var root = roots.FirstOrDefault(root => root.EmployerId == employer.Employer);
            if (root is null || root.LeafCount != employer.LeafCount || !employer.Root.Span.SequenceEqual(root.MerkleRoot))
            {
                return null;
            }
        }

        return document;
    }

    /// <summary>
    /// The first leaf that is not in both lists with the same <c>seq</c> and hash, both in the order of the leaves file: the one of the ledger when it has the
    /// worker, the anchored one when the ledger lost it; null when they are the same.
    /// </summary>
    /// <param name="anchored">The leaves of the leaves file in WORM.</param>
    /// <param name="ledger">The leaves the ledger gives now.</param>
    internal static AnchorLeafV1? FirstDifference(IReadOnlyList<AnchorLeafV1> anchored, IReadOnlyList<AnchorLeafV1> ledger)
    {
        ArgumentNullException.ThrowIfNull(anchored);
        ArgumentNullException.ThrowIfNull(ledger);
        int i = 0, j = 0;
        while (i < anchored.Count || j < ledger.Count)
        {
            if (i == anchored.Count)
            {
                return ledger[j];
            }

            if (j == ledger.Count)
            {
                return anchored[i];
            }

            var order = AnchorV1.CompareIds(anchored[i].Employee, ledger[j].Employee);
            if (order != 0)
            {
                return order < 0 ? anchored[i] : ledger[j];
            }

            if (anchored[i].Seq != ledger[j].Seq || !anchored[i].EntryHash.Span.SequenceEqual(ledger[j].EntryHash.Span))
            {
                return ledger[j];
            }

            i++;
            j++;
        }

        return null;
    }

    /// <summary>Whether the columns of an entry (employer, type, source, instant) say what its bytes say: the leaves of the anchor are read from the columns.</summary>
    /// <param name="entry">The entry.</param>
    internal static bool ColumnsMatch(LedgerRow entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        LedgerEntryV1 envelope;
        try
        {
            envelope = LedgerEntryV1.Parse(entry.CanonicalBytes);
        }
        catch (FormatException)
        {
            // LedgerFormatException or CanonicalJsonException: bytes that are not an entry of version 1.
            return false;
        }

        return envelope.Employer == entry.EmployerId
            && string.Equals(envelope.Type, entry.EntryType, StringComparison.Ordinal)
            && envelope.Source == entry.SourceId
            && string.Equals(envelope.RecordedAt, LedgerV1.FormatInstant(new DateTimeOffset(DateTime.SpecifyKind(entry.RecordedAtUtc, DateTimeKind.Utc))), StringComparison.Ordinal);
    }

    private static string FormatGeneratedAt(DateTime generatedAtUtc) =>
        DateTime.SpecifyKind(generatedAtUtc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static IntegrityMismatchDetectedV1 Finding(IntegrityMismatchKind kind, DateOnly day, Guid? employee = null, long? seq = null) =>
        new(kind, LocalDate.FromDateOnly(day), employee is { } id ? EmployeeId.From(id) : null, seq);

    private async Task<List<IntegrityMismatchDetectedV1>> VerifyAsync(TenantId tenant, DateOnly day, CancellationToken cancellationToken)
    {
        var findings = new List<IntegrityMismatchDetectedV1>();
        var document = await VerifyAnchorAsync(tenant, day, findings, cancellationToken).ConfigureAwait(false);
        if (document is not null)
        {
            await VerifyLeavesAsync(tenant, day, document, findings, cancellationToken).ConfigureAwait(false);
        }

        await VerifyEntriesAsync(tenant, day, findings, cancellationToken).ConfigureAwait(false);
        return findings;
    }

    // 1. The anchor of the day, SQL vs WORM.
    private async Task<AnchorDocumentV1?> VerifyAnchorAsync(TenantId tenant, DateOnly day, List<IntegrityMismatchDetectedV1> findings, CancellationToken cancellationToken)
    {
        var row = await context.DailyAnchors.AsNoTracking().SingleAsync(anchor => anchor.AnchorDate == day, cancellationToken).ConfigureAwait(false);
        var roots = await context.DailyMerkleRoots.AsNoTracking().Where(root => root.AnchorDate == day).ToListAsync(cancellationToken).ConfigureAwait(false);
        var before = await context.DailyAnchors.AsNoTracking()
            .Where(anchor => anchor.AnchorDate < day)
            .OrderByDescending(static anchor => anchor.AnchorDate)
            .Select(static anchor => new { anchor.AnchorDate, anchor.AnchorSha256 })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        ReadOnlyMemory<byte>? previous = before is null ? AnchorV1.Genesis(tenant.Value)
            : before.AnchorDate == day.AddDays(-1) ? before.AnchorSha256
            : null;

        var blob = await store.ReadAsync(store.AnchorPath(day), cancellationToken).ConfigureAwait(false);
        var document = Indexed(tenant.Value, row, roots, previous, blob?.Content);
        if (document is null)
        {
            findings.Add(Finding(IntegrityMismatchKind.Anchor, day));
            return null;
        }

        _documents[day] = document;
        return document;
    }

    // 2. The leaves the ledger gives for the day now, vs the anchored document.
    private async Task VerifyLeavesAsync(TenantId tenant, DateOnly day, AnchorDocumentV1 document, List<IntegrityMismatchDetectedV1> findings, CancellationToken cancellationToken)
    {
        var ledger = (await DailyLeaves.ReadAsync(context, day, cancellationToken).ConfigureAwait(false)).ToDictionary(static pair => pair.Employer, static pair => pair.Leaves);
        var roots = await context.DailyMerkleRoots.AsNoTracking()
            .Where(root => root.AnchorDate == day)
            .ToDictionaryAsync(static root => root.EmployerId, static root => root.LeavesSha256, cancellationToken)
            .ConfigureAwait(false);
        var employers = document.Employers.Select(static employer => employer.Employer).Union(ledger.Keys).Order(Comparer<Guid>.Create(AnchorV1.CompareIds));
        var indexMismatch = false;
        foreach (var employer in employers)
        {
            var anchored = document.Employers.FirstOrDefault(element => element.Employer == employer);
            var leaves = ledger.GetValueOrDefault(employer) ?? [];
            var computed = leaves.Count == 0 ? null : AnchorV1.Employer(employer, leaves);
            if (anchored is not null && computed is not null && anchored.LeafCount == computed.LeafCount && anchored.Root.Span.SequenceEqual(computed.Root.Span))
            {
                // The ledger agrees with the document; the leaves file in WORM and its hash in the index must be the file of these leaves too.
                var file = AnchorV1.LeavesFile(leaves);
                var blob = await store.ReadAsync(store.LeavesPath(day, employer), cancellationToken).ConfigureAwait(false);
                indexMismatch |= !roots.TryGetValue(employer, out var sha256)
                    || !SHA256.HashData(file).AsSpan().SequenceEqual(sha256)
                    || blob is null
                    || !(LeavesGzip.Decompress(blob.Content) ?? []).AsSpan().SequenceEqual(file);
                continue;
            }

            AnchorLeafV1? differing;
            if (anchored is null)
            {
                // An employer the document does not have: every leaf the ledger gives for it is new, and the first one names it.
                differing = leaves.Count > 0 ? leaves[0] : null;
            }
            else if (await AnchoredLeavesAsync(tenant, day, employer, cancellationToken).ConfigureAwait(false) is { } anchoredLeaves)
            {
                differing = FirstDifference(anchoredLeaves, leaves);
            }
            else
            {
                // The leaves file in WORM does not give the root of the document: nothing tells which leaf changed, so the finding names no worker, and
                // the file itself is a finding.
                differing = null;
                indexMismatch = true;
            }

            findings.Add(Finding(IntegrityMismatchKind.LedgerRoot, day, differing?.Employee, differing?.Seq));
        }

        if (indexMismatch)
        {
            findings.Add(Finding(IntegrityMismatchKind.Anchor, day));
        }
    }

    // 3. The entries of the day: each chain from the entry before its first one of the day, which must be the head anchored for the worker on its own day.
    private async Task VerifyEntriesAsync(TenantId tenant, DateOnly day, List<IntegrityMismatchDetectedV1> findings, CancellationToken cancellationToken)
    {
        var start = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var ranges = (await context.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.RecordedAtUtc >= start && entry.RecordedAtUtc < end)
            .GroupBy(static entry => entry.EmployeeId)
            .Select(static group => new { Employee = group.Key, First = group.Min(static entry => entry.Seq), Last = group.Max(static entry => entry.Seq) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .OrderBy(static range => range.Employee.Value, Comparer<Guid>.Create(AnchorV1.CompareIds));

        foreach (var range in ranges)
        {
            var (employee, first, last) = (range.Employee, range.First, range.Last);
            var entries = await EntriesAsync(employee, first - 1, last, cancellationToken).ConfigureAwait(false);

            ReadOnlyMemory<byte> previous;
            if (first == 1)
            {
                previous = LedgerV1.Genesis(tenant.Value, employee.Value);
            }
            else
            {
                var before = entries.FirstOrDefault(entry => entry.Seq == first - 1);
                if (before is null)
                {
                    findings.Add(Finding(IntegrityMismatchKind.Chain, day, employee.Value, first - 1));
                    continue;
                }

                // The head anchored for the worker on the day of that entry is its last entry of that day under the employer: the entry itself, or a later
                // one when the clocks of two hosts put it on that day after an entry of the next one (the ledger orders by seq, not by instant). The chain is
                // then verified up to that head too, so the head pins the entry either way. When the clocks put the entry on a later day than this one, the
                // leaf of this day pins it through the chain (step 2).
                var anchoredDay = DateOnly.FromDateTime(before.RecordedAtUtc);
                if (anchoredDay < day)
                {
                    var head = (await AnchoredLeavesAsync(tenant, anchoredDay, before.EmployerId, cancellationToken).ConfigureAwait(false))
                        ?.FirstOrDefault(leaf => leaf.Employee == employee.Value);
                    if (head is not null && head.Seq > last)
                    {
                        entries.AddRange(await EntriesAsync(employee, last + 1, head.Seq, cancellationToken).ConfigureAwait(false));
                    }

                    var anchored = head is null ? null : entries.FirstOrDefault(entry => entry.Seq == head.Seq);
                    if (head is null || anchored is null || !head.EntryHash.Span.SequenceEqual(anchored.EntryHash))
                    {
                        findings.Add(Finding(IntegrityMismatchKind.AnchoredHead, anchoredDay, employee.Value, before.Seq));
                        continue;
                    }
                }

                previous = before.EntryHash;
            }

            var chain = entries.Where(entry => entry.Seq >= first).ToList();
            var verification = ChainVerifier.Verify(
                tenant.Value,
                employee.Value,
                chain.Select(static entry => new StoredLedgerEntry(entry.Seq, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash)),
                first,
                previous);
            if (!verification.IsValid)
            {
                findings.Add(Finding(IntegrityMismatchKind.Chain, day, employee.Value, verification.BrokenAtSeq));
                continue;
            }

            if (chain.FirstOrDefault(static entry => !ColumnsMatch(entry)) is { } changed)
            {
                findings.Add(Finding(IntegrityMismatchKind.Chain, day, employee.Value, changed.Seq));
            }
        }
    }

    // The entries of a worker from one seq to another, in order.
    private async Task<List<LedgerRow>> EntriesAsync(EmployeeId employee, long from, long to, CancellationToken cancellationToken) =>
        await context.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.EmployeeId == employee && entry.Seq >= from && entry.Seq <= to)
            .OrderBy(static entry => entry.Seq)
            .Select(static entry => new LedgerRow(
                entry.Seq, entry.EntryType, entry.SourceId, entry.EmployerId, entry.RecordedAtUtc, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    // The leaves of an employer anchored in WORM on a day, when its leaves file is canonical and gives the leafCount and the root of the document of that day.
    private async Task<IReadOnlyList<AnchorLeafV1>?> AnchoredLeavesAsync(TenantId tenant, DateOnly day, Guid employer, CancellationToken cancellationToken)
    {
        if (_leaves.TryGetValue((day, employer), out var cached))
        {
            return cached;
        }

        IReadOnlyList<AnchorLeafV1>? leaves = null;
        var element = (await AnchoredDocumentAsync(tenant, day, cancellationToken).ConfigureAwait(false))?.Employers.FirstOrDefault(element => element.Employer == employer);
        if (element is not null
            && await store.ReadAsync(store.LeavesPath(day, employer), cancellationToken).ConfigureAwait(false) is { } blob
            && LeavesGzip.Decompress(blob.Content) is { } file)
        {
            try
            {
                // An empty file has no root: the employer of a document always has leaves.
                var parsed = AnchorV1.ParseLeavesFile(file);
                var computed = parsed.Count == 0 ? null : AnchorV1.Employer(employer, parsed);
                leaves = computed is not null && computed.LeafCount == element.LeafCount && computed.Root.Span.SequenceEqual(element.Root.Span) ? parsed : null;
            }
            catch (FormatException)
            {
                // AnchorFormatException or CanonicalJsonException: a leaves file that is not canonical leaves.
                leaves = null;
            }
        }

        _leaves[(day, employer)] = leaves;
        return leaves;
    }

    // The document of a day in WORM, when it is a canonical document of the tenant and that day; the chain of documents is verified day by day (step 1).
    private async Task<AnchorDocumentV1?> AnchoredDocumentAsync(TenantId tenant, DateOnly day, CancellationToken cancellationToken)
    {
        if (_documents.TryGetValue(day, out var cached))
        {
            return cached;
        }

        AnchorDocumentV1? document = null;
        if (await store.ReadAsync(store.AnchorPath(day), cancellationToken).ConfigureAwait(false) is { } blob && Jcs.IsCanonical(blob.Content))
        {
            try
            {
                document = AnchorDocumentV1.Parse(blob.Content);
            }
            catch (FormatException)
            {
                // AnchorFormatException or CanonicalJsonException: canonical JSON that is not a document of version 1.
                document = null;
            }
        }

        _documents[day] = document is not null && document.Tenant == tenant.Value && document.Date == day ? document : null;
        return _documents[day];
    }

    // Marks the day that has the status expected and publishes its findings in one transaction; false when another run marked it first.
    private async Task<bool> MarkAsync(DateOnly day, string expected, List<IntegrityMismatchDetectedV1> findings, CancellationToken cancellationToken)
    {
        var status = findings.Count == 0 ? AnchorVerificationStatuses.Ok : AnchorVerificationStatuses.Mismatch;
        var verifiedAtUtc = clock.GetCurrentInstant().ToDateTimeUtc();
        var result = await unitOfWork.ExecuteInTransactionAsync<bool>(
            async token =>
            {
                var updated = await context.DailyAnchors
                    .Where(anchor => anchor.AnchorDate == day && anchor.VerificationStatus == expected)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(static anchor => anchor.VerificationStatus, status)
                            .SetProperty(static anchor => anchor.VerifiedAtUtc, verifiedAtUtc),
                        token)
                    .ConfigureAwait(false);
                if (updated == 0)
                {
                    return false;
                }

                foreach (var finding in findings.Take(MaxEventsPerDay))
                {
                    outbox.Add(finding);
                }

                await context.SaveChangesAsync(token).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        return result.Value;
    }

    [LoggerMessage(EventId = 1511, Level = LogLevel.Critical, Message = "VerifyIntegrityJob found {Count} discrepancies of kind {Kind} in the anchor of {AnchorDate} (alert P1, RNF-026).")]
    private static partial void LogMismatch(ILogger logger, string anchorDate, IntegrityMismatchKind kind, int count);

    [LoggerMessage(EventId = 1512, Level = LogLevel.Warning, Message = "The verification of the tenant is behind: {Marked} days verified in this run; the next run goes on from {NextDate}.")]
    private static partial void LogBehind(ILogger logger, int marked, string nextDate);

    /// <summary>An entry of <c>integ.LedgerEntry</c> as the verification reads it.</summary>
    internal sealed record LedgerRow(
        long Seq, string EntryType, Guid SourceId, Guid EmployerId, DateTime RecordedAtUtc, byte[] CanonicalBytes, byte[] PrevHash, byte[] EntryHash);
}
