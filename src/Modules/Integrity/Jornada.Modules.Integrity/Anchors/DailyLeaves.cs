using Jornada.Modules.Integrity.Persistence;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The leaves of a UTC day of the tenant of the scope (05 §5.6, <c>jornada-anchor/v1</c>): for each worker under each employer, its last entry of
/// <c>integ.LedgerEntry</c> recorded that day. <see cref="AnchorDailyRootsJob"/> anchors them and <see cref="VerifyIntegrityJob"/> recomputes them, with
/// the same query.
/// </summary>
internal static class DailyLeaves
{
    /// <summary>
    /// The leaves of <paramref name="day"/> by employer, each list in the order of the leaves file. One range of <c>IX_LedgerEntry_TenantId_RecordedAtUtc</c>,
    /// which includes the four columns it reads; only the last entry of each pair is kept in memory.
    /// </summary>
    /// <param name="context">The context of the module, in the scope of the tenant.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<IReadOnlyList<(Guid Employer, IReadOnlyList<AnchorLeafV1> Leaves)>> ReadAsync(
        IntegrityDbContext context, DateOnly day, CancellationToken cancellationToken) => ReadAsync(context, day, employer: null, cancellationToken);

    /// <summary>
    /// The leaves of <paramref name="day"/> under one employer, in the order of its leaves file, or none: the same query as <see cref="ReadAsync(IntegrityDbContext, DateOnly, CancellationToken)"/>
    /// bounded to the employer, for the proof of inclusion of a worker (07 API-Integrity, part 15f-2).
    /// </summary>
    /// <param name="context">The context of the module, in the scope of the tenant.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="employer">The employer.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static async Task<IReadOnlyList<AnchorLeafV1>> ReadAsync(IntegrityDbContext context, DateOnly day, Guid employer, CancellationToken cancellationToken)
    {
        var employers = await ReadAsync(context, day, (Guid?)employer, cancellationToken).ConfigureAwait(false);
        return employers.Count == 0 ? [] : employers[0].Leaves;
    }

    private static async Task<IReadOnlyList<(Guid Employer, IReadOnlyList<AnchorLeafV1> Leaves)>> ReadAsync(
        IntegrityDbContext context, DateOnly day, Guid? employer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var start = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var lasts = new Dictionary<(Guid Employer, Guid Employee), (long Seq, byte[] EntryHash)>();
        var range = context.LedgerEntries.AsNoTracking().Where(entry => entry.RecordedAtUtc >= start && entry.RecordedAtUtc < end);
        if (employer is { } only)
        {
            range = range.Where(entry => entry.EmployerId == only);
        }

        var entries = range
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
}
