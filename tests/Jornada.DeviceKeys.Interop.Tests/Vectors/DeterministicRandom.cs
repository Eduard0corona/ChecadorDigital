namespace Jornada.DeviceKeys.Interop.Tests.Vectors;

/// <summary>
/// SplitMix64 generator with a fixed algorithm, so the synthetic vectors regenerate with the same envelopes on every
/// .NET version (System.Random does not promise a stable sequence for a given seed). It produces fictitious test data
/// only; it is never used for keys, nonces or signatures.
/// </summary>
public sealed class DeterministicRandom
{
    private ulong state;

    public DeterministicRandom(ulong seed) => state = seed;

    /// <summary>Next 64 random bits.</summary>
    public ulong NextUInt64()
    {
        state += 0x9E3779B97F4A7C15UL;
        var z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Integer in [<paramref name="minInclusive"/>, <paramref name="maxExclusive"/>).</summary>
    public int Next(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), "The upper bound must be greater than the lower bound.");
        }

        return minInclusive + (int)(NextUInt64() % (ulong)(maxExclusive - minInclusive));
    }

    /// <summary>True with the given probability in percent.</summary>
    public bool Chance(int percent) => Next(0, 100) < percent;

    /// <summary>Picks one element.</summary>
    public T Pick<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items[Next(0, items.Count)];
    }

    /// <summary>Fills a new array with random bytes.</summary>
    public byte[] NextBytes(int count)
    {
        var bytes = new byte[count];
        for (var i = 0; i < count; i += 8)
        {
            var value = NextUInt64();
            for (var j = 0; j < 8 && i + j < count; j++)
            {
                bytes[i + j] = (byte)(value >> (8 * j));
            }
        }

        return bytes;
    }
}
