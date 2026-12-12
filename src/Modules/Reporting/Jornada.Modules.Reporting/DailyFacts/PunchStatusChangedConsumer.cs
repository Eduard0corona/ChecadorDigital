using Jornada.Application;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// Rewrites the daily facts of the days whose punches changed status (<see cref="WorkdayInputsChangedV1"/> with <see cref="WorkdayInputsChange.PunchStatusChanged"/>
/// or <see cref="WorkdayInputsChange.CorrectionApplied"/>; 04 §2.2 MET-041, 04 §2.7; BLK-F1-032 part 32b-3), so the counts of the punches by their status
/// follow the source although the workday does not change: Attendance publishes <c>WorkdayRecalculatedV1</c> only when the workday changes, and
/// <c>att.WorkdayRecord.SegmentsJson</c> keeps the status of the paired punches only, so the status of a punch out of sequence (P-4, RN-022) or of a loose
/// exit (<c>MissingPunch(ClockIn)</c>) changes without a new workday. Without this, a punch "en revisión" would read as valid on the fact, or the other way
/// round (RN-030, D18), until the nightly sweep, and for ever past its eight dates.
/// </summary>
/// <remarks>
/// <para>
/// The punch recorded is not read here: its id is not yet in the workdays of Attendance (it reaches the fact with the recalculation that adds it, which
/// always changes the workday). Every date of the event is rewritten as its attendance and its punches are now, as the consumer of the recalculation does:
/// a late or repeated delivery leaves the rows as the sources are (05 §9.1), and both consumers lock the rows before reading them.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the counts come from TimeTracking at the moment of the delivery, which runs after the change of status committed (the event leaves in its
/// transaction); the ids of each date are those of the workdays of Attendance at that moment, the same whether or not the recalculation of the change ran.
/// </para>
/// </remarks>
internal sealed class PunchStatusChangedConsumer(ReportingDbContext context, IAttendanceQueries attendance, ITimeTrackingQueries timeTracking, IClock clock)
    : IIntegrationEventConsumer<WorkdayInputsChangedV1>
{
    /// <summary>Whether the event of <paramref name="reason"/> may change the status of a punch already in a workday (the only ones this consumer reads).</summary>
    /// <param name="reason">Why the inputs changed.</param>
    public static bool Rewrites(WorkdayInputsChange reason) => reason is WorkdayInputsChange.PunchStatusChanged or WorkdayInputsChange.CorrectionApplied;

    public async Task HandleAsync(WorkdayInputsChangedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (!Rewrites(integrationEvent.Reason) || integrationEvent.To < integrationEvent.From)
        {
            return;
        }

        var dates = new DateInterval(integrationEvent.From, integrationEvent.To);
        var nowUtc = DailyFactWriter.Utc(clock.GetCurrentInstant());
        await DailyFactWriter.RewriteAsync(context, attendance, timeTracking, integrationEvent.EmployeeId, dates, nowUtc, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
