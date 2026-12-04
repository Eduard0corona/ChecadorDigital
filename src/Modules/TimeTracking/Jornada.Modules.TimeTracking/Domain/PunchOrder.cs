using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>What RN-021 orders a punch by: its time in force, its type, when the server received it and its id.</summary>
/// <param name="EffectiveAt">The time in force: the trusted time, or the one a correction accepted (RN-162).</param>
/// <param name="Type">Its type, by its rank (<see cref="PunchType"/>).</param>
/// <param name="ReceivedAt">When the server received it (<c>ServerReceivedAt</c>).</param>
/// <param name="PunchId">Its id: the last tie-break, so two punches never tie.</param>
internal readonly record struct PunchOrderKey(Instant EffectiveAt, PunchType Type, Instant ReceivedAt, Guid PunchId);

/// <summary>
/// RN-021: the order of the punches of a workday, deterministic and the same on the server and in a recalculation. Ids compare as
/// <see cref="Guid.CompareTo(Guid)"/> does, the order of their text, never the order of a <c>uniqueidentifier</c> in SQL Server: whoever orders the
/// punches orders them with this comparer, after reading them.
/// </summary>
internal sealed class PunchOrder : IComparer<PunchOrderKey>
{
    /// <summary>The only instance: the order has no state.</summary>
    public static PunchOrder Instance { get; } = new();

    private PunchOrder()
    {
    }

    /// <inheritdoc />
    public int Compare(PunchOrderKey x, PunchOrderKey y)
    {
        var byTime = x.EffectiveAt.CompareTo(y.EffectiveAt);
        if (byTime != 0)
        {
            return byTime;
        }

        var byType = ((int)x.Type).CompareTo((int)y.Type);
        if (byType != 0)
        {
            return byType;
        }

        var byReceipt = x.ReceivedAt.CompareTo(y.ReceivedAt);
        return byReceipt != 0 ? byReceipt : x.PunchId.CompareTo(y.PunchId);
    }
}
