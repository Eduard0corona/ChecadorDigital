using Jornada.Modules.Attendance.Domain.Workdays;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Attendance.Tests.Workdays;

public sealed class IntervalSetTests
{
    [Fact]
    public void An_interval_open_at_one_end_is_not_time_the_engine_can_count()
    {
        var at = Instant.FromUtc(2027, 1, 11, 9, 0);

        Should.Throw<ArgumentException>(() => IntervalSet.Of([new Interval(at, null)]));
        Should.Throw<ArgumentException>(() => IntervalSet.Of([new Interval(null, at)]));
    }
}
