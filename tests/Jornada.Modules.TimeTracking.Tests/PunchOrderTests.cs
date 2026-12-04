using Jornada.Modules.TimeTracking.Domain;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>RN-021: the order of the punches of a worker, with its ties.</summary>
public sealed class PunchOrderTests
{
    private static readonly Instant Nine = Instant.FromUtc(2026, 12, 4, 15, 0);

    private static readonly Guid First = Guid.Parse("00000000-0000-7000-8000-000000000001");

    private static readonly Guid Second = Guid.Parse("00000000-0000-7000-8000-000000000002");

    [Fact]
    public void The_effective_time_comes_first()
    {
        var earlier = new PunchOrderKey(Nine, PunchType.ClockOut, Nine, Second);
        var later = new PunchOrderKey(Nine + Duration.FromSeconds(1), PunchType.ClockIn, Nine, First);

        PunchOrder.Instance.Compare(earlier, later).ShouldBeLessThan(0);
        PunchOrder.Instance.Compare(later, earlier).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void At_the_same_time_the_type_breaks_the_tie_entry_end_of_break_start_of_break_exit()
    {
        var keys = new[] { PunchType.ClockOut, PunchType.BreakStart, PunchType.ClockIn, PunchType.BreakEnd }
            .Select(type => new PunchOrderKey(Nine, type, Nine, First))
            .ToList();

        keys.Sort(PunchOrder.Instance);

        keys.Select(key => key.Type).ShouldBe([PunchType.ClockIn, PunchType.BreakEnd, PunchType.BreakStart, PunchType.ClockOut]);
    }

    [Fact]
    public void The_type_breaks_the_tie_before_the_receipt_by_the_server()
    {
        // An entry captured offline that synchronises late, at the same effective time as an exit received before it: the entry still comes first, or
        // RN-022 would see an exit with no entry.
        var exitReceivedFirst = new PunchOrderKey(Nine, PunchType.ClockOut, Nine, First);
        var entryReceivedLater = new PunchOrderKey(Nine, PunchType.ClockIn, Nine + Duration.FromHours(2), Second);

        PunchOrder.Instance.Compare(entryReceivedLater, exitReceivedFirst).ShouldBeLessThan(0);
        PunchOrder.Instance.Compare(exitReceivedFirst, entryReceivedLater).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Then_the_receipt_by_the_server_and_last_the_id()
    {
        var received = new PunchOrderKey(Nine, PunchType.ClockIn, Nine, Second);
        var receivedLater = new PunchOrderKey(Nine, PunchType.ClockIn, Nine + Duration.FromMilliseconds(1), First);
        var sameReceipt = new PunchOrderKey(Nine, PunchType.ClockIn, Nine, First);

        PunchOrder.Instance.Compare(received, receivedLater).ShouldBeLessThan(0);
        PunchOrder.Instance.Compare(sameReceipt, received).ShouldBeLessThan(0);
        PunchOrder.Instance.Compare(received, received).ShouldBe(0);
    }
}
