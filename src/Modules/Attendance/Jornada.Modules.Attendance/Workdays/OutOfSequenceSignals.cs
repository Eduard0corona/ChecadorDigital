using System.Text.Json;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The punches the recalculation sends to review because RN-022 leaves them out of sequence (BLK-F1-018 part 18e; RN-022, D18): Attendance pairs the
/// punches in force in the order of their time (RN-024), so it can find out of sequence a punch that was in sequence when it was recorded (the late exit
/// of RN-005, or a punch after another one that arrived later). For each one it sends <c>AddRiskSignalV1</c> (<c>OutOfSequence</c>, <c>Medium</c>) to
/// TimeTracking, which adds the signal beside the punch and sends it "en revisión" (RN-180); the punch is never touched.
/// </summary>
/// <remarks>
/// <para>A punch is sent once, when a workday of the date reports it for the first time: the anomalies the stored rows of the date already keep in
/// <c>SegmentsJson</c> were sent with them (the outbox commits with the rows). So a punch that a reviewer validated is not sent again by each recalculation,
/// and the command is idempotent anyway (a punch keeps one signal of each code).</para>
/// <para><c>SUPUESTO:</c> the punches TimeTracking already marked out of sequence when they were recorded are sent too: Attendance does not read the
/// signals of a punch, and the command adds nothing to a punch that already has the signal.</para>
/// </remarks>
internal static class OutOfSequenceSignals
{
    /// <summary>The punches out of sequence that <paramref name="rows"/> keep in the anomalies of their <c>SegmentsJson</c> (<see cref="WorkdayRecords"/>).</summary>
    /// <param name="rows">The stored rows of the date, before the recalculation writes them.</param>
    public static IReadOnlySet<Guid> Reported(IEnumerable<WorkdayRecord> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var reported = new HashSet<Guid>();
        foreach (var row in rows)
        {
            using var segments = JsonDocument.Parse(row.SegmentsJson);
            if (!segments.RootElement.TryGetProperty("anomalies", out var anomalies))
            {
                continue;
            }

            foreach (var anomaly in anomalies.EnumerateArray())
            {
                if (anomaly.GetProperty("code").ValueEquals(nameof(OutOfSequence)))
                {
                    reported.Add(anomaly.GetProperty("punchId").GetGuid());
                }
            }
        }

        return reported;
    }

    /// <summary>
    /// The commands for the punches out of sequence of <paramref name="calculated"/> that <paramref name="reported"/> does not have yet, once each and in
    /// the order of the workdays.
    /// </summary>
    /// <param name="calculated">The workdays of the date the engine calculated.</param>
    /// <param name="reported">The punches the stored rows of the date already reported (<see cref="Reported"/>).</param>
    public static IReadOnlyList<AddRiskSignalV1> ToSend(IEnumerable<WorkdayResult> calculated, IReadOnlySet<Guid> reported)
    {
        ArgumentNullException.ThrowIfNull(calculated);
        ArgumentNullException.ThrowIfNull(reported);
        return
        [
            .. calculated
                .SelectMany(static workday => workday.Anomalies.OfType<OutOfSequence>())
                .Select(static anomaly => anomaly.PunchId)
                .Where(punch => !reported.Contains(punch))
                .Distinct()
                .Select(static punch => new AddRiskSignalV1(punch, SignalCode.OutOfSequence, SignalSeverityCode.Medium)),
        ];
    }
}
