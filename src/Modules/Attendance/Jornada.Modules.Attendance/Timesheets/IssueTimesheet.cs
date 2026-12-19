using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>What the issuing of the summary of a week did.</summary>
internal enum TimesheetIssueResult
{
    /// <summary>A version was written (the first one of the week, or a new one).</summary>
    Issued,

    /// <summary>The content of the week is the one of its latest version: nothing was written.</summary>
    Unchanged,

    /// <summary>The week has not closed, or the wait after its close has not passed.</summary>
    NotYet,

    /// <summary>The company turned the summary off (D21) and the week has no version.</summary>
    Disabled,

    /// <summary>The worker is not placed on any date of the week (RN-169: "sin relación laboral vigente").</summary>
    NoEmployment,

    /// <summary>Every date with a labour relation has a total exemption (RN-241).</summary>
    Exempt,
}

/// <summary>The outcome of <see cref="IssueTimesheetCommand"/>.</summary>
/// <param name="Result">What it did.</param>
/// <param name="Version">The number of the version it wrote; null when it wrote none.</param>
/// <param name="InTime">Whether version 1 was generated within the window of D37 after the close (TST-084); true for a later version and when it wrote none.</param>
internal sealed record TimesheetIssueOutcome(TimesheetIssueResult Result, int? Version = null, bool InTime = true);

/// <summary>Issues the summary of a worker for the week that starts on <paramref name="WeekStart"/> when it is due or its content changed (BLK-F1-028 part 28d-1).</summary>
/// <param name="Employee">The worker.</param>
/// <param name="WeekStart">The first date of the week (RN-006).</param>
internal sealed record IssueTimesheetCommand(EmployeeId Employee, LocalDate WeekStart) : ICommand<TimesheetIssueOutcome>;

/// <summary>
/// The issuing of a version of the weekly summary (RN-169, RN-188, D21, D37; 05 §9.2 <c>IssueTimesheetsJob</c>), in the transaction of the command: it reads
/// the worker, the week and its latest version, decides with the core of part 28a and writes the version, the supersession of the previous one and
/// <see cref="TimesheetIssuedV1"/> together, or nothing.
/// </summary>
/// <remarks>
/// <para>
/// The first version waits for <see cref="TimesheetIssuing.Decide"/> (off, without a labour relation, exempt, not yet); a late one is issued all the same,
/// and <see cref="TimesheetIssuing.GeneratedInTime"/> says whether it was within the window of D37. Once the week has a version, a new one is issued
/// whenever the content of the week changes (<see cref="TimesheetVersions"/>), even if the summary was turned off since (<c>SUPUESTO</c> of part 28a).
/// </para>
/// <para>
/// The delivery is the generation (PA-028-9) and the term runs from it (<see cref="TimesheetDeadline"/>). Issuing writes no entry in the chain: only an
/// answer enters it, as <c>TimesheetAcknowledged</c> (RN-188, 03 §11 and 06 §5.3; parts 28d-2 and 28e). Before it reads the latest version it takes
/// an application lock on the worker's week (<see cref="LockResource"/>), exclusive and owned by the transaction: two runs over the same week take
/// turns, and the second one finds the first one's version and decides <c>Unchanged</c>. The unique key of the version (whose violation EF would log
/// with its values) and the <c>RowVersion</c> of the version it supersedes stay as a last resort, which the job counts as raced.
/// </para>
/// </remarks>
internal sealed class IssueTimesheetHandler(
    AttendanceDbContext context,
    IOrganizationQueries organization,
    IRegistrationRules registration,
    ILegalParameters legal,
    ITimeTrackingQueries timeTracking,
    IIntegrityLedger ledger,
    ICanonicalJson canonical,
    IOutbox outbox,
    ITenantContext tenantContext,
    IClock clock)
    : ICommandHandler<IssueTimesheetCommand, TimesheetIssueOutcome>
{
    public async Task<Result<TimesheetIssueOutcome>> Handle(IssueTimesheetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetCurrentInstant();
        var employee = command.Employee;
        var weekStartDay = TimesheetSources.WeekStartDay(await legal.GetAsync(LegalParameterKeys.WeekStartDay, command.WeekStart, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The catalogue has no week_start_day in force: the seed of 01 §5.1 always has one."));
        var week = TimesheetWeek.Starting(command.WeekStart, weekStartDay);
        if (await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false) is not { } placements
            || TimesheetSources.LastPlacedDate(week, placements) is not { } last
            || await organization.GetTimesheetPoliciesAsync(employee, last, cancellationToken).ConfigureAwait(false) is not { } policies)
        {
            return new TimesheetIssueOutcome(TimesheetIssueResult.NoEmployment);
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A weekly summary is of one tenant: the command runs with its tenant in scope.");
        if (!await LockAsync(LockResource(tenant, employee, week.Start), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict("TimesheetIssuingBusy", "Otra emisión del resumen de esta semana está en curso: la siguiente corrida lo intenta de nuevo.");
        }

        var zone = TimesheetSources.ZoneOn(placements, last);
        var settings = new TimesheetSettings(policies.WeeklySummaryEnabled, policies.SummaryDelayHours, policies.SummaryResponseDays);
        var start = week.Start.ToDateOnly();
        var latest = await context.Timesheets
            .Where(row => row.EmployeeId == employee && row.WeekStart == start)
            .OrderByDescending(static row => row.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (latest is null)
        {
            // The cheap verdicts first: the exemption of each date is read only for a week that is due.
            if (!settings.Enabled || now < TimesheetIssuing.IssueAt(week, zone, settings.DelayHours))
            {
                return new TimesheetIssueOutcome(settings.Enabled ? TimesheetIssueResult.NotYet : TimesheetIssueResult.Disabled);
            }

            var verdict = TimesheetIssuing.Decide(week, zone, settings, await SubjectDaysAsync(employee, week, placements, cancellationToken).ConfigureAwait(false), now);
            if (verdict != TimesheetIssueVerdict.Issue)
            {
                return new TimesheetIssueOutcome(Enum.Parse<TimesheetIssueResult>(verdict.ToString()));
            }
        }

        var content = await ContentAsync(employee, week, cancellationToken).ConfigureAwait(false);
        var plan = TimesheetVersions.Plan(latest is null ? null : Latest(latest), TimesheetCanonical.Sha256(TimesheetCanonical.Week(content), canonical));
        if (plan.Step == TimesheetVersionStep.Unchanged)
        {
            return new TimesheetIssueOutcome(TimesheetIssueResult.Unchanged);
        }

        var nowUtc = WorkdayRecords.Utc(now);
        var id = Guid.CreateVersion7(now.ToDateTimeOffset());
        if (latest is not null)
        {
            var state = new TimesheetVersionState(week, Enum.Parse<TimesheetStatus>(latest.Status), latest.ContentSha256, Instant.FromDateTimeUtc(DateTime.SpecifyKind(latest.ResponseDueAtUtc, DateTimeKind.Utc)));
            if (TimesheetMachine.Supersede(state).Verdict != TimesheetVerdict.Allowed)
            {
                throw new InvalidOperationException("The latest version of a week cannot be superseded: att.Timesheet holds a state the core refuses.");
            }

            latest.Status = nameof(TimesheetStatus.Superseded);
            latest.SupersededById = id;
            latest.UpdatedAtUtc = nowUtc;
        }

        var head = (await ledger.GetChainHeadsAsync([employee], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(employee);
        var bytes = canonical.Canonicalize(TimesheetCanonical.Document(content, plan.Version, head));
        context.Timesheets.Add(new TimesheetRecord
        {
            Id = id,
            EmployeeId = employee,
            WeekStart = start,
            Version = plan.Version,
            ContentJson = TimesheetSources.Compress(bytes),
            ContentSha256 = System.Security.Cryptography.SHA256.HashData(bytes),
            ChainHeadsJson = TimesheetSources.ChainHeadsJson(head),
            Status = nameof(TimesheetStatus.Pending),
            GeneratedAtUtc = nowUtc,
            DeliveredAtUtc = nowUtc,
            ResponseDueAtUtc = WorkdayRecords.Utc(TimesheetDeadline.ResponseDue(now, zone, settings.ResponseDays)),
            CreatedAtUtc = nowUtc,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        outbox.Add(new TimesheetIssuedV1(id, employee, week.Start));
        // D37 and TST-084 measure the generation of the summary after the close: only version 1. A later version follows a change, not the close.
        var inTime = plan.Step != TimesheetVersionStep.First || TimesheetIssuing.GeneratedInTime(week, zone, now, policies.GenerationWindowHours);
        return new TimesheetIssueOutcome(TimesheetIssueResult.Issued, plan.Version, inTime);
    }

    /// <summary>
    /// The lock of the summary of one worker and week: the SHA-256 of the tenant, the worker and the week, so the resource, which SQL Server can report in
    /// its own diagnostics, never names the worker.
    /// </summary>
    internal static string LockResource(TenantId tenant, EmployeeId employee, LocalDate weekStart) =>
        "att.Timesheet/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant.Value:N}/{employee.Value:N}/{weekStart:yyyy-MM-dd}")));

    // Takes the lock until the transaction ends (10 s at most); false when the wait ran out, was cancelled or chose this one as a deadlock victim.
    private async Task<bool> LockAsync(string resource, CancellationToken cancellationToken)
    {
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
            cancellationToken).ConfigureAwait(false);
        return result.Value is int granted && granted >= 0;
    }

    // The latest version as the versioning reads it: the hash of its content of the week, from the bytes it keeps.
    private TimesheetLatestVersion Latest(TimesheetRecord latest)
    {
        var document = JsonNode.Parse(TimesheetSources.Decompress(latest.ContentJson)) as JsonObject
            ?? throw new InvalidOperationException("A version of att.Timesheet keeps a content that is not a JSON object (CK_Timesheet_ContentJson).");
        return new TimesheetLatestVersion(
            latest.Id, latest.Version, Enum.Parse<TimesheetStatus>(latest.Status), TimesheetCanonical.Sha256(TimesheetCanonical.WeekOf(document), canonical));
    }

    // RN-241 on each date with a labour relation (IRegistrationRules, with the versions of the instrument of that date). SUPUESTO: no exemption of the
    // tenant, which has no table yet (org.RegistrationExemption), as the calculation of the workday (PA-028-21).
    private async Task<List<TimesheetSubjectDay>> SubjectDaysAsync(EmployeeId employee, TimesheetWeek week, EmployeePlacements placements, CancellationToken cancellationToken)
    {
        var days = new List<TimesheetSubjectDay>(TimesheetWeek.DayCount);
        foreach (var date in week.Dates)
        {
            var employed = placements.EmploymentOn(date) is not null;
            var exempt = employed && (await registration.GetSubjectionAsync(TimesheetSources.Profile(employee, placements, date), [], date, cancellationToken)
                .ConfigureAwait(false)).Exempt;
            days.Add(new TimesheetSubjectDay(date, employed, exempt));
        }

        return days;
    }

    // The calculated workdays of the week (bounded by the tenant filter and RLS) and what TimeTracking keeps of each of its dates.
    private async Task<TimesheetContent> ContentAsync(EmployeeId employee, TimesheetWeek week, CancellationToken cancellationToken)
    {
        var rows = await WorkdayReads.RowsAsync(context, employee, new DateInterval(week.Start, week.End), cancellationToken).ConfigureAwait(false);
        var records = new Dictionary<LocalDate, DayRecord>();
        foreach (var date in week.Dates)
        {
            HashSet<Guid> punches = [.. rows.Where(row => LocalDate.FromDateOnly(row.WorkdayDate) == date).SelectMany(WorkdayViews.AllPunchesOf)];
            records[date] = await timeTracking.GetDayRecordAsync(employee, date, punches, cancellationToken).ConfigureAwait(false);
        }

        return TimesheetSources.Content(employee, week, rows, records);
    }
}
