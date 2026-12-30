using System.Globalization;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// The notifications of the weekly summary (BLK-F1-028 part 28h-1; 09 §7.2): N-24 to the worker when a version of their summary is issued (RN-169, D37),
/// and N-35 to HR of the scope of the worker when their objection opens its one case (D29). Pure: which events are well formed, the values of their in-app
/// templates, the screen they open and the key that keeps one notification per fact and recipient.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 28h-1): the values are only the week the event carries (<c>semana_inicio</c> and <c>semana_fin</c> = the first date plus six,
/// RN-006), in-app only; never the content of the summary, the term, the objected dates nor a name (07 §5.2 does not carry them; D26, PRV-029). The push and
/// the e-mail carry no value at all (TST-075).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 28h-1): the occurrence is empty. Each version of a summary is issued once (a new version is a new id, RN-169) and each case is
/// opened once (D29), so the subject and the recipient already make one notification per fact; the same event delivered again, in the same message or in
/// another one, finds the same id and the writer does not insert it twice.
/// </para>
/// </remarks>
internal static class TimesheetNotifications
{
    private const string WeekStart = "semana_inicio";
    private const string WeekEnd = "semana_fin";

    /// <summary>
    /// Whether <paramref name="issued"/> names what N-24 needs: the version and the worker. An event with an empty id is a defect of its producer, never a
    /// version of anyone, and writes nothing (<see cref="NotCreatedReason.MalformedEvent"/>).
    /// </summary>
    /// <param name="issued">The event.</param>
    public static bool IsWellFormed(TimesheetIssuedV1 issued)
    {
        ArgumentNullException.ThrowIfNull(issued);
        return issued.TimesheetId != Guid.Empty && issued.EmployeeId.Value != Guid.Empty;
    }

    /// <summary>
    /// Whether <paramref name="opened"/> names what N-35 needs: the case, the version objected and the worker. An event with an empty id writes nothing
    /// (<see cref="NotCreatedReason.MalformedEvent"/>).
    /// </summary>
    /// <param name="opened">The event.</param>
    public static bool IsWellFormed(TimesheetObjectionCaseOpenedV1 opened)
    {
        ArgumentNullException.ThrowIfNull(opened);
        return opened.ObjectionCaseId != Guid.Empty && opened.TimesheetId != Guid.Empty && opened.EmployeeId.Value != Guid.Empty
            && opened.ObjectionCaseId != opened.TimesheetId;
    }

    /// <summary>The screen of a version of the weekly summary of the worker (09 §3.2 <c>/mi/semana/{id}</c>, UX-024; the route of part 28g-1).</summary>
    /// <param name="timesheet">The version.</param>
    public static string TimesheetLink(Guid timesheet) => string.Create(CultureInfo.InvariantCulture, $"/mi/semana/{timesheet:D}");

    /// <summary>The screen of a case of objection for HR (the route of part 28g-2b-2, <c>/asistencia/casos-objecion/{caseId}</c>).</summary>
    /// <param name="objectionCase">The case.</param>
    public static string ObjectionCaseLink(Guid objectionCase) => string.Create(CultureInfo.InvariantCulture, $"/asistencia/casos-objecion/{objectionCase:D}");

    /// <summary>N-24 · Resumen semanal listo, one per version and worker: the first and the last date of its week; its subject is the version.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="issued">The event, well formed (<see cref="IsWellFormed(TimesheetIssuedV1)"/>).</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <exception cref="ArgumentException">The event is not well formed.</exception>
    public static NotificationDraft Ready(TenantId tenant, TimesheetIssuedV1 issued, UserId recipient)
    {
        if (!IsWellFormed(issued))
        {
            throw new ArgumentException("N-24 needs the version and the worker of the event.", nameof(issued));
        }

        var definition = NotificationCatalog.TimesheetReady;
        return NotificationDraft.Of(tenant, definition, recipient, issued.TimesheetId, string.Empty, Week(definition, issued.WeekStart), TimesheetLink(issued.TimesheetId));
    }

    /// <summary>N-35 · Objeción de un resumen semanal, one per case and user of HR: the first and the last date of its week; its subject is the case.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="opened">The event, well formed (<see cref="IsWellFormed(TimesheetObjectionCaseOpenedV1)"/>).</param>
    /// <param name="recipient">A user of HR of the scope of the worker (<see cref="IRecipientQueries.ListObjectionCaseHrAsync"/>).</param>
    /// <exception cref="ArgumentException">The event is not well formed.</exception>
    public static NotificationDraft CaseOpened(TenantId tenant, TimesheetObjectionCaseOpenedV1 opened, UserId recipient)
    {
        if (!IsWellFormed(opened))
        {
            throw new ArgumentException("N-35 needs the case, the version and the worker of the event.", nameof(opened));
        }

        var definition = NotificationCatalog.TimesheetObjectionCaseOpened;
        return NotificationDraft.Of(
            tenant, definition, recipient, opened.ObjectionCaseId, string.Empty, Week(definition, opened.WeekStart), ObjectionCaseLink(opened.ObjectionCaseId));
    }

    /// <summary>The last date of the week that starts on <paramref name="weekStart"/> (RN-006: seven dates).</summary>
    /// <param name="weekStart">The first date.</param>
    public static LocalDate LastDate(LocalDate weekStart) => weekStart.PlusDays(ObjectionCaseHrRecipients.DaysOfTheWeek - 1);

    private static string Week(NotificationEventDefinition definition, LocalDate weekStart) =>
        new NotificationPayloadBuilder(definition).Date(WeekStart, weekStart).Date(WeekEnd, LastDate(weekStart)).ToJson();
}
