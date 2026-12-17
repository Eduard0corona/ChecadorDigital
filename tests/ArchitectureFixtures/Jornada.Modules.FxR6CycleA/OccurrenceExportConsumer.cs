using Jornada.Modules.FxR6CycleB.Contracts.Queries;

namespace Jornada.Modules.FxR6CycleA;

/// <summary>
/// Calls a method of <see cref="IFxR6CycleBOccurrences"/> that the narrowed port does not allow (<c>Export</c>) from the body of an async method, from a
/// lambda and as a method group, besides one that it allows (<c>Find</c>): only the first is a violation, in each of the three.
/// </summary>
internal sealed class OccurrenceExportConsumer(IFxR6CycleBOccurrences occurrences)
{
    public async Task<int> ExportOpenAsync(int limit)
    {
        await Task.Yield();
        var open = 0;
        foreach (var occurrence in occurrences.Export(limit))
        {
            if (occurrences.Find(occurrence))
            {
                open++;
            }
        }

        return open;
    }

    public IEnumerable<int> ExportSizes(IEnumerable<int> limits) => limits.Select(limit => occurrences.Export(limit).Count);

    public Func<int, IReadOnlyList<Guid>> ExportLater() => occurrences.Export;
}
