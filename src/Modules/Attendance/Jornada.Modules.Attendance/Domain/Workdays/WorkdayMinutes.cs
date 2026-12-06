using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// Minutes of a concept (03 §0.1, RN-029): durations are kept exact inside the engine, and "minutes" = <c>floor(seconds / 60)</c> applied once to the
/// total of each concept, never to each punch or segment (INV-06). No rounding: the only rounding of <c>W_d</c> is that of the payroll layout (RN-029),
/// outside the engine.
/// </summary>
internal static class WorkdayMinutes
{
    /// <summary>The whole minutes of a duration that is not negative.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The duration is negative.</exception>
    public static int Of(Duration duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, Duration.Zero);
        return checked((int)(duration.BclCompatibleTicks / NodaConstants.TicksPerMinute));
    }
}
