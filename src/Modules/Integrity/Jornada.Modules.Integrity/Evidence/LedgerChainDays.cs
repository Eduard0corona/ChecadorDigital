using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Integrity.Evidence;

/// <summary>
/// The days of the entries of <c>integ.LedgerEntry</c> for <see cref="EvidencePlanner"/>, in the tenant of the scope (row-level security and the filter of
/// the context). Narrow reads: the worker, the <c>seq</c> and the <c>recordedAt</c> of each entry, never its bytes.
/// </summary>
/// <param name="context">The context of the module.</param>
internal sealed class LedgerChainDays(IntegrityDbContext context) : IChainDays
{
    /// <summary>The most workers of one query (<c>IN</c>); the planner sends at most a page, <see cref="Contracts.Evidence.IIntegrityEvidence.MaxChains"/>.</summary>
    private const int MaxWorkersPerQuery = 200;

    /// <inheritdoc />
    /// <remarks>
    /// The workers and the <c>seq</c> asked in one query on the key of the table (<c>TenantId, EmployeeId, Seq</c>): it reads the entries of every worker
    /// with any of the <c>seq</c> and keeps the pairs asked. Few <c>seq</c> per worker (the entry before each segment, the referenced ones), so the rows it
    /// reads of more are few too.
    /// </remarks>
    public async Task<IReadOnlyDictionary<(EmployeeId Employee, long Seq), DateOnly>> DaysOfAsync(
        IReadOnlyCollection<(EmployeeId Employee, long Seq)> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var wanted = entries.ToHashSet();
        var days = new Dictionary<(EmployeeId Employee, long Seq), DateOnly>();
        foreach (var chunk in wanted.Select(static entry => entry.Employee).Distinct().Chunk(MaxWorkersPerQuery))
        {
            EmployeeId[] employees = [.. chunk];
            long[] seqs = [.. wanted.Where(entry => chunk.Contains(entry.Employee)).Select(static entry => entry.Seq).Distinct()];
            var rows = await context.LedgerEntries.AsNoTracking()
                .Where(entry => employees.Contains(entry.EmployeeId) && seqs.Contains(entry.Seq))
                .Select(static entry => new { entry.EmployeeId, entry.Seq, entry.RecordedAtUtc })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var row in rows.Where(row => wanted.Contains((row.EmployeeId, row.Seq))))
            {
                days[(row.EmployeeId, row.Seq)] = DateOnly.FromDateTime(row.RecordedAtUtc);
            }
        }

        return days;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The days asked are grouped into ranges of consecutive days, and each range is one query on <c>IX_LedgerEntry_TenantId_RecordedAtUtc</c> (which
    /// includes the worker and the <c>seq</c>) for the workers that asked for any day of it: the period of a page of workers is one query.
    /// </remarks>
    public async Task<IReadOnlyDictionary<(EmployeeId Employee, DateOnly Day), IReadOnlyList<long>>> EntriesOfAsync(
        IReadOnlyCollection<(EmployeeId Employee, DateOnly Day)> days, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(days);
        var wanted = days.ToHashSet();
        var found = new Dictionary<(EmployeeId Employee, DateOnly Day), List<long>>();
        foreach (var (first, last) in Ranges(wanted.Select(static day => day.Day)))
        {
            var start = first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var end = last.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var workers = wanted.Where(day => first <= day.Day && day.Day <= last).Select(static day => day.Employee).Distinct();
            foreach (var chunk in workers.Chunk(MaxWorkersPerQuery))
            {
                EmployeeId[] employees = [.. chunk];
                var rows = await context.LedgerEntries.AsNoTracking()
                    .Where(entry => employees.Contains(entry.EmployeeId) && entry.RecordedAtUtc >= start && entry.RecordedAtUtc < end)
                    .Select(static entry => new { entry.EmployeeId, entry.Seq, entry.RecordedAtUtc })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var row in rows)
                {
                    var key = (row.EmployeeId, DateOnly.FromDateTime(row.RecordedAtUtc));
                    if (wanted.Contains(key))
                    {
                        if (!found.TryGetValue(key, out var seqs))
                        {
                            found[key] = seqs = [];
                        }

                        seqs.Add(row.Seq);
                    }
                }
            }
        }

        return found.ToDictionary(static pair => pair.Key, static pair => (IReadOnlyList<long>)[.. pair.Value.Order()]);
    }

    // The days as ranges of consecutive days, ascending.
    private static List<(DateOnly First, DateOnly Last)> Ranges(IEnumerable<DateOnly> days)
    {
        List<(DateOnly First, DateOnly Last)> ranges = [];
        foreach (var day in days.Distinct().Order())
        {
            if (ranges.Count > 0 && ranges[^1].Last.AddDays(1) == day)
            {
                ranges[^1] = (ranges[^1].First, day);
            }
            else
            {
                ranges.Add((day, day));
            }
        }

        return ranges;
    }
}
