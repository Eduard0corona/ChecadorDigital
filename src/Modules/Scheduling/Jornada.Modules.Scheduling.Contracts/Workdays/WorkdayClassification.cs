using NodaTime;

namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>The classification of a workday by art. 60 (RN-045): its kind and the real time it counted, all of it and the part in the night window.</summary>
/// <param name="Type">Day, night or mixed.</param>
/// <param name="Worked">|I|: the real time of the intervals (differences of UTC instants, RN-003).</param>
/// <param name="Night">N: the real time of the intervals whose local hour is in the night window.</param>
public sealed record WorkdayClassification(WorkdayType Type, Duration Worked, Duration Night)
{
    /// <summary>D = |I| − N: the real time outside the night window.</summary>
    public Duration Daytime => Worked - Night;
}
