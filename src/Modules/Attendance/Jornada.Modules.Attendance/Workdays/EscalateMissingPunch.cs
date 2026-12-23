using Jornada.Application;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The rules of the escalation of a missing punch (RN-025, D59; BLK-F1-017 part 17d-3b), without input or output so the unit tests reach them. Whom it goes
/// to is a rule of Organization (<see cref="IOrganizationQueries.GetEscalationRecipientAsync"/>, D63), shared with the reconciliation of Notifications.
/// </summary>
internal static class MissingPunchEscalationRules
{
    /// <summary>
    /// The deadline of an occurrence (RN-025): <paramref name="escalation"/> (<c>missing_punch_escalation_days</c> × 24 h exactly) after its definitive
    /// detection <paramref name="detectedAtUtc"/>, over UTC instants: never the hour of a calendar, so a night shift or a change of the clocks does not move
    /// it. The deadline is that instant; the run that escalates is the first of <see cref="MissingPunchDetectionJob"/> at or after it, never before.
    /// </summary>
    /// <param name="detectedAtUtc">The <c>DetectedAtUtc</c> of the row (UTC, whatever its kind says).</param>
    /// <param name="escalation">The duration of the policy for the worker on the date of the workday.</param>
    public static Instant Deadline(DateTime detectedAtUtc, Duration escalation) => DetectedAt(detectedAtUtc) + escalation;

    /// <summary>The instant of a <c>DetectedAtUtc</c> read from SQL (its kind is not UTC there).</summary>
    public static Instant DetectedAt(DateTime detectedAtUtc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(detectedAtUtc, DateTimeKind.Utc));

    /// <summary>
    /// The category of <see cref="MissingPunchEscalatedV1"/> for the one Organization decides (<see cref="IOrganizationQueries.GetEscalationRecipientAsync"/>;
    /// RN-025, D63): the same values, so a notice Notifications recovers from the reconciliation carries the same category as the event.
    /// </summary>
    /// <param name="recipient">The category of Organization.</param>
    public static MissingPunchRecipient RecipientOf(EscalationRecipient recipient) => recipient switch
    {
        EscalationRecipient.Manager => MissingPunchRecipient.Manager,
        EscalationRecipient.Hr => MissingPunchRecipient.Hr,
        _ => throw new ArgumentOutOfRangeException(nameof(recipient), recipient, "Not a category of escalation."),
    };
}

/// <summary>
/// Escalates an occurrence of a missing punch whose deadline passed (RN-025, D59; BLK-F1-017 part 17d-3b) once its date was recalculated with the facts of
/// now (the revalidation, <see cref="MissingPunchEscalator"/>).
/// </summary>
/// <param name="OccurrenceId">The occurrence (06 ENT-MissingPunch).</param>
/// <param name="Employee">The worker.</param>
/// <param name="Date">The date of the workday.</param>
/// <param name="DetectedAtUtc">The definitive detection of the occurrence as the scan read it: a reopening changes the occurrence and the detection, a move keeps both.</param>
/// <param name="Escalation">The duration of <c>missing_punch_escalation_days</c> for the worker on the date.</param>
internal sealed record EscalateMissingPunchCommand(Guid OccurrenceId, EmployeeId Employee, LocalDate Date, DateTime DetectedAtUtc, Duration Escalation)
    : ICommand<MissingPunchEscalation>;

/// <summary>What the escalation of an occurrence did.</summary>
/// <param name="Recipient">The category of the <see cref="MissingPunchEscalatedV1"/> it published; null when it published nothing.</param>
internal sealed record MissingPunchEscalation(MissingPunchRecipient? Recipient)
{
    /// <summary>Nothing was escalated: the occurrence is no longer open, it was escalated already, or its deadline has not passed.</summary>
    public static MissingPunchEscalation None { get; } = new((MissingPunchRecipient?)null);

    /// <summary>Whether it escalated and published.</summary>
    public bool Escalated => Recipient is not null;
}

/// <summary>
/// The escalation itself, in the transaction of the command (RN-025, D59): finds the open row that carries the occurrence (a move during the revalidation
/// changes its <c>Id</c>, never its occurrence nor its detection), then sets its <c>EscalatedAtUtc</c> to now with a compare-and-set, and only when that
/// changed the row adds <see cref="MissingPunchEscalatedV1"/> to the outbox, which writes it in the same transaction.
/// </summary>
/// <remarks>
/// <para>
/// The compare-and-set is one <c>UPDATE</c> whose predicate is the state the escalation needs: that row, still <c>Open</c>, of that occurrence and detection,
/// not escalated (<c>EscalatedAtUtc IS NULL</c>) and past its deadline. SQL Server selects the rows of an <c>UPDATE</c> with update locks, also with
/// <c>READ_COMMITTED_SNAPSHOT</c>, so of two runs on the same occurrence the second waits for the first and then finds the row escalated: it changes nothing
/// and publishes nothing. An occurrence already escalated is never published again, and a recalculation that tracked the row before it fails on its
/// <c>RowVersion</c> and is retried by its queue.
/// </para>
/// <para>
/// The occurrence is no longer open when the revalidation resolved it, deleted it (its punch left the date) or opened it again as another occurrence: then
/// nothing is escalated and nothing is published (RN-025: "si el faltante ya se resolvió, se cierra sin aviso").
/// </para>
/// </remarks>
internal sealed class EscalateMissingPunchHandler(AttendanceDbContext context, IOrganizationQueries organization, IOutbox outbox, IClock clock)
    : ICommandHandler<EscalateMissingPunchCommand, MissingPunchEscalation>
{
    public async Task<Result<MissingPunchEscalation>> Handle(EscalateMissingPunchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetCurrentInstant();
        if (MissingPunchEscalationRules.Deadline(command.DetectedAtUtc, command.Escalation) > now)
        {
            return MissingPunchEscalation.None;
        }

        var employee = command.Employee;
        var day = command.Date.ToDateOnly();
        var occurrence = command.OccurrenceId;
        var detected = command.DetectedAtUtc;
        var row = await context.MissingPunches.AsNoTracking()
            .Where(row => row.Status == AttendanceVocabulary.Open && row.DetectedAtUtc == detected && row.OccurrenceId == occurrence
                && row.EmployeeId == employee && row.WorkdayDate == day)
            .Select(static row => new { row.Id, row.MissingType })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return MissingPunchEscalation.None;
        }

        var nowUtc = WorkdayRecords.Utc(now);
        var changed = await context.MissingPunches
            .Where(candidate => candidate.Id == row.Id && candidate.Status == AttendanceVocabulary.Open && candidate.OccurrenceId == occurrence
                && candidate.DetectedAtUtc == detected && candidate.EscalatedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(static candidate => candidate.EscalatedAtUtc, nowUtc).SetProperty(static candidate => candidate.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
        if (changed == 0)
        {
            return MissingPunchEscalation.None;
        }

        // D63: Organization decides it with the facts of now, as the reconciliation of Notifications does for an event it recovers.
        var recipient = MissingPunchEscalationRules.RecipientOf(
            await organization.GetEscalationRecipientAsync(employee, command.Date, now, cancellationToken).ConfigureAwait(false));
        outbox.Add(new MissingPunchEscalatedV1(
            row.Id,
            occurrence,
            employee,
            command.Date,
            (MissingPunchKind)(int)Enum.Parse<PunchTypeCode>(row.MissingType),
            MissingPunchEscalationRules.DetectedAt(detected),
            recipient));
        return new MissingPunchEscalation(recipient);
    }
}
