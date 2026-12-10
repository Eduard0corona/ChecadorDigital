using Jornada.Application;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// Rebuilds the daily fact of the date whose workdays were recalculated (05 §11.1, 06 ENT-DailyEmployeeFact; BLK-F1-017 part 17f-2). The event is thin: the
/// consumer reads the attendance of the date again (<see cref="IAttendanceQueries"/>) and the punches of the date by their status
/// (<see cref="ITimeTrackingQueries.CountPunchesByDateAsync"/>, BLK-F1-032 part 32b-3), so a late or repeated delivery leaves the row as the source is now
/// (05 §9.1: at least once and without a global order).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A date of a worker placed on it writes its row: a new row with <c>FactVersion</c> 1, and an existing one takes the next version and the instant only
/// when some measure changes, so a delivery that changes nothing writes nothing.</item>
/// <item>A date without labour relation or adscription in force deletes its row (04 §2.2: the fact covers the dates of a relation in force).</item>
/// <item>It reads the row with <c>UPDLOCK, HOLDLOCK</c> before the attendance, inside the transaction of the delivery (the one of the inbox,
/// <see cref="DailyFactWriter.ReadForUpdateAsync"/>): a second delivery of the date waits for the first to commit and then reads the row and the attendance
/// of that moment, so a delivery that read an older attendance never writes it over a newer one, even when the newer one changes nothing. If they still
/// collide on the key or on <c>FactVersion</c>, its token of concurrency, the one that loses rolls back and is delivered again.</item>
/// </list>
/// <c>SUPUESTO:</c> the version of the row grows only when some measure changes, not on each delivery (04 §2.7 says that it grows with each rewrite, and a
/// delivery that changes nothing does not rewrite it).
/// </remarks>
internal sealed class WorkdayRecalculatedConsumer(ReportingDbContext context, IAttendanceQueries attendance, ITimeTrackingQueries timeTracking, IClock clock)
    : IIntegrationEventConsumer<WorkdayRecalculatedV1>
{
    public async Task HandleAsync(WorkdayRecalculatedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);

        var employee = integrationEvent.EmployeeId;
        var date = integrationEvent.WorkdayDate;
        var key = date.ToDateOnly();

        // The row first, locked until the delivery commits, then the attendance and its punches: another delivery of the date waits here, and then reads
        // what this one left and the attendance of its moment.
        var dates = new DateInterval(date, date);
        var facts = await DailyFactWriter.ReadForUpdateAsync(context, employee, dates, cancellationToken).ConfigureAwait(false);
        var days = await attendance.GetAttendanceDaysAsync(employee, dates, cancellationToken).ConfigureAwait(false);
        var punches = await DailyFactWriter.CountPunchesAsync(timeTracking, employee, days, cancellationToken).ConfigureAwait(false);
        var nowUtc = DailyFactWriter.Utc(clock.GetCurrentInstant());
        DailyFactWriter.Write(context, facts.GetValueOrDefault(key), employee, date, days is [var day] ? day : null, punches.GetValueOrDefault(date), nowUtc);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
