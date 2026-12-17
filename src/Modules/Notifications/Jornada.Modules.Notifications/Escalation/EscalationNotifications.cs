using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Persistence;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>The notification of the notice of an escalated missing punch to one recipient (N-14 escalado; BLK-F1-021 part 21g-1).</summary>
internal static class EscalationNotifications
{
    private const string WorkdayDate = "fecha_jornada";
    private const string MissingPunchType = "tipo_registro";

    /// <summary>
    /// The notification of <paramref name="recipient"/>: about the occurrence (<c>SubjectType</c> <c>MissingPunchOccurrence</c>, <c>SubjectId</c> =
    /// <c>OccurrenceId</c>, 06 ENT-MissingPunchEscalationNotice), with the type of the punch and the date of the workday, and a link to the workday of the
    /// worker. One per occurrence and recipient: its id carries no instant, so a second delivery finds it.
    /// </summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="occurrence">The occurrence.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="workdayDate">The date of the workday.</param>
    /// <param name="kind">The type of the punch that is missing.</param>
    /// <param name="recipient">The manager or the user of HR.</param>
    public static NotificationDraft Notice(TenantId tenant, Guid occurrence, EmployeeId employee, LocalDate workdayDate, MissingPunchKind kind, UserId recipient)
    {
        var definition = NotificationCatalog.MissingPunchEscalated;
        var payload = new NotificationPayloadBuilder(definition)
            .Choice(MissingPunchType, kind.ToString())
            .Date(WorkdayDate, workdayDate)
            .ToJson();
        return NotificationDraft.Of(tenant, definition, recipient, occurrence, occurrence: string.Empty, payload, DeepLink(employee, workdayDate));
    }

    /// <summary>
    /// The workday of the worker for a manager or HR (UX-055): the resource of 07 <c>/employees/{employeeId}/workdays/{workdayDate}</c>.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (<c>PA-021-27</c>, after <c>PA-021-16</c>): 09 §3 gives UX-055 no route of the web ("Personas de mi equipo → Jornada de un
    /// trabajador", "Personas → Ficha → Jornada"), and the web does not have that screen yet; the link is the neutral route of its resource in 07, which
    /// each client translates to its screen (the web opens its page "no encontrada" until it has one). Only ids and the date, never a name.
    /// </remarks>
    /// <param name="employee">The worker.</param>
    /// <param name="workdayDate">The date of the workday.</param>
    public static string DeepLink(EmployeeId employee, LocalDate workdayDate) =>
        string.Create(CultureInfo.InvariantCulture, $"/employees/{employee.Value:D}/workdays/{LocalDatePattern.Iso.Format(workdayDate)}");
}

/// <summary>
/// The opaque reference of a notice in the minimized alert of 05 §16 (RN-025: "solo el tenant, un conteo y una referencia opaca"): the first 12 bytes, in
/// lowercase hexadecimal, of the SHA-256 of <c>jornada/missing-punch-escalation-notice/v1|{tenant}|{occurrence}|{channel}</c>. It names no person and
/// cannot be turned back into the occurrence; whoever operates the tenant finds the notice by computing it over its notices <c>Unroutable</c>, in SQL
/// too (the text is ASCII: <c>HASHBYTES('SHA2_256', ...)</c> over a <c>varchar</c> gives the same bytes).
/// </summary>
internal static class EscalationNoticeReference
{
    /// <summary>The prefix of the text hashed, with its version.</summary>
    public const string Prefix = "jornada/missing-punch-escalation-notice/v1";

    /// <summary>The reference of the notice of <paramref name="occurrence"/> on <paramref name="channel"/> in <paramref name="tenant"/>.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="occurrence">The occurrence.</param>
    /// <param name="channel">The channel.</param>
    public static string Of(TenantId tenant, Guid occurrence, EscalationNoticeChannel channel)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{Prefix}|{tenant.Value:D}|{occurrence:D}|{channel}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 12);
    }
}

/// <summary>
/// The minimized operational alert of 05 §16 for a notice without a recipient (RN-025, D59): a counter of the <c>Jornada</c> meter by tenant and event, and
/// a warning with the tenant, a count and the opaque reference; never a name, a punch, a date, the worker or the occurrence.
/// </summary>
/// <remarks>
/// <c>PREGUNTA ABIERTA</c> (<c>PA-021-29</c>): no rule of alerts exists in the infrastructure as code; the rule of Azure Monitor over this counter (or over
/// the event <see cref="UnroutableEventId"/> of the logs) is for operations to create, and so the threshold and who it pages.
/// </remarks>
internal static partial class EscalationNoticeAlerts
{
    /// <summary>The name of the counter of notices left without a recipient.</summary>
    public const string UnroutableName = "notification.escalation.unroutable";

    /// <summary>The event id of the warning of a notice left without a recipient.</summary>
    public const int UnroutableEventId = 2114;

    /// <summary>The counter of notices left without a recipient, by tenant and event.</summary>
    public static readonly Counter<long> UnroutableNotices = JornadaTelemetry.Meter.CreateCounter<long>(
        UnroutableName, unit: "{notice}", description: "Notices of an escalated missing punch left without an authorized recipient (RN-025, 05 §16).");

    /// <summary>One notice of the tenant is left without a recipient: the counter and the warning.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="tenant">The tenant.</param>
    /// <param name="reference">The opaque reference of the notice (<see cref="EscalationNoticeReference"/>).</param>
    public static void Unroutable(ILogger logger, TenantId tenant, string reference) => Unroutable(logger, tenant, 1, reference);

    /// <summary>
    /// <paramref name="count"/> notices of the tenant are left without a recipient in one run of the reconciliation (part 21g-2): the counter grows by the
    /// count and one warning names the count and the reference of the first of them, so a notice retried every hour does not raise a warning each time.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="tenant">The tenant.</param>
    /// <param name="count">How many notices, at least one.</param>
    /// <param name="reference">The opaque reference of the first of them (<see cref="EscalationNoticeReference"/>).</param>
    public static void Unroutable(ILogger logger, TenantId tenant, int count, string reference)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        UnroutableNotices.Add(
            count,
            new KeyValuePair<string, object?>(JornadaTelemetry.Tags.TenantId, tenant.Value.ToString("D", CultureInfo.InvariantCulture)),
            new KeyValuePair<string, object?>(JornadaTelemetry.Tags.NotificationEvent, nameof(NotificationEventCode.MissingPunchEscalated)));
        LogUnroutable(logger, tenant, count, reference);
    }

    [LoggerMessage(EventId = UnroutableEventId, Level = LogLevel.Warning,
        Message = "Notices of an escalated missing punch without an authorized recipient in tenant {Tenant}: {Count}; reference {Reference}.")]
    private static partial void LogUnroutable(ILogger logger, TenantId tenant, int count, string reference);

    /// <summary>The name of the counter of deliveries of the reconciliation that failed.</summary>
    public const string ReconciliationFailedName = "notification.escalation.reconciliation_failed";

    /// <summary>The event id of the warning of the deliveries of a run of the reconciliation that failed.</summary>
    public const int ReconciliationFailedEventId = 2121;

    /// <summary>The counter of deliveries of the reconciliation that failed, by tenant and event.</summary>
    public static readonly Counter<long> ReconciliationFailures = JornadaTelemetry.Meter.CreateCounter<long>(
        ReconciliationFailedName,
        unit: "{delivery}",
        description: "Deliveries of the reconciliation of the notices of an escalated missing punch that failed, rolled back on their own (RN-025, 05 §16).");

    /// <summary>
    /// <paramref name="count"/> deliveries of one run of the reconciliation of the tenant failed and were rolled back on their own (part 21g-2): the counter
    /// grows by the count and one warning names the count and the code of the first failure (the name of the type of its exception), never its message, the
    /// occurrence nor the worker. A later run attempts them again.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="tenant">The tenant.</param>
    /// <param name="count">How many deliveries, at least one.</param>
    /// <param name="errorCode">The code of the first failure (<see cref="MissingPunchNoticeReconciliationJob.ErrorCode"/>).</param>
    public static void ReconciliationFailed(ILogger logger, TenantId tenant, int count, string errorCode)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ReconciliationFailures.Add(
            count,
            new KeyValuePair<string, object?>(JornadaTelemetry.Tags.TenantId, tenant.Value.ToString("D", CultureInfo.InvariantCulture)),
            new KeyValuePair<string, object?>(JornadaTelemetry.Tags.NotificationEvent, nameof(NotificationEventCode.MissingPunchEscalated)));
        LogReconciliationFailed(logger, tenant, count, errorCode);
    }

    [LoggerMessage(EventId = ReconciliationFailedEventId, Level = LogLevel.Warning,
        Message = "Deliveries of the reconciliation of escalated notices that failed in tenant {Tenant}: {Count}; the first one {ErrorCode}; a later run retries them.")]
    private static partial void LogReconciliationFailed(ILogger logger, TenantId tenant, int count, string errorCode);

    /// <summary>What a delivery did, by its code only.</summary>
    [LoggerMessage(EventId = 2115, Level = LogLevel.Information, Message = "Delivery of a notice of an escalated missing punch: {Outcome}.")]
    public static partial void Attempted(ILogger logger, EscalationDeliveryOutcome outcome);
}
