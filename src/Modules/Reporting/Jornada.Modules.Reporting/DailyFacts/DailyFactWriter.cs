using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>What <see cref="DailyFactWriter.Write"/> did with the row of a date.</summary>
internal enum DailyFactChange
{
    /// <summary>Nothing: the row already says what the attendance says, or the date has neither row nor attendance.</summary>
    None,

    /// <summary>A new row, with <c>FactVersion</c> 1.</summary>
    Added,

    /// <summary>The row took the next version and the instant, because some measure changed.</summary>
    Changed,

    /// <summary>The row went away: the date has no labour relation or adscription in force.</summary>
    Removed,
}

/// <summary>
/// Writes into the context the daily fact of a date from its attendance and the punches of the date (BLK-F1-017 parts 17f-2 and 17f-3, BLK-F1-032 part
/// 32b-3), for the consumer of <c>WorkdayRecalculatedV1</c> and for the nightly reconciliation alike: a date of a worker placed on it has its row, new with
/// <c>FactVersion</c> 1 or the existing one with the next version and the instant only when some measure changes; a date without relation or adscription
/// in force has none.
/// </summary>
internal static class DailyFactWriter
{
    /// <summary>
    /// Reads the rows of the worker on <paramref name="dates"/> with <c>UPDLOCK, HOLDLOCK</c>, inside the open transaction of the caller (the one of the
    /// inbox for a delivery, the one of each worker for the reconciliation): another writer of these dates waits for that transaction to end and then reads
    /// the row and the attendance of that moment, even when this one writes nothing. A date without row keeps its key range locked, so two first writes of
    /// the date wait for each other too (05 §9.1). <c>FactVersion</c> stays as the second guard.
    /// </summary>
    /// <param name="context">The context of the tenant, joined to the open transaction.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The rows by date, tracked.</returns>
    /// <exception cref="InvalidOperationException">No transaction is open: the locks would end with the read.</exception>
    public static Task<Dictionary<DateOnly, DailyEmployeeFact>> ReadForUpdateAsync(
        ReportingDbContext context, EmployeeId employee, DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(dates);
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The rows of the daily fact are read for update only inside a transaction, which keeps their locks until it ends.");
        }

        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        return context.DailyEmployeeFacts
            .FromSql($"SELECT * FROM [rep].[DailyEmployeeFact] WITH (UPDLOCK, HOLDLOCK) WHERE [EmployeeId] = {employee.Value} AND [WorkdayDate] BETWEEN {first} AND {last}")
            .ToDictionaryAsync(static row => row.WorkdayDate, cancellationToken);
    }

    /// <summary>
    /// The punches of each date of <paramref name="days"/> by their status (04 §2.2, MET-041; BLK-F1-032 part 32b-3): the ids the calculation put on each
    /// date (<see cref="DailyFactProjection.PunchesOf"/>), counted by TimeTracking in one read. Read after the attendance, inside the same transaction.
    /// </summary>
    /// <param name="timeTracking">The queries of TimeTracking.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="days">The attendance of the dates.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The counts of every date of <paramref name="days"/>.</returns>
    public static async Task<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesAsync(
        ITimeTrackingQueries timeTracking, EmployeeId employee, IReadOnlyCollection<AttendanceDay> days, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeTracking);
        ArgumentNullException.ThrowIfNull(days);
        if (days.Count == 0)
        {
            return new Dictionary<LocalDate, PunchCounts>();
        }

        var punchesByDate = days.ToDictionary(static day => day.Date, DailyFactProjection.PunchesOf);
        return await timeTracking.CountPunchesByDateAsync(employee, punchesByDate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rewrites the rows of <paramref name="dates"/> of a worker as their attendance and the punches of each date say now (04 §2.7: the row as the source is
    /// now), for the consumers of the events (<see cref="WorkdayRecalculatedConsumer"/>, <see cref="PunchStatusChangedConsumer"/>): the rows first, locked
    /// until the delivery commits, then the attendance and its punches, so another delivery of one of these dates waits here and then reads what this one
    /// left and the sources of its moment. The caller saves.
    /// </summary>
    /// <param name="context">The context of the tenant.</param>
    /// <param name="attendance">The queries of Attendance.</param>
    /// <param name="timeTracking">The queries of TimeTracking.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="dates">The dates.</param>
    /// <param name="nowUtc">The instant of the write (<see cref="Utc"/>).</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public static async Task RewriteAsync(
        ReportingDbContext context,
        IAttendanceQueries attendance,
        ITimeTrackingQueries timeTracking,
        EmployeeId employee,
        DateInterval dates,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attendance);
        ArgumentNullException.ThrowIfNull(dates);
        var facts = await ReadForUpdateAsync(context, employee, dates, cancellationToken).ConfigureAwait(false);
        var days = await attendance.GetAttendanceDaysAsync(employee, dates, cancellationToken).ConfigureAwait(false);
        var punches = await CountPunchesAsync(timeTracking, employee, days, cancellationToken).ConfigureAwait(false);
        var byDate = days.ToDictionary(static day => day.Date);
        foreach (var date in dates)
        {
            Write(context, facts.GetValueOrDefault(date.ToDateOnly()), employee, date, byDate.GetValueOrDefault(date), punches.GetValueOrDefault(date), nowUtc);
        }
    }

    /// <summary>Adds, rewrites or removes the row of the date in <paramref name="context"/>; the caller saves.</summary>
    /// <param name="context">The context of the tenant, which tracks <paramref name="fact"/>.</param>
    /// <param name="fact">The row of the date, or null.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="date">The date.</param>
    /// <param name="day">The attendance of the date, or null when the worker is not placed on it.</param>
    /// <param name="punches">The punches of the date by their status (<see cref="CountPunchesAsync"/>); null when TimeTracking gave none for it.</param>
    /// <param name="nowUtc">The instant of the write (<see cref="Utc"/>).</param>
    public static DailyFactChange Write(
        ReportingDbContext context, DailyEmployeeFact? fact, EmployeeId employee, LocalDate date, AttendanceDay? day, PunchCounts? punches, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (day is null)
        {
            if (fact is null)
            {
                return DailyFactChange.None;
            }

            context.DailyEmployeeFacts.Remove(fact);
            return DailyFactChange.Removed;
        }

        if (fact is null)
        {
            fact = new DailyEmployeeFact { EmployeeId = employee, WorkdayDate = date.ToDateOnly(), FactVersion = 1, UpdatedAtUtc = nowUtc };
            DailyFactProjection.Apply(fact, day, punches);
            context.DailyEmployeeFacts.Add(fact);
            return DailyFactChange.Added;
        }

        DailyFactProjection.Apply(fact, day, punches);
        var entry = context.Entry(fact);
        entry.DetectChanges();
        if (entry.State != EntityState.Modified)
        {
            return DailyFactChange.None;
        }

        fact.FactVersion++;
        fact.UpdatedAtUtc = nowUtc;
        return DailyFactChange.Changed;
    }

    /// <summary>The instant to the millisecond (<c>datetime2(3)</c>), so the row keeps what was written.</summary>
    public static DateTime Utc(Instant at)
    {
        var utc = at.ToDateTimeUtc();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }
}
