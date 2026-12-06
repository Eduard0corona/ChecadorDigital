using Jornada.Application;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>
/// Rebuilds the daily fact of the date whose workdays were recalculated (05 §11.1, 06 ENT-DailyEmployeeFact; BLK-F1-017 part 17f-2). The event is thin: the
/// consumer reads the attendance of the date again (<see cref="IAttendanceQueries"/>), so a late or repeated delivery leaves the row as the source is now
/// (05 §9.1: at least once and without a global order).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A date of a worker placed on it writes its row: a new row with <c>FactVersion</c> 1, and an existing one takes the next version and the instant only
/// when some measure changes, so a delivery that changes nothing writes nothing.</item>
/// <item>A date without labour relation or adscription in force deletes its row (04 §2.2: the fact covers the dates of a relation in force).</item>
/// <item>Two deliveries of the same date at once collide on the key or on <c>FactVersion</c>, its token of concurrency; the one that loses rolls back and
/// is delivered again, and then reads the row the other wrote. It reads the row before the attendance, so a delivery that read an older attendance never
/// writes it over the row of a newer one.</item>
/// </list>
/// <c>SUPUESTO:</c> the version of the row grows only when some measure changes, not on each delivery (04 §2.7 says that it grows with each rewrite, and a
/// delivery that changes nothing does not rewrite it).
/// </remarks>
internal sealed class WorkdayRecalculatedConsumer(ReportingDbContext context, IAttendanceQueries attendance, IClock clock)
    : IIntegrationEventConsumer<WorkdayRecalculatedV1>
{
    public async Task HandleAsync(WorkdayRecalculatedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);

        var employee = integrationEvent.EmployeeId;
        var date = integrationEvent.WorkdayDate;
        var key = date.ToDateOnly();

        // The row first, then the attendance: a recalculation that commits after this read of the row and is delivered first leaves the row at another
        // version, so this delivery collides instead of writing an older attendance over it.
        var fact = await context.DailyEmployeeFacts
            .SingleOrDefaultAsync(row => row.EmployeeId == employee && row.WorkdayDate == key, cancellationToken)
            .ConfigureAwait(false);
        var days = await attendance.GetAttendanceDaysAsync(employee, new DateInterval(date, date), cancellationToken).ConfigureAwait(false);
        var now = Utc(clock.GetCurrentInstant());

        if (days is not [var day])
        {
            if (fact is not null)
            {
                context.DailyEmployeeFacts.Remove(fact);
            }
        }
        else if (fact is null)
        {
            fact = new DailyEmployeeFact { EmployeeId = employee, WorkdayDate = key, FactVersion = 1, UpdatedAtUtc = now };
            DailyFactProjection.Apply(fact, day);
            context.DailyEmployeeFacts.Add(fact);
        }
        else
        {
            DailyFactProjection.Apply(fact, day);
            context.ChangeTracker.DetectChanges();
            if (context.Entry(fact).State == EntityState.Modified)
            {
                fact.FactVersion++;
                fact.UpdatedAtUtc = now;
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // datetime2(3): the instant to the millisecond, so the row keeps what the consumer wrote.
    private static DateTime Utc(Instant at)
    {
        var utc = at.ToDateTimeUtc();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }
}
