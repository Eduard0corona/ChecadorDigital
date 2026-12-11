using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Modules.Integrity.Contracts.IntegrationEvents;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// <c>AnchorDailyRootsJob</c> (05 §5.6, §9.2: 00:10 UTC, queue <c>critical</c>, one per tenant; BLK-F1-015 part 15d): writes the <c>jornada-anchor/v1</c>
/// document of every UTC day of its tenant that is not anchored yet, up to yesterday, with the leaves of <c>integ.LedgerEntry</c> by the UTC day of their
/// <c>recordedAt</c>, chained to the anchor of the day before, and with or without activity.
/// </summary>
/// <remarks>
/// <para>
/// The order of 06 §10.3: the leaves files and the document go to the WORM account first (written once, <see cref="IAnchorBlobStore.WriteOnceAsync"/>),
/// then <c>integ.DailyAnchor</c>, its <c>integ.DailyMerkleRoot</c> rows and <see cref="DailyAnchorCreatedV1"/> in one transaction. A run killed between
/// the two finds the blobs written: it reuses a leaves file whose content is the one it computed, and the document when it is the anchor of that day of
/// the tenant, chained to the same day before, with the same employers and a <c>tenantRoot</c> that holds (<see cref="Adoptable"/>); its
/// <c>generatedAt</c> and its audit head are the ones of the run that wrote it. Anything else is a WORM blob that the ledger does not explain: the day is
/// not indexed, the error is logged for the alert P1 (RNF-026) and the run fails, so the chain of the tenant stops there until someone looks.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the chain of a tenant starts on the UTC day of its first ledger entry, or yesterday when it has none, or on the day of its first
/// document already in WORM when that one is earlier (a first run that died before its rows), and from there every day is anchored; a run that finds days behind (the worker was down, or it had no WORM store yet) anchors them in order, at most
/// <see cref="MaxDaysPerRun"/>, and the next run goes on.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the audit head of a document is the head of <c>integ.AuditChainHead</c> when it is generated, not the one at the end of the day: the
/// entries of the audit log live in the schema of Compliance, which Integrity neither maps (rule 3 of 05 §3.4) nor consumes (rule 6). Any head proves the
/// entries before it, and <c>generatedAt</c> says when it was read.
/// </para>
/// </remarks>
internal sealed partial class AnchorDailyRootsJob(
    IntegrityDbContext context,
    IAnchorBlobStore store,
    IUnitOfWork unitOfWork,
    IOutbox outbox,
    IClock clock,
    ILogger<AnchorDailyRootsJob> logger)
{
    /// <summary>The name in <c>generator</c>, before the version of the module.</summary>
    public const string GeneratorName = "Jornada.Worker";

    /// <summary>The <c>generator</c> of the documents it writes (<c>Jornada.Worker/1.0.0</c>).</summary>
    public static readonly string Generator =
        $"{GeneratorName}/{(typeof(AnchorDailyRootsJob).Assembly.GetName().Version ?? new Version(0, 0, 0)).ToString(3)}";

    /// <summary>The most days it anchors in one run; the next run goes on. The tests lower it.</summary>
    internal int MaxDaysPerRun { get; init; } = 62;

    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>How many days it anchored.</returns>
    /// <remarks>Retried by Hangfire: a retry starts again from the last day indexed and reuses what the failed run left in the WORM account.</remarks>
    [AutomaticRetry(Attempts = 3)]
    public async Task<int> RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var yesterday = DateOnly.FromDateTime(clock.GetCurrentInstant().ToDateTimeUtc()).AddDays(-1);
        var last = await context.DailyAnchors
            .AsNoTracking()
            .OrderByDescending(static anchor => anchor.AnchorDate)
            .Select(static anchor => new { anchor.AnchorDate, anchor.AnchorSha256 })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        DateOnly day;
        byte[] previous;
        if (last is null)
        {
            var firstEntry = await context.LedgerEntries.AsNoTracking()
                .MinAsync(static entry => (DateTime?)entry.RecordedAtUtc, cancellationToken)
                .ConfigureAwait(false);
            day = firstEntry is { } recordedAt ? DateOnly.FromDateTime(recordedAt) : yesterday;

            // A run that died between the blobs and the rows of the first day left its document in WORM without a row (06 §10.3). The chain goes on from it
            // even when the day above is now another one (without entries it is yesterday, which moves with the clock), so there is never a second document
            // at the genesis. A document that the ledger does not explain stops the chain there, as any other one does.
            if (await store.FirstAnchorDayAsync(cancellationToken).ConfigureAwait(false) is { } written && written < day)
            {
                day = written;
            }

            previous = AnchorV1.Genesis(tenant.Value);
        }
        else
        {
            day = last.AnchorDate.AddDays(1);
            previous = last.AnchorSha256;
        }

        var anchored = 0;
        for (; day <= yesterday && anchored < MaxDaysPerRun; day = day.AddDays(1))
        {
            previous = await AnchorAsync(tenant, day, previous, cancellationToken).ConfigureAwait(false);
            anchored++;
        }

        if (day <= yesterday)
        {
            LogBehind(logger, anchored, AnchorDocumentV1.FormatDate(day));
        }

        return anchored;
    }

    /// <summary>
    /// Whether a document already in the WORM account is the anchor of <paramref name="day"/> that this run would write, but for its <c>generatedAt</c> and
    /// its audit head: the document itself when it is, null when the ledger does not explain it.
    /// </summary>
    /// <param name="bytes">The bytes of the blob.</param>
    /// <param name="tenant">The tenant of the run.</param>
    /// <param name="day">The day being anchored.</param>
    /// <param name="previous">The <c>anchorSha256</c> of the day before, or the genesis.</param>
    /// <param name="employers">The employers the ledger gives for the day.</param>
    /// <param name="audit">The audit head now: a document never has a later one.</param>
    internal static AnchorDocumentV1? Adoptable(
        ReadOnlyMemory<byte> bytes, Guid tenant, DateOnly day, ReadOnlySpan<byte> previous, IReadOnlyList<AnchorEmployerV1> employers, AnchorAuditHeadV1 audit)
    {
        ArgumentNullException.ThrowIfNull(employers);
        ArgumentNullException.ThrowIfNull(audit);
        if (!Jcs.IsCanonical(bytes))
        {
            return null;
        }

        AnchorDocumentV1 document;
        try
        {
            document = AnchorDocumentV1.Parse(bytes);
        }
        catch (AnchorFormatException)
        {
            return null;
        }

        if (document.Tenant != tenant || document.Date != day || !document.PrevAnchorSha256.Span.SequenceEqual(previous)
            || !document.TenantRoot.Span.SequenceEqual(AnchorV1.TenantRoot(document.Employers, document.Audit))
            || document.Audit.Seq > audit.Seq
            || (document.Audit.Seq == audit.Seq && !document.Audit.EntryHash.Span.SequenceEqual(audit.EntryHash.Span)))
        {
            return null;
        }

        var expected = employers.ToList();
        expected.Sort(static (left, right) => AnchorV1.CompareIds(left.Employer, right.Employer));
        if (document.Employers.Count != expected.Count)
        {
            return null;
        }

        for (var index = 0; index < expected.Count; index++)
        {
            var (found, computed) = (document.Employers[index], expected[index]);
            if (found.Employer != computed.Employer || found.LeafCount != computed.LeafCount || !found.Root.Span.SequenceEqual(computed.Root.Span))
            {
                return null;
            }
        }

        return document;
    }

    // Anchors one day and returns its anchorSha256, the previous hash of the next day.
    private async Task<byte[]> AnchorAsync(TenantId tenant, DateOnly day, byte[] previous, CancellationToken cancellationToken)
    {
        var date = AnchorDocumentV1.FormatDate(day);
        var employers = await ReadLeavesAsync(day, cancellationToken).ConfigureAwait(false);
        var elements = new List<AnchorEmployerV1>(employers.Count);
        var roots = new List<DailyMerkleRoot>(employers.Count);
        var createdAtUtc = clock.GetCurrentInstant().ToDateTimeUtc();
        foreach (var (employer, leaves) in employers)
        {
            var element = AnchorV1.Employer(employer, leaves);
            var file = AnchorV1.LeavesFile(leaves);
            var path = store.LeavesPath(day, employer);
            var written = await store.WriteOnceAsync(path, Compress(file), cancellationToken).ConfigureAwait(false);
            if (!written.Created && !Decompress(written.Blob.Content).AsSpan().SequenceEqual(file))
            {
                LogMismatch(logger, date, AnchorBlobKind.Leaves);
                throw new InvalidOperationException(
                    $"The WORM leaves file of an employer for {date} is not the one the ledger gives (05 §5.6): the day is not anchored and needs an alert P1.");
            }

            elements.Add(element);
            roots.Add(new DailyMerkleRoot
            {
                AnchorDate = day,
                EmployerId = employer,
                LeafCount = element.LeafCount,
                MerkleRoot = element.Root.ToArray(),
                LeavesBlobPath = path,
                LeavesSha256 = SHA256.HashData(file),
                CreatedAtUtc = createdAtUtc,
            });
        }

        var audit = await ReadAuditHeadAsync(tenant, cancellationToken).ConfigureAwait(false);
        var document = AnchorDocumentV1.Create(tenant.Value, day, previous, elements, audit, clock.GetCurrentInstant().ToDateTimeOffset(), Generator);
        var anchor = await store.WriteOnceAsync(store.AnchorPath(day), document.Canonicalize(), cancellationToken).ConfigureAwait(false);
        if (!anchor.Created)
        {
            // Another run may have read a later head before writing it: the head only moves forward, so the one read now is at least the one in the blob.
            var head = await ReadAuditHeadAsync(tenant, cancellationToken).ConfigureAwait(false);
            document = Adoptable(anchor.Blob.Content, tenant.Value, day, previous, elements, head) ?? throw Mismatch(date);
        }

        var anchorSha256 = AnchorDocumentV1.Sha256(anchor.Blob.Content.Span);
        try
        {
            await unitOfWork.ExecuteInTransactionAsync<bool>(
                async token =>
                {
                    context.DailyAnchors.Add(Row(day, document, anchorSha256, anchor.Blob, store.AnchorPath(day)));
                    context.DailyMerkleRoots.AddRange(roots);
                    outbox.Add(new DailyAnchorCreatedV1(LocalDate.FromDateOnly(day)));
                    await context.SaveChangesAsync(token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another run of the tenant indexed the day meanwhile, from the same blob: its row is the one that counts.
            context.ChangeTracker.Clear();
            var indexed = await context.DailyAnchors.AsNoTracking()
                .Where(row => row.AnchorDate == day)
                .Select(static row => row.AnchorSha256)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!indexed.AsSpan().SequenceEqual(anchorSha256))
            {
                throw Mismatch(date);
            }
        }
        finally
        {
            context.ChangeTracker.Clear();
        }

        return anchorSha256;
    }

    // The leaves of the day by employer: for each worker under each employer, its last entry recorded that UTC day. One range of
    // IX_LedgerEntry_TenantId_RecordedAtUtc, which includes the four columns it reads; only the last entry of each pair is kept in memory.
    private async Task<IReadOnlyList<(Guid Employer, IReadOnlyList<AnchorLeafV1> Leaves)>> ReadLeavesAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var start = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var lasts = new Dictionary<(Guid Employer, Guid Employee), (long Seq, byte[] EntryHash)>();
        var entries = context.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.RecordedAtUtc >= start && entry.RecordedAtUtc < end)
            .Select(static entry => new { entry.EmployerId, entry.EmployeeId, entry.Seq, entry.EntryHash })
            .AsAsyncEnumerable();
        await foreach (var entry in entries.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            var key = (entry.EmployerId, entry.EmployeeId.Value);
            if (!lasts.TryGetValue(key, out var last) || entry.Seq > last.Seq)
            {
                lasts[key] = (entry.Seq, entry.EntryHash);
            }
        }

        return lasts
            .GroupBy(static pair => pair.Key.Employer)
            .Select(static group => (group.Key, AnchorV1.OrderLeaves(group.Select(static pair => new AnchorLeafV1(pair.Key.Employee, pair.Value.Seq, pair.Value.EntryHash)))))
            .ToList();
    }

    // The head of the audit log now; seq 0 and the genesis of jornada-audit/v1 while the tenant has no entry (ADR-IMP-009, 6).
    private async Task<AnchorAuditHeadV1> ReadAuditHeadAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var head = await context.AuditChainHeads.AsNoTracking()
            .Select(static row => new { row.LastSeq, row.LastEntryHash })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return head is null ? new AnchorAuditHeadV1(0, AuditV1.Genesis(tenant.Value)) : new AnchorAuditHeadV1(head.LastSeq, head.LastEntryHash);
    }

    private static DailyAnchor Row(DateOnly day, AnchorDocumentV1 document, byte[] anchorSha256, AnchorBlob blob, string path) => new()
    {
        AnchorDate = day,
        AnchorSha256 = anchorSha256,
        PrevAnchorSha256 = document.PrevAnchorSha256.ToArray(),
        TenantRoot = document.TenantRoot.ToArray(),
        AuditSeq = document.Audit.Seq,
        AuditEntryHash = document.Audit.EntryHash.ToArray(),
        LeafTotal = document.Employers.Sum(static employer => employer.LeafCount),
        BlobPath = path,
        BlobVersionId = blob.VersionId,
        BlobETag = blob.ETag,
        GeneratedAtUtc = DateTime.ParseExact(
            document.GeneratedAt, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
        Generator = document.Generator,
        VerificationStatus = AnchorVerificationStatuses.Pending,
    };

    private InvalidOperationException Mismatch(string date)
    {
        LogMismatch(logger, date, AnchorBlobKind.Anchor);
        return new InvalidOperationException(
            $"The WORM anchor of {date} is not one the ledger explains (05 §5.6): the day is not indexed and needs an alert P1.");
    }

    private static byte[] Compress(byte[] content)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(content);
        }

        return buffer.ToArray();
    }

    private static byte[] Decompress(ReadOnlyMemory<byte> content)
    {
        try
        {
            using var source = new MemoryStream(content.ToArray(), writable: false);
            using var gzip = new GZipStream(source, CompressionMode.Decompress);
            using var target = new MemoryStream();
            gzip.CopyTo(target);
            return target.ToArray();
        }
        catch (InvalidDataException)
        {
            // Not gzip: it cannot be the file the run computed.
            return [];
        }
    }

    [LoggerMessage(EventId = 1501, Level = LogLevel.Critical, Message = "The WORM {Blob} of the anchor of {AnchorDate} does not match the ledger; the day is not indexed (alert P1, RNF-026).")]
    private static partial void LogMismatch(ILogger logger, string anchorDate, AnchorBlobKind blob);

    [LoggerMessage(EventId = 1502, Level = LogLevel.Warning, Message = "The anchor of the tenant is behind: {Anchored} days anchored in this run, the next one from {NextDate} goes in the next run.")]
    private static partial void LogBehind(ILogger logger, int anchored, string nextDate);
}
