using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Reporting.Persistence;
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
/// Writes into the context the daily fact of a date from its attendance (BLK-F1-017 parts 17f-2 and 17f-3), for the consumer of
/// <c>WorkdayRecalculatedV1</c> and for the nightly reconciliation alike: a date of a worker placed on it has its row, new with <c>FactVersion</c> 1 or the
/// existing one with the next version and the instant only when some measure changes; a date without relation or adscription in force has none.
/// </summary>
internal static class DailyFactWriter
{
    /// <summary>Adds, rewrites or removes the row of the date in <paramref name="context"/>; the caller saves.</summary>
    /// <param name="context">The context of the tenant, which tracks <paramref name="fact"/>.</param>
    /// <param name="fact">The row of the date, or null.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="date">The date.</param>
    /// <param name="day">The attendance of the date, or null when the worker is not placed on it.</param>
    /// <param name="nowUtc">The instant of the write (<see cref="Utc"/>).</param>
    public static DailyFactChange Write(ReportingDbContext context, DailyEmployeeFact? fact, EmployeeId employee, LocalDate date, AttendanceDay? day, DateTime nowUtc)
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
            DailyFactProjection.Apply(fact, day);
            context.DailyEmployeeFacts.Add(fact);
            return DailyFactChange.Added;
        }

        DailyFactProjection.Apply(fact, day);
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
