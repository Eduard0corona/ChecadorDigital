using Jornada.Modules.FxR6CycleB.Contracts.Queries;

namespace Jornada.Modules.FxR6CycleA;

/// <summary>
/// Calls only the methods of <see cref="IFxR6CycleBOccurrences"/> that the narrowed port allows, directly, from the body of an async method, from a lambda
/// and as a method group (the clean case).
/// </summary>
internal sealed class OccurrencePortConsumer(IFxR6CycleBOccurrences occurrences)
{
    public int CountOpen(int limit) => occurrences.List(limit).Count(occurrences.Find);

    public int CountOpenOf(int limit) => occurrences.List(limit).Count(occurrence => occurrences.Find(occurrence));

    public async Task<bool> FindLaterAsync(Guid occurrence)
    {
        await Task.Yield();
        return occurrences.Find(occurrence);
    }
}
