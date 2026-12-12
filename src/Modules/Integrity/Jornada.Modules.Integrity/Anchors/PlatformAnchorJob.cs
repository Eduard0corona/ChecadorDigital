using System.Diagnostics.Metrics;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Jobs;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Jornada.Verifier;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// <c>PlatformAnchorJob</c> (05 §5.6, "raíz de plataforma"; ADR-IMP-013; BLK-F1-031 part 31g-2): writes, once, the <c>platform.json</c> of every UTC day
/// that does not have one yet, up to yesterday, with its leaves file (<c>anchors/v1/platform/{yyyy}/{MM}/{dd}/…</c>), chained to the document of the day
/// before by <c>prevPlatformSha256</c>. The leaves are the <c>anchor.json</c> of each tenant with a ledger (<see cref="ILedgerTenants"/>) as the WORM
/// container holds it: no SQL of any tenant is read, so it runs without a tenant (<see cref="PlatformJobAttribute"/>).
/// </summary>
/// <remarks>
/// <para>
/// The state of the chain is the WORM container itself (there is no table of the root of the platform, 06): the next day is the one after the last
/// <c>platform.json</c>, and the <c>prevPlatformSha256</c> is the SHA-256 of its bytes. <c>SUPUESTO:</c> the chain starts at yesterday on the first run
/// (ADR-IMP-013, point 8: the first day is the first one the job runs), or at the first day with a blob of the platform when that one is earlier (a first
/// run that died between its leaves file and its document, as <c>AnchorDailyRootsJob</c> does with <c>FirstAnchorDayAsync</c>). Days behind (the worker
/// was down, or it had no WORM store yet) are written in order, at most <see cref="MaxDaysPerRun"/>, and the next run goes on.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a tenant without its <c>anchor.json</c> of the day when the day is written is not in it (question 20 of the note of BLK-F1-031), and a
/// document is never written again: a tenant whose anchor arrives later stays out of that day for good. The job runs at 00:40 UTC, 30 minutes after
/// <c>AnchorDailyRootsJob</c> (00:10, queue <c>critical</c>), so the anchors of the day are normally there; the log says how many of the listed tenants
/// the day holds.
/// </para>
/// <para>
/// Write once, as 06 §10.3 asks of the anchors of a tenant: the leaves file first, then the document. A run that finds the leaves file of the day already
/// written adopts it when each of its leaves is one this run computed (the same tenant with the same <c>anchorSha256</c>): a run that died, or ran at the
/// same time, may have listed fewer anchors, never others. It adopts the document when it is the document of that day, chained to the same day before,
/// whose <c>root</c> is the one of the adopted leaves; its <c>generatedAt</c> and <c>generator</c> are those of the run that wrote it. Anything else is a
/// WORM blob that the anchors do not explain: it is never overwritten, the error is logged at <c>Critical</c> for the alert P1 (RNF-026) and the run fails,
/// so the chain of the platform stops there until someone looks.
/// </para>
/// <para>
/// The <c>anchor.json</c> of a tenant enters as its bytes are, whatever they are: the root is a witness of what WORM holds, not a verifier. Bytes that are
/// not the canonical anchor of that tenant and day are logged at <c>Critical</c> (<c>VerifyIntegrityJob</c> reports them too). Nothing logged or counted
/// names a tenant.
/// </para>
/// </remarks>
/// <param name="tenants">The tenants with a ledger (the worker host reads them from Platform: Integrity consumes no module, rule 6 of 05 §3.4).</param>
/// <param name="store">The WORM container, outside the scope of any tenant.</param>
/// <param name="clock">The clock.</param>
/// <param name="logger">The logger.</param>
[PlatformJob]
internal sealed partial class PlatformAnchorJob(ILedgerTenants tenants, IPlatformAnchorStore store, IClock clock, ILogger<PlatformAnchorJob> logger)
{
    private static readonly Counter<long> Days = JornadaTelemetry.Meter.CreateCounter<long>(
        "anchors.platform.days", description: "Days of the root of the platform the job wrote, by status (written, adopted: the blobs of another run).");

    /// <summary>The most days it writes in one run; the next run goes on. The tests lower it.</summary>
    internal int MaxDaysPerRun { get; init; } = 62;

    /// <summary>One run.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>How many days it wrote.</returns>
    /// <remarks>Retried by Hangfire: a retry starts again after the last document in WORM and adopts what the failed run left there.</remarks>
    [AutomaticRetry(Attempts = 3)]
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var yesterday = DateOnly.FromDateTime(clock.GetCurrentInstant().ToDateTimeUtc()).AddDays(-1);
        var (day, previous) = await FirstDayAsync(yesterday, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<TenantId>? listed = null;
        var written = 0;
        for (; day <= yesterday && written < MaxDaysPerRun; day = day.AddDays(1))
        {
            listed ??= await tenants.ListAsync(cancellationToken).ConfigureAwait(false);
            previous = await WriteAsync(listed, day, previous, cancellationToken).ConfigureAwait(false);
            written++;
        }

        if (day <= yesterday)
        {
            LogBehind(logger, written, AnchorDocumentV1.FormatDate(day));
        }

        return written;
    }

    /// <summary>
    /// The first day to write and the <c>prevPlatformSha256</c> of its document, from what the WORM container holds: the day after the last document and
    /// its SHA-256, or, without documents, yesterday (or the first day with a leaves file, when earlier) and the genesis.
    /// </summary>
    internal async Task<(DateOnly Day, byte[] Previous)> FirstDayAsync(DateOnly yesterday, CancellationToken cancellationToken)
    {
        var days = await store.DaysAsync(cancellationToken).ConfigureAwait(false);
        if (days.LastDocument is not { } last)
        {
            return (days.First is { } first && first < yesterday ? first : yesterday, PlatformAnchorV1.Genesis());
        }

        var blob = await store.ReadDocumentAsync(last, cancellationToken).ConfigureAwait(false);
        if (blob is null || ReadDocument(blob.Content) is not { } document || document.Date != last)
        {
            throw Mismatch(last, PlatformBlobKind.Document);
        }

        return (last.AddDays(1), PlatformDocumentV1.Sha256(blob.Content.Span));
    }

    /// <summary>
    /// The leaves a leaves file already in WORM holds, when this run can adopt them: a canonical leaves file each of whose leaves is one of
    /// <paramref name="computed"/> (fewer tenants, never others nor another anchor); null otherwise.
    /// </summary>
    /// <param name="gzip">The bytes of the blob.</param>
    /// <param name="computed">The leaves this run computed for the day.</param>
    internal static IReadOnlyList<PlatformLeafV1>? AdoptableLeaves(ReadOnlyMemory<byte> gzip, IReadOnlyList<PlatformLeafV1> computed)
    {
        ArgumentNullException.ThrowIfNull(computed);
        if (LeavesGzip.Decompress(gzip) is not { } file)
        {
            return null;
        }

        IReadOnlyList<PlatformLeafV1> stored;
        try
        {
            stored = PlatformAnchorV1.ParseLeavesFile(file);
        }
        catch (PlatformAnchorFormatException)
        {
            return null;
        }

        var anchors = computed.ToDictionary(static leaf => Convert.ToHexStringLower(leaf.Tenant.Span), static leaf => leaf.AnchorSha256, StringComparer.Ordinal);
        return stored.All(leaf => anchors.TryGetValue(Convert.ToHexStringLower(leaf.Tenant.Span), out var anchor) && anchor.Span.SequenceEqual(leaf.AnchorSha256.Span))
            ? stored
            : null;
    }

    /// <summary>
    /// Whether a <c>platform.json</c> already in WORM is the document of <paramref name="day"/> that this run would write, but for its <c>generatedAt</c>
    /// and its <c>generator</c>: canonical, of version 1, of that day, chained to <paramref name="previous"/> and with the <c>root</c> of
    /// <paramref name="leaves"/>.
    /// </summary>
    internal static bool Adoptable(ReadOnlyMemory<byte> bytes, DateOnly day, ReadOnlySpan<byte> previous, IReadOnlyList<PlatformLeafV1> leaves) =>
        ReadDocument(bytes) is { } document
        && document.Date == day
        && document.PrevPlatformSha256.Span.SequenceEqual(previous)
        && document.Root.Span.SequenceEqual(PlatformAnchorV1.Root(leaves));

    // Writes one day and returns its platformSha256, the previous hash of the next day.
    private async Task<byte[]> WriteAsync(IReadOnlyList<TenantId> listed, DateOnly day, byte[] previous, CancellationToken cancellationToken)
    {
        var date = AnchorDocumentV1.FormatDate(day);
        var computed = new List<PlatformLeafV1>(listed.Count);
        foreach (var tenant in listed)
        {
            if (await store.ReadTenantAnchorAsync(tenant, day, cancellationToken).ConfigureAwait(false) is not { } anchor)
            {
                continue;
            }

            if (!IsAnchorOf(anchor.Content, tenant, day))
            {
                LogUnexpectedAnchor(logger, date);
            }

            computed.Add(PlatformLeafV1.Of(tenant.Value, anchor.Content.Span));
        }

        IReadOnlyList<PlatformLeafV1> leaves = computed;
        var leavesWrite = await store.WriteLeavesOnceAsync(day, LeavesGzip.Compress(PlatformAnchorV1.LeavesFile(computed)), cancellationToken)
            .ConfigureAwait(false);
        if (!leavesWrite.Created)
        {
            leaves = AdoptableLeaves(leavesWrite.Blob.Content, computed) ?? throw Mismatch(day, PlatformBlobKind.Leaves);
        }

        var document = PlatformDocumentV1.Create(day, previous, leaves, clock.GetCurrentInstant().ToDateTimeOffset(), AnchorDailyRootsJob.Generator);
        var documentWrite = await store.WriteDocumentOnceAsync(day, document.Canonicalize(), cancellationToken).ConfigureAwait(false);
        if (!documentWrite.Created && !Adoptable(documentWrite.Blob.Content, day, previous, leaves))
        {
            throw Mismatch(day, PlatformBlobKind.Document);
        }

        var adopted = !leavesWrite.Created || !documentWrite.Created;
        Days.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, adopted ? "adopted" : "written"));
        LogWritten(logger, date, leaves.Count, listed.Count, adopted);
        return PlatformDocumentV1.Sha256(documentWrite.Blob.Content.Span);
    }

    private static PlatformDocumentV1? ReadDocument(ReadOnlyMemory<byte> bytes)
    {
        if (!Jcs.IsCanonical(bytes))
        {
            return null;
        }

        try
        {
            return PlatformDocumentV1.Parse(bytes);
        }
        catch (PlatformAnchorFormatException)
        {
            return null;
        }
    }

    private static bool IsAnchorOf(ReadOnlyMemory<byte> bytes, TenantId tenant, DateOnly day)
    {
        if (!Jcs.IsCanonical(bytes))
        {
            return false;
        }

        try
        {
            var anchor = AnchorDocumentV1.Parse(bytes);
            return anchor.Tenant == tenant.Value && anchor.Date == day;
        }
        catch (AnchorFormatException)
        {
            return false;
        }
    }

    private InvalidOperationException Mismatch(DateOnly day, PlatformBlobKind blob)
    {
        var date = AnchorDocumentV1.FormatDate(day);
        LogMismatch(logger, date, blob);
        return new InvalidOperationException(
            $"The WORM {blob} of the platform root of {date} is not one the anchors explain (05 §5.6): the chain of the platform stops there and needs an alert P1.");
    }

    [LoggerMessage(EventId = 1521, Level = LogLevel.Information, Message = "The platform root of {PlatformDate} holds {Leaves} of the {Tenants} tenants with a ledger (adopted from another run: {Adopted}).")]
    private static partial void LogWritten(ILogger logger, string platformDate, int leaves, int tenants, bool adopted);

    [LoggerMessage(EventId = 1522, Level = LogLevel.Critical, Message = "The WORM {Blob} of the platform root of {PlatformDate} is not one the anchors explain; it is not overwritten and the chain stops there (alert P1, RNF-026).")]
    private static partial void LogMismatch(ILogger logger, string platformDate, PlatformBlobKind blob);

    [LoggerMessage(EventId = 1523, Level = LogLevel.Warning, Message = "The platform root is behind: {Written} days written in this run, the next one from {NextDate} goes in the next run.")]
    private static partial void LogBehind(ILogger logger, int written, string nextDate);

    [LoggerMessage(EventId = 1524, Level = LogLevel.Critical, Message = "A WORM anchor.json of {PlatformDate} is not the canonical anchor of its tenant and day; the platform root witnesses its bytes as they are (alert P1, RNF-026).")]
    private static partial void LogUnexpectedAnchor(ILogger logger, string platformDate);
}

/// <summary>Which WORM blob of the root of the platform does not match, as <see cref="PlatformAnchorJob"/> logs it (an enumeration, never a value of the blob).</summary>
internal enum PlatformBlobKind
{
    /// <summary>The leaves file <c>leaves.jsonl.gz</c>.</summary>
    Leaves,

    /// <summary>The document <c>platform.json</c>.</summary>
    Document,
}
