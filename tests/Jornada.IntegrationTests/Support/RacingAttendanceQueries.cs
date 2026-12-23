using Jornada.Modules.Attendance.Contracts;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The attendance of Attendance with a race on demand: the next read of the attendance or of an escalated occurrence, once it has read, runs what
/// <see cref="Race.Arm"/> gave it before it returns, as a recalculation and its delivery that commit between the read of the attendance and the write of the
/// daily fact would, or a second delivery of the notice of an occurrence between its revalidation and its writes.
/// </summary>
/// <param name="inner">The real attendance of the module.</param>
/// <param name="race">The race of the test.</param>
internal sealed class RacingAttendanceQueries(IAttendanceQueries inner, RacingAttendanceQueries.Race race) : IAttendanceQueries
{
    public async ValueTask<IReadOnlyList<AttendanceDay>> GetAttendanceDaysAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken)
    {
        var days = await inner.GetAttendanceDaysAsync(employee, dates, cancellationToken);
        if (race.Take() is { } next)
        {
            await next();
        }

        return days;
    }

    public ValueTask<IReadOnlyList<WorkdayForExport>> GetWorkdaysForExportAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken) =>
        inner.GetWorkdaysForExportAsync(employee, dates, cancellationToken);

    /// <summary>
    /// A page of escalated occurrences; once it has read, the next action armed for a page (<see cref="Race.ArmPage"/>) runs before it returns, as an
    /// occurrence committed behind the page, or one resolved between the page and its delivery, would (BLK-F1-021 part 21g-2).
    /// </summary>
    public async ValueTask<EscalatedOccurrencePage> ListEscalatedOccurrencesAsync(
        Interval escalated, EscalatedOccurrenceCursor? after, int limit, CancellationToken cancellationToken)
    {
        var page = await inner.ListEscalatedOccurrencesAsync(escalated, after, limit, cancellationToken);
        if (race.TakePage() is { } next)
        {
            await next();
        }

        return page;
    }

    /// <summary>
    /// The state of the occurrence; once it has read, the next armed action runs before it returns, as a second delivery of its notice that starts or
    /// commits between the revalidation of the first one and its writes would (BLK-F1-021 part 21g-1).
    /// </summary>
    public async ValueTask<EscalatedOccurrenceState> GetEscalatedOccurrenceAsync(Guid occurrence, CancellationToken cancellationToken)
    {
        var state = await inner.GetEscalatedOccurrenceAsync(occurrence, cancellationToken);
        if (race.Take() is { } next)
        {
            await next();
        }

        return state;
    }

    /// <summary>Replaces the attendance of the module (after <c>AddAttendanceModule</c>) with this one over it, and registers the race.</summary>
    /// <param name="services">The services of the test.</param>
    /// <returns>The race, to arm.</returns>
    public static Race Register(IServiceCollection services)
    {
        var real = services.Single(static service => service.ServiceType == typeof(IAttendanceQueries));
        var implementation = real.ImplementationType ?? throw new InvalidOperationException("The attendance of the module is registered by type.");
        services.Remove(real);
        var race = new Race();
        services.AddSingleton(race);
        services.AddScoped<IAttendanceQueries>(provider =>
            new RacingAttendanceQueries((IAttendanceQueries)ActivatorUtilities.CreateInstance(provider, implementation), race));
        return race;
    }

    /// <summary>What the next read runs, once; a page of escalated occurrences has its own slot.</summary>
    internal sealed class Race
    {
        private Func<Task>? next;
        private Func<Task>? nextPage;

        public void Arm(Func<Task> action) => next = action;

        public Func<Task>? Take() => Interlocked.Exchange(ref next, null);

        public void ArmPage(Func<Task> action) => nextPage = action;

        public Func<Task>? TakePage() => Interlocked.Exchange(ref nextPage, null);
    }
}
