using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>Operations on ordered lists of closed-open intervals without overlaps; empty pieces are dropped.</summary>
internal static class IntervalSets
{
    /// <summary>The parts of each interval inside <paramref name="window"/>.</summary>
    public static List<Interval> Intersect(IEnumerable<Interval> set, Interval window) =>
        [.. set
            .Select(interval => (Start: Latest(interval.Start, window.Start), End: Earliest(interval.End, window.End)))
            .Where(static piece => piece.Start < piece.End)
            .Select(static piece => new Interval(piece.Start, piece.End))];

    /// <summary>The first <paramref name="length"/> of real time of the set, or all of it when it is shorter.</summary>
    public static List<Interval> TakeFirst(IEnumerable<Interval> set, Duration length)
    {
        List<Interval> taken = [];
        var left = length;
        foreach (var interval in set)
        {
            if (left <= Duration.Zero)
            {
                break;
            }

            var end = interval.Duration <= left ? interval.End : interval.Start + left;
            taken.Add(new Interval(interval.Start, end));
            left -= end - interval.Start;
        }

        return taken;
    }

    /// <summary>The set without the parts covered by <paramref name="removed"/>.</summary>
    public static List<Interval> Subtract(IEnumerable<Interval> set, IReadOnlyCollection<Interval> removed)
    {
        List<Interval> result = [];
        foreach (var interval in set)
        {
            List<Interval> pieces = [interval];
            foreach (var cut in removed)
            {
                pieces = [.. pieces.SelectMany(piece => Without(piece, cut))];
            }

            result.AddRange(pieces);
        }

        return result;
    }

    private static IEnumerable<Interval> Without(Interval piece, Interval cut)
    {
        if (cut.End <= piece.Start || cut.Start >= piece.End)
        {
            yield return piece;
            yield break;
        }

        if (piece.Start < cut.Start)
        {
            yield return new Interval(piece.Start, cut.Start);
        }

        if (cut.End < piece.End)
        {
            yield return new Interval(cut.End, piece.End);
        }
    }

    private static Instant Earliest(Instant first, Instant second) => first < second ? first : second;

    private static Instant Latest(Instant first, Instant second) => first > second ? first : second;
}
