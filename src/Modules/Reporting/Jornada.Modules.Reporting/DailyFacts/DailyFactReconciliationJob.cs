using System.Diagnostics.Metrics;
using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Reporting.DailyFacts;

/// <summary>How many rows of the daily fact a reconciliation wrote, by what it found.</summary>
/// <param name="Missing">Rows of dates with workdays that had none: a <c>WorkdayRecalculatedV1</c> that did not arrive.</param>
/// <param name="Stale">Rows that did not say what the attendance of their date says.</param>
/// <param name="Orphan">Rows of dates without labour relation or adscription in force, deleted.</param>
/// <param name="Dense">Rows of dates without workdays, created (04 S-01): no event writes them, so they are not discrepancies.</param>
/// <param name="Raced">Workers left for the next night because a delivery rewrote one of their dates meanwhile.</param>
internal sealed record DailyFactReconciliation(int Missing, int Stale, int Orphan, int Dense, int Raced);

/// <summary>
/// <c>DailyFactReconciliationJob</c> (04 §2.7 step 6: the nightly sweep that reconciles the daily fact with the workdays for <c>d−7..d</c>; BLK-F1-017 part
/// 17f-3): for each worker with a labour relation in force on some of those dates, or with a row on one of them, it writes every date as its attendance says
/// (<see cref="IAttendanceQueries"/>, <see cref="DailyFactWriter"/>). It creates the dense rows of the dates without workdays (04 S-01), which no event
/// writes, repairs what the consumer of <c>WorkdayRecalculatedV1</c> missed and counts it in <c>daily_fact.discrepancies</c> (0 expected).
/// </summary>
/// <remarks>
/// <para>
/// It runs inside its tenant (<c>TenantJobFilter</c>), so it only sees and writes the rows of that tenant. It writes worker by worker, each in its own
/// commit, reading their rows before their attendance. A delivery of <c>WorkdayRecalculatedV1</c> that rewrites a date of that worker meanwhile collides
/// on the key or on <c>FactVersion</c>; then the worker is left as the delivery wrote it (the attendance of now) and the next night checks it again.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the hour and the date of the tenant are those of its default zone (06 §10.1 <c>plat.Tenant.DefaultTimeZone</c>), not those of each work
/// site: a tenant with sites in several zones runs once, and the range of eight dates covers the difference between the zones of the country.
/// </para>
/// </remarks>
internal sealed partial class DailyFactReconciliationJob(
    ReportingDbContext context, IOrganizationQueries organization, IAttendanceQueries attendance, IClock clock, ILogger<DailyFactReconciliationJob> logger)
{
    /// <summary>How many dates before <c>d</c> it reconciles (04 §2.7 step 6: <c>d−7..d</c>).</summary>
    public const int DaysBack = 7;

    /// <summary>The default zone of <c>plat.Tenant</c> (06 §10.1), for a zone that the database of zones does not know.</summary>
    public const string DefaultTimeZone = "America/Mexico_City";

    private static readonly Counter<long> Discrepancies = JornadaTelemetry.Meter.CreateCounter<long>(
        "daily_fact.discrepancies", description: "Rows of the daily fact that the nightly reconciliation repaired, by status (missing, stale, orphan); 0 expected (04 §2.7).");

    private static readonly Counter<long> DenseRows = JornadaTelemetry.Meter.CreateCounter<long>(
        "daily_fact.dense_rows", description: "Rows of dates without workdays that the nightly reconciliation created (04 S-01).");

    /// <summary>One run over the tenant, for <c>d−7..d</c> with <c>d</c> the date of now in the zone of the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="timeZone">The default zone of the tenant, as <see cref="DailyFactReconciliationFanOut"/> read it.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <remarks>Retried by Hangfire a few times: a run writes each date as its attendance says, so running it again is harmless.</remarks>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete, ExceptOn = [typeof(JobWithoutTenantException)])]
    public async Task RunAsync(TenantId tenant, string timeZone, CancellationToken cancellationToken)
    {
        var today = clock.GetCurrentInstant().InZone(ZoneOf(timeZone)).Date;
        var result = await ReconcileAsync(new DateInterval(today.PlusDays(-DaysBack), today), cancellationToken).ConfigureAwait(false);
        Discrepancies.Add(result.Missing, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, "missing"));
        Discrepancies.Add(result.Stale, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, "stale"));
        Discrepancies.Add(result.Orphan, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, "orphan"));
        DenseRows.Add(result.Dense);
    }

    /// <summary>Reconciles the dates given, worker by worker.</summary>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<DailyFactReconciliation> ReconcileAsync(DateInterval dates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();
        var nowUtc = DailyFactWriter.Utc(clock.GetCurrentInstant());
        var inForce = await organization.ListEmployeesInForceAsync(dates, cancellationToken).ConfigureAwait(false);
        var withRows = await context.DailyEmployeeFacts.AsNoTracking()
            .Where(row => row.WorkdayDate >= first && row.WorkdayDate <= last)
            .Select(static row => row.EmployeeId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var total = new DailyFactReconciliation(0, 0, 0, 0, 0);
        foreach (var employee in inForce.Concat(withRows).Distinct().OrderBy(static employee => employee.Value))
        {
            total = Add(total, await ReconcileAsync(employee, dates, nowUtc, cancellationToken).ConfigureAwait(false));
        }

        return total;
    }

    private async Task<DailyFactReconciliation> ReconcileAsync(EmployeeId employee, DateInterval dates, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var first = dates.Start.ToDateOnly();
        var last = dates.End.ToDateOnly();

        // The rows first, then the attendance (as the consumer): a delivery that rewrites one of these rows after this read leaves it at another version, so
        // this run collides instead of writing an older attendance over it.
        var facts = await context.DailyEmployeeFacts
            .Where(row => row.EmployeeId == employee && row.WorkdayDate >= first && row.WorkdayDate <= last)
            .ToDictionaryAsync(static row => row.WorkdayDate, cancellationToken)
            .ConfigureAwait(false);
        var days = (await attendance.GetAttendanceDaysAsync(employee, dates, cancellationToken).ConfigureAwait(false)).ToDictionary(static day => day.Date);

        int missing = 0, stale = 0, orphan = 0, dense = 0;
        foreach (var date in dates)
        {
            var day = days.GetValueOrDefault(date);
            switch (DailyFactWriter.Write(context, facts.GetValueOrDefault(date.ToDateOnly()), employee, date, day, nowUtc))
            {
                case DailyFactChange.Added when day!.Workdays.Count == 0:
                    dense++;
                    break;
                case DailyFactChange.Added:
                    missing++;
                    break;
                case DailyFactChange.Changed:
                    stale++;
                    break;
                case DailyFactChange.Removed:
                    orphan++;
                    break;
            }
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new DailyFactReconciliation(missing, stale, orphan, dense, 0);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // A delivery of WorkdayRecalculatedV1 rewrote a date of this worker meanwhile, with the attendance of now: the next night checks it again.
            LogRaced(logger);
            return new DailyFactReconciliation(0, 0, 0, 0, 1);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>The zone of a tenant; <see cref="DefaultTimeZone"/> when the database of zones does not know it.</summary>
    /// <param name="timeZone">The IANA zone.</param>
    internal static DateTimeZone ZoneOf(string? timeZone) =>
        (timeZone is null ? null : JornadaTzdb.Provider.GetZoneOrNull(timeZone)) ?? JornadaTzdb.Provider[DefaultTimeZone];

    private static DailyFactReconciliation Add(DailyFactReconciliation left, DailyFactReconciliation right) => new(
        left.Missing + right.Missing, left.Stale + right.Stale, left.Orphan + right.Orphan, left.Dense + right.Dense, left.Raced + right.Raced);

    [LoggerMessage(EventId = 1708, Level = LogLevel.Information, Message = "A delivery rewrote the daily fact of a worker during the nightly reconciliation; the next night checks it again.")]
    private static partial void LogRaced(ILogger logger);
}
