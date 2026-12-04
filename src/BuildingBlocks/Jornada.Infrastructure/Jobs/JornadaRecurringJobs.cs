using System.Linq.Expressions;
using Hangfire;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Infrastructure.Jobs;

/// <summary>
/// Recurring jobs with an IANA time zone (05 §9.2, ADR-012 point 4): the zone is checked against the tzdb of the process (<see cref="JornadaTzdb"/>, the same one the domain uses, 05 §12)
/// before Hangfire stores it, so a Windows id or a typo fails at registration instead of firing at the wrong hour.
/// </summary>
public static class JornadaRecurringJobs
{
    /// <summary>Adds or updates a recurring job that runs on <paramref name="cron"/> in the IANA zone <paramref name="ianaTimeZone"/>.</summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <param name="manager">The recurring job manager of Hangfire.</param>
    /// <param name="recurringJobId">A stable id.</param>
    /// <param name="call">The method to run (a platform job, or one with its <c>TenantId</c>).</param>
    /// <param name="cron">The CRON expression, read in <paramref name="ianaTimeZone"/>.</param>
    /// <param name="ianaTimeZone">The IANA id of the zone (<c>America/Mexico_City</c>, <c>Etc/UTC</c>…).</param>
    /// <param name="queue">The queue (05 §9.2).</param>
    /// <exception cref="ArgumentException">The zone is not an IANA id of the tzdb.</exception>
    public static void AddOrUpdateInZone<TJob>(
        this IRecurringJobManager manager, string recurringJobId, Expression<Func<TJob, Task>> call, string cron, string ianaTimeZone, string queue = JornadaQueues.Default)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentException.ThrowIfNullOrWhiteSpace(ianaTimeZone);
        if (JornadaTzdb.Provider.GetZoneOrNull(ianaTimeZone) is null)
        {
            throw new ArgumentException($"'{ianaTimeZone}' is not an IANA time zone id of the tzdb (05 §12).", nameof(ianaTimeZone));
        }

        manager.AddOrUpdate(recurringJobId, queue, call, cron, new RecurringJobOptions { TimeZone = TimeZoneInfo.FindSystemTimeZoneById(ianaTimeZone) });
    }
}
