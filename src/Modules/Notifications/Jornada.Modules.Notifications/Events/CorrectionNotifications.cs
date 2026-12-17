using System.Globalization;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// The notifications of the corrections to the worker (BLK-F1-021 part 21e-1; 09 §7.2): N-07 for a proposal of the employer, N-08 for its reminder and N-10
/// for a resolution without the agreement of the worker. Pure: which events notify, the values of their in-app templates, the screen they open and the key
/// that keeps one notification per event.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (<c>PA-021-16</c>): the deep link is the route of the web for the correction of the worker, <c>/mi/correcciones/{id}</c> (09 §3.2, UX-023),
/// which the bell of 21d follows as it is. The web does not have that screen yet (it shows its page "no encontrada" until the block of UX-023 adds it); the
/// app translates the route with its own navigation (BLK-F1-011).
/// </remarks>
internal static class CorrectionNotifications
{
    private const string WorkdayDate = "fecha_jornada";
    private const string ResponseDeadline = "fecha_limite";

    /// <summary>
    /// How far before the end of the last day to answer the instant is read to name that day (<see cref="LastDayToAnswer"/>): half a day, more than the gap
    /// between any two zones of Mexico (at most three hours) and less than a day.
    /// </summary>
    private static readonly Duration HalfADay = Duration.FromHours(12);

    /// <summary>Whether a correction proposed or requested notifies the worker: only a proposal of the employer, which waits for them (RF-COR-002 CA1, RN-163).</summary>
    /// <param name="status">Its first status.</param>
    /// <remarks>A request of the worker (<c>PendingApproval</c>) waits for its approver: the worker made it, and N-07 is not for it.</remarks>
    public static bool NotifiesProposal(CorrectionStatusCode status) => status == CorrectionStatusCode.PendingEmployee;

    /// <summary>Whether a resolution notifies the worker: a correction applied without their agreement (RN-164, D14), N-10.</summary>
    /// <param name="status">Its status after the resolution.</param>
    public static bool NotifiesResolution(CorrectionStatusCode status) => status == CorrectionStatusCode.EmployerResolved;

    /// <summary>The screen of the correction of the worker (09 §3.2, UX-023; <c>PA-021-16</c>).</summary>
    /// <param name="correctionId">The correction.</param>
    public static string DeepLink(Guid correctionId) => string.Create(CultureInfo.InvariantCulture, $"/mi/correcciones/{correctionId:D}");

    /// <summary>N-07 · Corrección propuesta, one per correction.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="proposed">The event, of a proposal that notifies (<see cref="NotifiesProposal"/>).</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <exception cref="ArgumentException">The proposal does not notify the worker.</exception>
    public static NotificationDraft Proposed(TenantId tenant, CorrectionProposedV1 proposed, UserId recipient)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        if (!NotifiesProposal(proposed.Status))
        {
            throw new ArgumentException("Only a proposal of the employer notifies the worker (N-07).", nameof(proposed));
        }

        return OfWorkday(tenant, NotificationCatalog.CorrectionProposed, proposed.CorrectionId, proposed.WorkdayDate, recipient);
    }

    /// <summary>N-10 · Corrección aplicada sin acuerdo, one per correction.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="resolved">The event, of a resolution that notifies (<see cref="NotifiesResolution"/>).</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <exception cref="ArgumentException">The resolution does not notify the worker.</exception>
    public static NotificationDraft Resolved(TenantId tenant, CorrectionResolvedV1 resolved, UserId recipient)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (!NotifiesResolution(resolved.Status))
        {
            throw new ArgumentException("Only a correction applied without the agreement of the worker notifies them (N-10).", nameof(resolved));
        }

        return OfWorkday(tenant, NotificationCatalog.CorrectionEmployerResolved, resolved.CorrectionId, resolved.WorkdayDate, recipient);
    }

    /// <summary>
    /// N-08 · Recordatorio de corrección, one per correction, deadline and days before it (the remark of <see cref="CorrectionReminderDueV1"/>): a deadline
    /// moved later gets its reminders again.
    /// </summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="reminder">The event.</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <param name="zone">The zone of the worker (<c>PA-021-8</c>), where the last day to answer is written.</param>
    public static NotificationDraft Reminder(TenantId tenant, CorrectionReminderDueV1 reminder, UserId recipient, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(reminder);
        ArgumentNullException.ThrowIfNull(zone);
        var definition = NotificationCatalog.CorrectionReminder;
        var payload = new NotificationPayloadBuilder(definition)
            .Date(WorkdayDate, reminder.WorkdayDate)
            .Date(ResponseDeadline, LastDayToAnswer(reminder.ResponseDueAt, zone))
            .ToJson();
        var occurrence = string.Create(
            CultureInfo.InvariantCulture, $"{reminder.DaysBefore}|{InstantPattern.ExtendedIso.Format(reminder.ResponseDueAt)}");
        return NotificationDraft.Of(tenant, definition, recipient, reminder.CorrectionId, occurrence, payload, DeepLink(reminder.CorrectionId));
    }

    /// <summary>
    /// The last day the worker may answer, in <paramref name="zone"/>: the day whose end <paramref name="responseDueAt"/> is.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (<c>PA-021-8</c>): the deadline is the last instant of a day in the zone of the correction (TimeTracking,
    /// <c>CorrectionDeadline.ResponseDue</c>: the zone of its punch or of its work site), which Notifications cannot read (05 §3.4). The zone of the worker
    /// is that of their work site now, usually the same; if they moved to a site in another zone, the instant falls late on that day (a zone further west)
    /// or early on the next one (further east), and the plain date would promise them one more day than they have. So the instant is read half a day
    /// earlier: it names the same day in any zone less than twelve hours away, which every zone of Mexico is.
    /// </remarks>
    /// <param name="responseDueAt">The last instant the worker may answer.</param>
    /// <param name="zone">The zone of the worker.</param>
    public static LocalDate LastDayToAnswer(Instant responseDueAt, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return (responseDueAt - HalfADay).InZone(zone).Date;
    }

    private static NotificationDraft OfWorkday(
        TenantId tenant, NotificationEventDefinition definition, Guid correctionId, LocalDate workdayDate, UserId recipient)
    {
        var payload = new NotificationPayloadBuilder(definition).Date(WorkdayDate, workdayDate).ToJson();
        return NotificationDraft.Of(tenant, definition, recipient, correctionId, occurrence: string.Empty, payload, DeepLink(correctionId));
    }
}
