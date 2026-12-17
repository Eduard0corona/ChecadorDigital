using Jornada.Application;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>An occurrence whose deadline passed, as the scan read it: what the revalidation and the escalation need.</summary>
/// <param name="MissingPunchId">The row that carried it when it was read.</param>
/// <param name="OccurrenceId">The occurrence.</param>
/// <param name="Employee">The worker.</param>
/// <param name="Date">The date of the workday.</param>
/// <param name="DetectedAtUtc">Its definitive detection.</param>
/// <param name="Escalation">The duration of <c>missing_punch_escalation_days</c> for the worker on the date.</param>
internal sealed record DueOccurrence(Guid MissingPunchId, Guid OccurrenceId, EmployeeId Employee, LocalDate Date, DateTime DetectedAtUtc, Duration Escalation)
{
    /// <summary>Its deadline (<see cref="MissingPunchEscalationRules.Deadline"/>).</summary>
    public Instant Deadline => MissingPunchEscalationRules.Deadline(DetectedAtUtc, Escalation);
}

/// <summary>Where a page of the scan ends: the next page starts after it.</summary>
/// <param name="DetectedAtUtc">The detection of the last row read.</param>
/// <param name="Id">Its identifier.</param>
internal sealed record EscalationCursor(DateTime DetectedAtUtc, Guid Id);

/// <summary>A page of the scan: its occurrences whose deadline passed, and where the next page starts (null after the last one).</summary>
internal sealed record EscalationPage(IReadOnlyList<DueOccurrence> Due, EscalationCursor? Next, int WithoutOccurrence, int WithoutPolicies);

/// <summary>
/// The escalation of the missing punches of a tenant (RN-025, D59; 05 §9.2 <c>MissingPunchDetectionJob</c>; BLK-F1-017 part 17d-3b), run by that job inside
/// its tenant every 5 minutes while the switch of the platform is on (<see cref="MissingPunchEscalationOptions"/>). Off, it reads nothing.
/// </summary>
/// <remarks>
/// <para>
/// It reads the open rows not escalated yet with the filtered index <c>IX_MissingPunch_Open (TenantId, Status, DetectedAtUtc)</c>, by pages of
/// <see cref="BatchSize"/> in the order of their detection (and their <c>Id</c>), and keeps those whose deadline passed: <c>missing_punch_escalation_days</c>
/// × 24 h after <c>DetectedAtUtc</c>, with the value of the policy for the worker on the date of the workday (read once per worker and date in a run).
/// </para>
/// <para>
/// Each one is revalidated first (RN-025, 06 ENT-MissingPunch): its date is recalculated with the facts of now (<see cref="RecalculateWorkdayCommand"/>),
/// which resolves it when a late punch or a correction filled it and deletes it when its punch left the date, as any recalculation does. Then the escalation
/// (<see cref="EscalateMissingPunchCommand"/>, its own transaction) sets <c>EscalatedAtUtc</c> and publishes <c>MissingPunchEscalatedV1</c> only if the
/// occurrence is still open and was not escalated. A date that fails waits for the next run; the others go on.
/// </para>
/// <para>
/// A row without <c>OccurrenceId</c> is not escalated (<c>SUPUESTO</c>): the code of the previous version wrote it, and 06 turns the escalation on only after
/// the backfill was repeated, so it waits for the next run of the migrator, which gives it its occurrence. A row whose worker has no policies on its date (not
/// placed there any more) is not escalated either: its next recalculation deletes it. Both are counted in the log, never named.
/// </para>
/// </remarks>
internal sealed partial class MissingPunchEscalator(
    AttendanceDbContext context,
    IOrganizationQueries organization,
    IServiceScopeFactory scopes,
    IOptions<MissingPunchEscalationOptions> options,
    ILogger<MissingPunchEscalator> logger)
{
    /// <summary>The reason of the recalculation that revalidates an occurrence (<c>LastRecalcReason</c>; 1 to 48 ASCII letters or digits).</summary>
    public const string Reason = "MissingPunchEscalationDue";

    private readonly Dictionary<(EmployeeId Employee, DateOnly Date), Duration?> _escalations = [];

    private readonly HashSet<(EmployeeId Employee, LocalDate Date)> _revalidated = [];

    /// <summary>The most rows a page reads. The tests lower it.</summary>
    internal int BatchSize { get; init; } = 200;

    /// <summary>Whether the switch of the platform is on.</summary>
    public bool Enabled => options.Value.Enabled;

    /// <summary>Escalates every occurrence of the tenant whose deadline passed at <paramref name="now"/>, page by page; nothing while the switch is off.</summary>
    /// <param name="now">The instant of the run.</param>
    /// <param name="cancellationToken">Stops the run between two occurrences.</param>
    /// <returns>How many it escalated.</returns>
    public async Task<int> RunAsync(Instant now, CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            return 0;
        }

        var (escalated, withoutOccurrence, withoutPolicies) = (0, 0, 0);
        EscalationCursor? after = null;
        do
        {
            var page = await ReadPageAsync(now, after, cancellationToken).ConfigureAwait(false);
            foreach (var due in page.Due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await EscalateAsync(due, cancellationToken).ConfigureAwait(false))
                {
                    escalated++;
                }
            }

            withoutOccurrence += page.WithoutOccurrence;
            withoutPolicies += page.WithoutPolicies;
            after = page.Next;
        }
        while (after is not null);

        if (withoutOccurrence > 0)
        {
            LogWithoutOccurrence(logger, withoutOccurrence);
        }

        if (escalated > 0 || withoutPolicies > 0)
        {
            LogRun(logger, escalated, withoutPolicies);
        }

        return escalated;
    }

    /// <summary>
    /// A page of the open rows not escalated and detected by <paramref name="now"/>, after <paramref name="after"/>, with those whose deadline passed.
    /// </summary>
    /// <param name="now">The instant of the run.</param>
    /// <param name="after">Where the previous page ended; null for the first one.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    internal async Task<EscalationPage> ReadPageAsync(Instant now, EscalationCursor? after, CancellationToken cancellationToken)
    {
        var nowUtc = WorkdayRecords.Utc(now);
        var rows = context.MissingPunches.AsNoTracking()
            .Where(row => row.Status == AttendanceVocabulary.Open && row.DetectedAtUtc <= nowUtc && row.EscalatedAtUtc == null);
        if (after is { } cursor)
        {
            rows = rows.Where(row => row.DetectedAtUtc > cursor.DetectedAtUtc || (row.DetectedAtUtc == cursor.DetectedAtUtc && row.Id > cursor.Id));
        }

        var page = await rows
            .OrderBy(static row => row.DetectedAtUtc).ThenBy(static row => row.Id)
            .Take(BatchSize)
            .Select(static row => new { row.Id, row.OccurrenceId, row.EmployeeId, row.WorkdayDate, row.DetectedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var due = new List<DueOccurrence>();
        var (withoutOccurrence, withoutPolicies) = (0, 0);
        foreach (var row in page)
        {
            if (row.OccurrenceId is not { } occurrence)
            {
                withoutOccurrence++;
                continue;
            }

            if (await EscalationOfAsync(row.EmployeeId, row.WorkdayDate, cancellationToken).ConfigureAwait(false) is not { } escalation)
            {
                withoutPolicies++;
                continue;
            }

            var candidate = new DueOccurrence(row.Id, occurrence, row.EmployeeId, LocalDate.FromDateOnly(row.WorkdayDate), row.DetectedAtUtc, escalation);
            if (candidate.Deadline <= now)
            {
                due.Add(candidate);
            }
        }

        var next = page.Count < BatchSize ? null : new EscalationCursor(page[^1].DetectedAtUtc, page[^1].Id);
        return new EscalationPage(due, next, withoutOccurrence, withoutPolicies);
    }

    /// <summary>
    /// Revalidates the occurrence (the recalculation of its date with the facts of now, once per worker and date in a run: two occurrences of a date share
    /// it) and escalates it if it is still open and not escalated. Returns whether it published <c>MissingPunchEscalatedV1</c>; a failure is logged (its
    /// type, never a value) and the next run tries again.
    /// </summary>
    /// <param name="due">The occurrence.</param>
    /// <param name="cancellationToken">Cancels the commands.</param>
    internal async Task<bool> EscalateAsync(DueOccurrence due, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);
        try
        {
            if (!_revalidated.Contains((due.Employee, due.Date)))
            {
                if (!await SendAsync(new RecalculateWorkdayCommand(due.Employee, due.Date, Reason), cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }

                _revalidated.Add((due.Employee, due.Date));
            }

            var escalation = new EscalateMissingPunchCommand(due.OccurrenceId, due.Employee, due.Date, due.DetectedAtUtc, due.Escalation);
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(escalation, cancellationToken).ConfigureAwait(false);
                if (!result.IsSuccess)
                {
                    LogRejected(logger, result.Error?.Code ?? "");
                    return false;
                }

                return result.Value.Escalated;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(logger, exception.GetType().Name);
            return false;
        }
    }

    // The revalidation, in a scope and a transaction of its own, as the queue of the recalculation sends it.
    private async Task<bool> SendAsync(RecalculateWorkdayCommand command, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return true;
            }

            LogRejected(logger, result.Error?.Code ?? "");
            return false;
        }
    }

    // RN-025: the value of the policy for the worker on the date of the workday (RN-220, RN-222), read once per worker and date in a run.
    private async Task<Duration?> EscalationOfAsync(EmployeeId employee, DateOnly date, CancellationToken cancellationToken)
    {
        if (!_escalations.TryGetValue((employee, date), out var escalation))
        {
            escalation = (await organization.GetWorkdayPoliciesAsync(employee, LocalDate.FromDateOnly(date), cancellationToken).ConfigureAwait(false))?.MissingPunchEscalation;
            _escalations[(employee, date)] = escalation;
        }

        return escalation;
    }

    [LoggerMessage(EventId = 1711, Level = LogLevel.Information, Message = "The escalation of the missing punches escalated {Escalated} occurrences; {WithoutPolicies} open rows have a worker not placed on their date and were left to their recalculation.")]
    private static partial void LogRun(ILogger logger, int escalated, int withoutPolicies);

    [LoggerMessage(EventId = 1712, Level = LogLevel.Warning, Message = "{WithoutOccurrence} open missing punches have no occurrence yet and were not escalated: run the migrator again to repeat the backfill (06 ENT-MissingPunch).")]
    private static partial void LogWithoutOccurrence(ILogger logger, int withoutOccurrence);

    [LoggerMessage(EventId = 1713, Level = LogLevel.Warning, Message = "The revalidation or the escalation of a missing punch was rejected ({ErrorCode}); the next run tries again.")]
    private static partial void LogRejected(ILogger logger, string errorCode);

    [LoggerMessage(EventId = 1714, Level = LogLevel.Error, Message = "The revalidation or the escalation of a missing punch failed ({ExceptionType}); the next run tries again.")]
    private static partial void LogFailed(ILogger logger, string exceptionType);
}
