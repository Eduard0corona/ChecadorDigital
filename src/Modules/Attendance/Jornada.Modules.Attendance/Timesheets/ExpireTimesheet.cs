using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>What the end of the term of a version did.</summary>
internal enum TimesheetExpiryResult
{
    /// <summary>The version became <c>NoResponse</c>, with its row of the answer and its entry in the chain.</summary>
    Expired,

    /// <summary>Its term has not ended (RN-163: every millisecond up to <c>ResponseDueAtUtc</c> belongs to the worker): nothing was written.</summary>
    NotDue,

    /// <summary>It is no longer <c>Pending</c> (answered or superseded first by another writer), or it does not exist: nothing was written.</summary>
    Closed,
}

/// <summary>The term of a version of the weekly summary ended without an answer (RN-188 "Vence el plazo", D14; BLK-F1-028 part 28d-2).</summary>
/// <param name="TimesheetId">The version.</param>
internal sealed record ExpireTimesheetCommand(Guid TimesheetId) : ICommand<TimesheetExpiryResult>;

/// <summary>
/// Leaves a version still <c>Pending</c> after its term <c>NoResponse</c>, never <c>Acknowledged</c> (D14), in the transaction of the command: the entry
/// <c>TimesheetAcknowledged</c> (<c>body.response</c> = <c>NoResponse</c>) in the chain of the worker, the row of <c>att.TimesheetAcknowledgement</c> of the
/// system with its <c>LedgerSeq</c>, the status of the version and <see cref="TimesheetRespondedV1"/> commit together, or nothing does.
/// </summary>
/// <remarks>
/// <para>
/// What decides is the term of the version (<see cref="TimesheetMachine.Expire"/>: from the millisecond after <c>ResponseDueAtUtc</c>), not the moment the
/// job runs. It first takes the lock of the week (<see cref="TimesheetLocks.Week"/>), the one the issuing takes, so a new version of the week and the end of
/// the term of the previous one take turns: a version superseded first is <see cref="TimesheetExpiryResult.Closed"/> and never becomes
/// <c>NoResponse</c>. A writer that does not take the lock meets the <c>RowVersion</c> of the version and the unique answer per version, and one of the two
/// rolls back whole; the job counts that as raced.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the row and the entry of the system carry the hash of the version (06: what was shown) and no user, device, address nor note: no person
/// acted (as <c>CorrectionDeadlineJob</c>). The entry is chained with the employer of the labour relation in force on the last date of the week the worker
/// is placed, the same date that gave the zone and the keys of the week when it was issued, or, after a termination recorded later with a last
/// day before the week, the last relation hired by the end of the week (PA-028-26).
/// </para>
/// </remarks>
internal sealed class ExpireTimesheetHandler(
    AttendanceDbContext context, IOrganizationQueries organization, IIntegrityLedger ledger, IOutbox outbox, ITenantContext tenantContext, IClock clock)
    : ICommandHandler<ExpireTimesheetCommand, TimesheetExpiryResult>
{
    public async Task<Result<TimesheetExpiryResult>> Handle(ExpireTimesheetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A weekly summary is of one tenant: the command runs with its tenant in scope.");
        var key = await context.Timesheets.AsNoTracking()
            .Where(row => row.Id == command.TimesheetId)
            .Select(static row => new { row.EmployeeId, row.WeekStart })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (key is null)
        {
            return TimesheetExpiryResult.Closed;
        }

        var weekStart = LocalDate.FromDateOnly(key.WeekStart);
        if (!await TimesheetLocks.AcquireAsync(context, TimesheetLocks.Week(tenant, key.EmployeeId, weekStart), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict("TimesheetExpiryBusy", "Otro cambio del resumen de esta semana está en curso: la siguiente corrida lo intenta de nuevo.");
        }

        var version = await context.Timesheets.SingleAsync(row => row.Id == command.TimesheetId, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        // The stored week was checked against RN-006 when it was issued: a week that starts on its own first date reads its seven dates without the catalogue.
        var week = TimesheetWeek.Of(weekStart, weekStart.DayOfWeek);
        var due = Instant.FromDateTimeUtc(DateTime.SpecifyKind(version.ResponseDueAtUtc, DateTimeKind.Utc));
        var decision = TimesheetMachine.Expire(new TimesheetVersionState(week, Enum.Parse<TimesheetStatus>(version.Status), version.ContentSha256, due), now);
        if (decision.Transition is not { Response: { } response } row)
        {
            return decision.Verdict == TimesheetVerdict.NotDue ? TimesheetExpiryResult.NotDue : TimesheetExpiryResult.Closed;
        }

        var employer = await EmployerAsync(version.EmployeeId, week, cancellationToken).ConfigureAwait(false);
        var answerId = Guid.CreateVersion7(now.ToDateTimeOffset());
        var body = TimesheetLedger.AcknowledgedBody(version.Id, weekStart, version.Version, response, version.ContentSha256, objectedDates: null, deviceId: null);
        var entry = await ledger.AppendAsync(new LedgerFact(version.EmployeeId, employer, LedgerEntryTypes.TimesheetAcknowledged, answerId, body), cancellationToken)
            .ConfigureAwait(false);

        var recordedAt = WorkdayRecords.Utc(now);
        version.Status = row.To.ToString();
        version.UpdatedAtUtc = recordedAt;
        context.TimesheetAcknowledgements.Add(new TimesheetAcknowledgementRecord
        {
            Id = answerId,
            TimesheetId = version.Id,
            EmployeeId = version.EmployeeId,
            Response = response.ToString(),
            ContentSha256 = version.ContentSha256,
            LedgerSeq = entry.Seq,
            RecordedAtUtc = recordedAt,
            ActorKind = AttendanceVocabulary.SystemActor,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        outbox.Add(new TimesheetRespondedV1(version.Id, version.EmployeeId, weekStart, Enum.Parse<TimesheetResponseCode>(response.ToString())));
        return TimesheetExpiryResult.Expired;
    }

    // The employer of the chain of the answer (05 §5.4: the daily root that holds the leaf). SUPUESTO (PA-028-26): the employer of the labour relation in
    // force on the last date of the week the worker is placed, the date that gave the zone and the keys when it was issued. A termination recorded later
    // with a last day before the week (RF-ADM-015 accepts a past one) leaves no such date: then the last relation hired by the end of the week, the one
    // that covered it when the version was issued, so the term still ends (RN-188, D14). A version always has one (it was issued for a week with a
    // labour relation); without any, the command fails and the job counts it.
    private async Task<Guid> EmployerAsync(EmployeeId employee, TimesheetWeek week, CancellationToken cancellationToken)
    {
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
        if (placements is null)
        {
            throw new InvalidOperationException("A version of the weekly summary is of a worker Organization no longer knows: the next run tries again.");
        }

        if (TimesheetSources.LastPlacedDate(week, placements) is { } last && placements.EmploymentOn(last) is { } employment)
        {
            return employment.EmployerId;
        }

        return placements.Employments.Where(period => period.HireDate <= week.End).OrderBy(static period => period.HireDate).LastOrDefault()?.EmployerId
            ?? throw new InvalidOperationException("A version of the weekly summary is of a week before every labour relation of the worker: the next run tries again.");
    }
}
