using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// The order of the punches of a workday (RN-021): by time in force, then by the rank of the type (<c>ClockIn</c> = 0 &lt; <c>BreakEnd</c> = 1 &lt;
/// <c>BreakStart</c> = 2 &lt; <c>ClockOut</c> = 3), then by <c>ServerReceivedAt</c>, then by <c>PunchId</c>. It is total over punches with distinct ids,
/// so the result never depends on the order in which the punches arrived (INV-02) and is the same on the server and on every recalculation.
/// </summary>
internal sealed class PunchOrder : IComparer<WorkdayPunch>
{
    /// <summary>The only instance: the order has no state.</summary>
    public static readonly PunchOrder Instance = new();

    private PunchOrder()
    {
    }

    /// <summary>
    /// The rank of a type at the same time (RN-021): an entry opens before anything else, a break ends before another starts, and an exit closes last.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The type is not one of the four of 06 ENT-Punch.</exception>
    public static int Rank(PunchTypeCode type) => type switch
    {
        PunchTypeCode.ClockIn => 0,
        PunchTypeCode.BreakEnd => 1,
        PunchTypeCode.BreakStart => 2,
        PunchTypeCode.ClockOut => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A punch is ClockIn, BreakEnd, BreakStart or ClockOut."),
    };

    /// <inheritdoc/>
    /// <remarks>
    /// The last key compares the ids as <see cref="Guid.CompareTo(Guid)"/> does: by their bytes in the order of their text form, which for the UUIDv7 of
    /// the punches is the order in which they were created. Only the engine orders, so the order of SQL Server for <c>uniqueidentifier</c> does not matter.
    /// </remarks>
    public int Compare(WorkdayPunch? x, WorkdayPunch? y)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);

        var byTime = x.At.CompareTo(y.At);
        if (byTime != 0)
        {
            return byTime;
        }

        var byRank = Rank(x.Type).CompareTo(Rank(y.Type));
        if (byRank != 0)
        {
            return byRank;
        }

        var byReceipt = x.ServerReceivedAt.CompareTo(y.ServerReceivedAt);
        return byReceipt != 0 ? byReceipt : x.PunchId.CompareTo(y.PunchId);
    }
}
