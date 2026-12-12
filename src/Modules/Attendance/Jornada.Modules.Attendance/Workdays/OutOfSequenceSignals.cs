using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The punches the recalculation sends to review because RN-022 leaves them out of sequence (BLK-F1-018 part 18e; RN-022, D18): Attendance pairs the
/// punches in force in the order of their time (RN-024), so it can find out of sequence a punch that was in sequence when it was recorded (the late exit
/// of RN-005, or a punch after another one that arrived later). For each one it sends <c>AddRiskSignalV1</c> (<c>OutOfSequence</c>, <c>Medium</c>) to
/// TimeTracking, which adds the signal beside the punch and sends it "en revisión" (RN-180); the punch is never touched.
/// </summary>
/// <remarks>
/// <para>Each recalculation of the date sends every punch out of sequence of its workdays, whether its rows changed or not. TimeTracking adds the signal
/// once (a punch keeps one signal of each code, part 18a), and after that the command changes nothing: a punch that a reviewer validated stays validated
/// (RN-180), and a row written before part 18e, whose anomaly never sent the command, sends it with the next recalculation of its date. Attendance does
/// not infer from its rows what was sent.</para>
/// <para><c>SUPUESTO:</c> the punches TimeTracking already marked out of sequence when they were recorded are sent too: Attendance does not read the
/// signals of a punch, and the command adds nothing to a punch that already has the signal.</para>
/// </remarks>
internal static class OutOfSequenceSignals
{
    /// <summary>The commands for the punches out of sequence of <paramref name="calculated"/>, once each and in the order of the workdays.</summary>
    /// <param name="calculated">The workdays of the date the engine calculated.</param>
    public static IReadOnlyList<AddRiskSignalV1> ToSend(IEnumerable<WorkdayResult> calculated)
    {
        ArgumentNullException.ThrowIfNull(calculated);
        return
        [
            .. calculated
                .SelectMany(static workday => workday.Anomalies.OfType<OutOfSequence>())
                .Select(static anomaly => anomaly.PunchId)
                .Distinct()
                .Select(static punch => new AddRiskSignalV1(punch, SignalCode.OutOfSequence, SignalSeverityCode.Medium)),
        ];
    }
}
