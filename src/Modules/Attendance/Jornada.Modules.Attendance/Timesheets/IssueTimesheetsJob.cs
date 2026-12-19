using Hangfire;
using Jornada.Application;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// <c>IssueTimesheetsJob</c> (05 §9.2: per tenant, in the zone of reference of each worker; RN-169, D21, D37; BLK-F1-028 part 28d-1): every hour it sends
/// <see cref="IssueTimesheetCommand"/> for each worker with a labour relation in the weeks it looks at, oldest first, each in a scope and a transaction of its
/// own. The command decides: a week whose wait has not passed makes nothing, a due one is issued even if late, and one already issued gets a new version
/// only when its content changed.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> an hourly sweep, not a weekly run: the close is midnight in the zone of each worker and the wait (<c>summary_delay_hours</c>) is a
/// number of hours of each company, so a weekly run would issue most summaries late. It looks at the current week and the <see cref="LookbackWeeks"/>
/// before it (PA-028-23): a summary due inside them is never skipped, and a change inside them issues a new version within the hour.
/// </para>
/// <para>
/// It runs inside its tenant (<c>TenantJobFilter</c>), so every read and write is of that tenant (RLS and the filter of EF). Two runs over the same week take
/// turns on its lock, so the second one finds the version of the first; should they still meet on the unique key, it is counted as raced. A worker whose
/// command fails is counted and the run goes on with the others. The log carries counts and the type of a failure: never a worker, a week or a content.
/// </para>
/// </remarks>
internal sealed partial class IssueTimesheetsJob(
    IOrganizationQueries organization, ILegalParameters legal, IServiceScopeFactory scopes, IClock clock, ILogger<IssueTimesheetsJob> logger)
{
    /// <summary>The weeks before the current one it looks at.</summary>
    internal int LookbackWeeks { get; init; } = 6;

    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Stops the run between two commands.</param>
    /// <remarks>Not retried by Hangfire: the next run, an hour later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var today = clock.GetCurrentInstant().InUtc().Date;
        var weekStartDay = TimesheetSources.WeekStartDay(await legal.GetAsync(LegalParameterKeys.WeekStartDay, today, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The catalogue has no week_start_day in force: the seed of 01 §5.1 always has one."));
        var current = TimesheetWeek.Of(today, weekStartDay);
        var weeks = Enumerable.Range(0, LookbackWeeks + 1).Select(back => current.Start.PlusWeeks(back - LookbackWeeks)).ToList();
        var employees = await organization.ListEmployeesInForceAsync(new DateInterval(weeks[0], current.End), cancellationToken).ConfigureAwait(false);
        var (issued, late, raced, failed) = (0, 0, 0, 0);
        foreach (var employee in employees)
        {
            foreach (var weekStart in weeks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (outcome, wasRaced) = await IssueAsync(new IssueTimesheetCommand(employee, weekStart), cancellationToken).ConfigureAwait(false);
                if (outcome is { Result: TimesheetIssueResult.Issued })
                {
                    issued++;
                    late += outcome.InTime ? 0 : 1;
                }

                raced += wasRaced ? 1 : 0;
                failed += outcome is null && !wasRaced ? 1 : 0;
            }
        }

        if (issued > 0 || raced > 0 || failed > 0)
        {
            LogRun(logger, issued, late, raced, failed);
        }
    }

    // The command in a scope of its own: its outcome, or none when it failed or another run wrote the week first (raced).
    private async Task<(TimesheetIssueOutcome? Outcome, bool Raced)> IssueAsync(IssueTimesheetCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, cancellationToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    return (result.Value, false);
                }

                LogFailed(logger, result.Error?.Code ?? "");
                return (null, false);
            }
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return (null, true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(logger, exception.GetType().Name);
            return (null, false);
        }
    }

    [LoggerMessage(EventId = 2801, Level = LogLevel.Information, Message = "IssueTimesheetsJob issued {Issued} weekly summaries ({Late} after the window of D37); {Raced} weeks were issued by another run; {Failed} failed and wait for the next run.")]
    private static partial void LogRun(ILogger logger, int issued, int late, int raced, int failed);

    [LoggerMessage(EventId = 2802, Level = LogLevel.Warning, Message = "The issuing of a weekly summary failed ({Failure}); the next run tries again.")]
    private static partial void LogFailed(ILogger logger, string failure);
}
