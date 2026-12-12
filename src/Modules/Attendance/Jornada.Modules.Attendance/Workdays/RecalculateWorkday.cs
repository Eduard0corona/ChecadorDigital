using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Recalculates the workdays of a worker on a date (05 §11.2, RN-223; BLK-F1-017 part 17c-1): reads their inputs, calculates them with the engine and keeps
/// those of the date in <c>att.WorkdayRecord</c>. The queue of 17c-2 sends it once per worker and day it coalesced.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Date">The date of the workdays (<c>WorkdayDate</c>).</param>
/// <param name="Reason">Why (<c>LastRecalcReason</c>): the name of the change that queued it, at most 48 ASCII characters.</param>
internal sealed record RecalculateWorkdayCommand(EmployeeId Employee, LocalDate Date, string Reason) : ICommand<RecalculatedWorkday>;

/// <summary>What the recalculation left.</summary>
/// <param name="Revision">The revision of the workdays of the date; 0 when the date has none.</param>
/// <param name="Workdays">How many workdays the date has.</param>
/// <param name="Changed">Whether something changed (and so <see cref="WorkdayRecalculatedV1"/> was published).</param>
internal sealed record RecalculatedWorkday(int Revision, int Workdays, bool Changed);

/// <summary>The reason fits its column (<c>LastRecalcReason</c> vc(48), without accents: it is a code, not text).</summary>
internal sealed class RecalculateWorkdayValidator : IValidator<RecalculateWorkdayCommand>
{
    public IReadOnlyList<Error> Validate(RecalculateWorkdayCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return string.IsNullOrEmpty(instance.Reason) || instance.Reason.Length > AttendanceVocabulary.RecalcReasonMaxLength || !instance.Reason.All(char.IsAsciiLetterOrDigit)
            ? [Error.InvalidField("reason", ErrorCodes.ValidationFailed, "La razón del recálculo es un código de 1 a 48 letras o dígitos ASCII.")]
            : [];
    }
}

/// <summary>
/// Keeps the workdays the engine calculates for the date, row by row of <c>Ordinal</c>: a row whose values did not change is not written, a new one is
/// added and one the date no longer has is deleted. When something changed, every row of the date takes the next revision, the reason and the instant,
/// and <see cref="WorkdayRecalculatedV1"/> goes out with the commit (the outbox); when nothing changed, no row is written and the event does not go out (RN-223:
/// idempotent). A date whose worker is not placed on it is left without workdays. Then it brings <c>att.MissingPunch</c> of the date in line with the
/// anomalies of those workdays (<see cref="MissingPunches"/>, BLK-F1-017 part 17d-1), and sends to review each punch out of sequence of those workdays,
/// whether the rows changed or not (<see cref="OutOfSequenceSignals"/>, BLK-F1-018 part 18e: TimeTracking adds the signal once).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the revision is one for the whole date (06 keeps it on each row): it grows with each change while the date has workdays, and starts
/// again at 1 when a date left without them has them again, because no row keeps the last one; the event carries 0 when the date was left without them.
/// Whoever consumes the event reads the date again, so neither the number nor the order of the events decides anything.
/// Two recalculations of the same date at once collide on the key or on <c>RowVersion</c>: the one that loses throws and is retried by whoever sent it.
/// </remarks>
internal sealed class RecalculateWorkdayHandler(AttendanceDbContext context, WorkdayInputsReader reader, IOutbox outbox, IClock clock, ITenantContext tenantContext)
    : ICommandHandler<RecalculateWorkdayCommand, RecalculatedWorkday>
{
    public async Task<Result<RecalculatedWorkday>> Handle(RecalculateWorkdayCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The workdays are of one tenant: the recalculation runs with its tenant in scope.");
        var now = clock.GetCurrentInstant();
        var employee = command.Employee;
        var day = command.Date.ToDateOnly();
        var stored = await context.WorkdayRecords
            .Where(row => row.EmployeeId == employee && row.WorkdayDate == day)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var previous = stored.Count == 0 ? 0 : stored.Max(static row => row.Revision);

        var gone = stored.ToDictionary(static row => row.Ordinal);
        var kept = new List<WorkdayRecord>();
        var calculated = new List<WorkdayResult>();
        var changed = false;
        if (await reader.ReadAsync(employee, command.Date, now, cancellationToken).ConfigureAwait(false) is { } inputs)
        {
            calculated.AddRange(WorkdayCalculator.Calculate(inputs.Inputs, inputs.RuleSet).Where(workday => workday.WorkdayDate == command.Date));
            foreach (var workday in calculated)
            {
                if (gone.Remove(workday.Ordinal, out var row))
                {
                    WorkdayRecords.Fill(row, workday, inputs.Placement, inputs.Sources);
                    changed |= context.Entry(row).State != EntityState.Unchanged;
                }
                else
                {
                    row = WorkdayRecords.New(employee, workday, inputs.Placement, inputs.Sources);
                    context.WorkdayRecords.Add(row);
                    changed = true;
                }

                kept.Add(row);
            }
        }

        if (gone.Count > 0)
        {
            context.WorkdayRecords.RemoveRange(gone.Values);
            changed = true;
        }

        var missing = await context.MissingPunches
            .Where(row => row.EmployeeId == employee && row.WorkdayDate == day)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var missingChanged = MissingPunches.Reconcile(context, outbox, new MissingPunchesOfDate(tenant, employee, command.Date, calculated), missing, now);

        // RN-022: a punch out of sequence goes "en revisión" (D18). Sent with every recalculation, changed or not, so a row written before part 18e
        // sends it too; TimeTracking adds the signal once and then the command changes nothing (a validated punch stays validated, RN-180).
        foreach (var signal in OutOfSequenceSignals.ToSend(calculated))
        {
            outbox.Add(signal);
        }

        if (!changed)
        {
            // The workdays are the same, but their missing punches were not in line (rows written before part 17d-1, or deleted by hand): only those.
            if (missingChanged)
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return new RecalculatedWorkday(previous, kept.Count, Changed: false);
        }

        var revision = kept.Count == 0 ? 0 : previous + 1;
        var flags = WorkdayStates.None;
        foreach (var row in kept)
        {
            row.Revision = revision;
            row.LastRecalcReason = command.Reason;
            row.CalculatedAtUtc = WorkdayRecords.Utc(now);
            flags |= WorkdayRecords.StatusOf(row);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        outbox.Add(new WorkdayRecalculatedV1(employee, command.Date, revision, flags));
        return new RecalculatedWorkday(revision, kept.Count, Changed: true);
    }
}
