using System.Buffers.Binary;
using Jornada.Infrastructure.Anchors;
using Jornada.Modules.Integrity.Contracts.IntegrationEvents;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>The weekly rotation of <see cref="VerifyIntegrityJob"/> (05 §5.7, BLK-F1-015 part 15e-2).</summary>
internal sealed partial class VerifyIntegrityJob
{
    /// <summary>The days of the rotation: every worker and every verified anchor is verified again once in this many days.</summary>
    internal const int RotationDays = 7;

    /// <summary>How many entries of a chain it reads at a time. The tests lower it.</summary>
    internal int ChainPageSize { get; init; } = 1000;

    /// <summary>The slot of the rotation a day belongs to: the anchors of a day are verified again, and the run of a day verifies again, the slot of its date.</summary>
    /// <param name="day">A UTC day.</param>
    internal static int Slot(DateOnly day) => day.DayNumber % RotationDays;

    /// <summary>
    /// The slot of the rotation a worker belongs to: the last 64 bits of its UUID in the order of RFC 9562, modulo <see cref="RotationDays"/>. In a UUID v7
    /// they are the variant and 62 random bits, so the workers spread evenly and a worker keeps its slot.
    /// </summary>
    /// <param name="employee">The id of the worker.</param>
    internal static int Bucket(Guid employee)
    {
        Span<byte> bytes = stackalloc byte[16];
        employee.TryWriteBytes(bytes, bigEndian: true, out _);
        return (int)(BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]) % RotationDays);
    }

    // The weekly part of 05 §5.7, after the days still Pending: the verified anchors of the slot of today go through steps 1 and 2 again (SQL vs WORM, the
    // ledger vs the anchor), and the chain of every worker of the slot is recomputed from its genesis to its head. A finding on a day Ok makes it Mismatch.
    private async Task<int> RotateAsync(TenantId tenant, HashSet<DateOnly> markedNow, CancellationToken cancellationToken)
    {
        var slot = Slot(DateOnly.FromDateTime(clock.GetCurrentInstant().ToDateTimeUtc()));
        var statuses = await context.DailyAnchors
            .AsNoTracking()
            .Select(static anchor => new { anchor.AnchorDate, anchor.VerificationStatus })
            .ToDictionaryAsync(static anchor => anchor.AnchorDate, static anchor => anchor.VerificationStatus, cancellationToken)
            .ConfigureAwait(false);
        var findings = new Dictionary<DateOnly, List<IntegrityMismatchDetectedV1>>();

        var days = statuses
            .Where(pair => pair.Value == AnchorVerificationStatuses.Ok && Slot(pair.Key) == slot && !markedNow.Contains(pair.Key))
            .Select(static pair => pair.Key)
            .Order()
            .ToList();
        foreach (var day in days)
        {
            var found = new List<IntegrityMismatchDetectedV1>();
            var document = await VerifyAnchorAsync(tenant, day, found, cancellationToken).ConfigureAwait(false);
            if (document is not null)
            {
                await VerifyLeavesAsync(tenant, day, document, found, cancellationToken).ConfigureAwait(false);
            }

            if (found.Count > 0)
            {
                findings[day] = found;
            }
        }

        var heads = (await context.ChainHeads
            .AsNoTracking()
            .Select(static head => new { head.EmployeeId, head.LastSeq, head.LastEntryHash, head.UpdatedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .Where(head => Bucket(head.EmployeeId.Value) == slot)
            .OrderBy(static head => head.EmployeeId.Value, Comparer<Guid>.Create(AnchorV1.CompareIds))
            .ToList();
        foreach (var head in heads)
        {
            var declared = new ChainHeadDeclaration(head.LastSeq, head.LastEntryHash);
            if (await VerifyChainAsync(tenant, head.EmployeeId, declared, head.UpdatedAtUtc, cancellationToken).ConfigureAwait(false) is not { } finding)
            {
                continue;
            }

            var day = finding.AnchorDate.ToDateOnly();
            var status = statuses.GetValueOrDefault(day);
            if (status == AnchorVerificationStatuses.Ok)
            {
                (findings.TryGetValue(day, out var found) ? found : findings[day] = []).Add(finding);
            }
            else if (status != AnchorVerificationStatuses.Mismatch)
            {
                // A day not anchored yet, or still Pending: there is no verified row to mark, so only the alert; the daily part verifies it once anchored.
                var date = AnchorDocumentV1.FormatDate(day);
                LogUnverified(logger, date, finding.Kind);
            }
        }

        var marked = 0;
        foreach (var (day, found) in findings.OrderBy(static pair => pair.Key))
        {
            if (await MarkAsync(day, AnchorVerificationStatuses.Ok, found, cancellationToken).ConfigureAwait(false))
            {
                marked++;
                var date = AnchorDocumentV1.FormatDate(day);
                foreach (var (kind, count) in found.CountBy(static finding => finding.Kind).OrderBy(static pair => pair.Key))
                {
                    LogMismatch(logger, date, kind, count);
                }
            }
        }

        LogRotated(logger, slot, days.Count, heads.Count);
        return marked;
    }

    // The whole chain of a worker, from its genesis to the head it declares, a page at a time; the first entry that breaks it, or whose columns do not say
    // what its bytes say, is the finding, on the UTC day of that entry (of the head when the chain ends before it). Only up to the seq of that head: the heads
    // were read before the chains, and a punch chained since then moves its head and adds its entry in one transaction (05 §5.5), so an entry after the head
    // read here is a later punch, verified in a later run. A head behind its entries outside that race is caught by the next append of the worker, whose
    // seq is taken (ChainHeadMismatchException, SEC-006).
    private async Task<IntegrityMismatchDetectedV1?> VerifyChainAsync(
        TenantId tenant, EmployeeId employee, ChainHeadDeclaration head, DateTime headRecordedAtUtc, CancellationToken cancellationToken)
    {
        long after = 0;
        var lastSeq = head.LastSeq;
        ReadOnlyMemory<byte> previous = LedgerV1.Genesis(tenant.Value, employee.Value);
        while (true)
        {
            var page = await context.LedgerEntries
                .AsNoTracking()
                .Where(entry => entry.EmployeeId == employee && entry.Seq > after && entry.Seq <= lastSeq)
                .OrderBy(static entry => entry.Seq)
                .Take(ChainPageSize)
                .Select(static entry => new LedgerRow(
                    entry.Seq, entry.EntryType, entry.SourceId, entry.EmployerId, entry.RecordedAtUtc, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var last = page.Count < ChainPageSize;
            var verification = ChainVerifier.Verify(
                tenant.Value,
                employee.Value,
                page.Select(static entry => new StoredLedgerEntry(entry.Seq, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash)),
                after + 1,
                previous,
                last ? head : null);
            if (!verification.IsValid)
            {
                var at = verification.Count < page.Count ? page[(int)verification.Count].RecordedAtUtc : headRecordedAtUtc;
                return Finding(IntegrityMismatchKind.Chain, DateOnly.FromDateTime(at), employee.Value, verification.BrokenAtSeq);
            }

            if (page.FirstOrDefault(static entry => !ColumnsMatch(entry)) is { } changed)
            {
                return Finding(IntegrityMismatchKind.Chain, DateOnly.FromDateTime(changed.RecordedAtUtc), employee.Value, changed.Seq);
            }

            if (last)
            {
                return null;
            }

            after = page[^1].Seq;
            previous = page[^1].EntryHash;
        }
    }

    [LoggerMessage(EventId = 1514, Level = LogLevel.Information, Message = "The weekly rotation of slot {Slot} verified again {Days} anchored days and {Chains} chains.")]
    private static partial void LogRotated(ILogger logger, int slot, int days, int chains);

    [LoggerMessage(EventId = 1515, Level = LogLevel.Critical, Message = "VerifyIntegrityJob found a discrepancy of kind {Kind} in a chain on {Date}, a day that is not verified yet (alert P1, RNF-026).")]
    private static partial void LogUnverified(ILogger logger, string date, IntegrityMismatchKind kind);
}
