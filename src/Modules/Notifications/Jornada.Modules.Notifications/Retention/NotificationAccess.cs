using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Center;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Persistence;
using NodaTime;

namespace Jornada.Modules.Notifications.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>notif</c> (BLK-F1-033 part 33i-1a; 08 §4.10: the access to the notifications "Procede"): the
/// notification as its recipient received it and the status of its push and its e-mail, without data of anyone else; since part 33i-1d-2a, the notice of
/// each missing punch of the titular that escalated (08 §4.10, "Solicitudes": the access "Procede"), without its recipients.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (33i-1a): a notification is the titular's, but some tell them about the record of another person: N-09 (the answer of a worker to the
/// correction the titular proposed) and the escalated N-14 (the missing punch of a worker of the titular's team). Of those, the access delivers only what is
/// the titular's own (that they received it, when, its title, which inserts no variable, and whether they read it); the values, the body that writes them,
/// the deep link and the subject, which name the record of the other person, are withheld, and the record says so
/// (<c>thirdPartyDataWithheld</c>). An event this version does not know is withheld the same way (it fails closed); a new event of the catalog is withheld
/// until it is classified in <see cref="AboutTheRecipient"/>. <c>PREGUNTA ABIERTA</c> 36 of the note of BLK-F1-033.
/// </para>
/// <para>
/// Each value is the stored one: the values of the in-app template as an object (a payload that is not one flat object of strings, integers, booleans and
/// nulls goes as its text), and the instants in UTC to the millisecond. The in-app text is written as the center of the titular writes it
/// (<see cref="NotificationTexts"/>). Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class NotificationAccess
{
    /// <summary>Whether each event of the catalog is about the record of its recipient (true) or of another person (false).</summary>
    public static FrozenDictionary<NotificationEventCode, bool> AboutTheRecipient { get; } = new Dictionary<NotificationEventCode, bool>
    {
        [NotificationEventCode.CorrectionProposed] = true,
        [NotificationEventCode.CorrectionReminder] = true,

        // To whoever proposed the correction: the answer of the worker about their own record.
        [NotificationEventCode.CorrectionResponded] = false,
        [NotificationEventCode.CorrectionEmployerResolved] = true,
        [NotificationEventCode.PunchReviewed] = true,
        [NotificationEventCode.PunchInvalidated] = true,
        [NotificationEventCode.MissingPunchDetected] = true,

        // To the direct manager or to HR: the missing punch of a worker.
        [NotificationEventCode.MissingPunchEscalated] = false,
        [NotificationEventCode.AgreementPending] = true,
        [NotificationEventCode.ExportReady] = true,

        // The weekly summary of the titular (N-24), and to HR the case of objection of a worker (N-35; BLK-F1-028 part 28h-1).
        [NotificationEventCode.TimesheetReady] = true,
        [NotificationEventCode.TimesheetObjectionCaseOpened] = false,
    }.ToFrozenDictionary();

    /// <summary>The id of the item of a delivery, as its outcome digests it (<c>PA-021-18</c> c).</summary>
    public static string DeliveryId(Guid notificationId, string channel) => string.Create(CultureInfo.InvariantCulture, $"{notificationId:D}/{channel}");

    /// <summary>Whether the notification of <paramref name="eventCode"/> is about the record of its recipient; false for an event this version does not know.</summary>
    public static bool IsAboutTheRecipient(string eventCode) =>
        Enum.TryParse<NotificationEventCode>(eventCode, out var code) && code.ToString() == eventCode
        && AboutTheRecipient.TryGetValue(code, out var own) && own;

    /// <summary>The record of a notification.</summary>
    public static PersonalDataRecord Record(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var own = IsAboutTheRecipient(notification.EventCode);
        var text = NotificationTexts.Read(notification.TitleKey, notification.PayloadJson);
        var fields = new Dictionary<string, PersonalDataValue>(StringComparer.Ordinal)
        {
            ["eventCode"] = PersonalDataValue.Text(notification.EventCode),
            ["title"] = PersonalDataValue.Text(text.Title),
            ["isCritical"] = PersonalDataValue.Boolean(notification.IsCritical),
            ["subjectType"] = PersonalDataValue.Text(notification.SubjectType),
            ["createdAt"] = PersonalDataValue.Instant(Utc(notification.CreatedAtUtc)),
            ["deliverAfter"] = PersonalDataValue.Instant(Utc(notification.DeliverAfterUtc)),
            ["readAt"] = PersonalDataValue.Instant(notification.ReadAtUtc is { } read ? Utc(read) : null),
            ["expiresAt"] = PersonalDataValue.Instant(Utc(notification.ExpiresAtUtc)),
            ["thirdPartyDataWithheld"] = PersonalDataValue.Boolean(!own),
        };
        if (own)
        {
            fields["body"] = PersonalDataValue.Text(text.Body);
            fields["deepLink"] = PersonalDataValue.Text(notification.DeepLink);
            fields["subjectId"] = PersonalDataValue.Id(notification.SubjectId);
            fields["payload"] = Payload(notification.PayloadJson);
        }

        return new PersonalDataRecord(notification.Id.ToString("D"), fields);
    }

    /// <summary>The record of the push or the e-mail of a notification: its status, never a text, a token or an address (none is stored).</summary>
    public static PersonalDataRecord Record(NotificationDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        return new PersonalDataRecord(
            DeliveryId(delivery.NotificationId, delivery.Channel),
            new Dictionary<string, PersonalDataValue>(StringComparer.Ordinal)
            {
                ["notificationId"] = PersonalDataValue.Id(delivery.NotificationId),
                ["channel"] = PersonalDataValue.Text(delivery.Channel),
                ["status"] = PersonalDataValue.Text(delivery.Status),
                ["attempts"] = PersonalDataValue.WholeNumber(delivery.Attempts),
                ["providerMessageId"] = PersonalDataValue.Text(delivery.ProviderMessageId),
                ["lastErrorCode"] = PersonalDataValue.Text(delivery.LastErrorCode),
                ["sentAt"] = PersonalDataValue.Instant(delivery.SentAtUtc is { } sent ? Utc(sent) : null),
            });
    }

    /// <summary>The id of the item of a notice of an escalated missing punch: its key in the tenant, <c>{OccurrenceId}/{Channel}</c> (<c>…/Web</c>).</summary>
    public static string EscalationNoticeId(Guid occurrenceId, EscalationNoticeChannel channel) =>
        string.Create(CultureInfo.InvariantCulture, $"{occurrenceId:D}/{channel}");

    /// <summary>
    /// The notice of a missing punch of the titular that escalated (06 ENT-MissingPunchEscalationNotice; part 33i-1d-2a): which occurrence and row of
    /// Attendance it is about, the date of the workday and the type that is missing, the category of routing its event carried, and what happened to it
    /// (status, attempts, closing reason and when it was created, attempted, delivered and last changed). The date of the workday is a civil date; the rest
    /// of the times are instants in UTC to the millisecond.
    /// </summary>
    /// <remarks>
    /// Never delivered: the tenant and the worker, which the package names; who created or changed the row (<c>CreatedByUserId</c>,
    /// <c>UpdatedByUserId</c>: <see cref="DataCategory.Audit"/>, part 33i-1e); its version (<c>RowVersion</c>, a control of concurrency). The recipients are
    /// not stored here, and their notifications (N-14 escalated) are theirs: the access of the titular never reads them (<c>SUPUESTO</c> of part 33i-1a).
    /// <c>SUPUESTO</c> (part 33i-1d-2a; <c>PREGUNTA ABIERTA</c> 70 of the note of BLK-F1-033): the category of routing (<c>Manager</c> or <c>Hr</c>) and the
    /// attempts are delivered: they name no person, and the category is a hint of the event, never who received the notice.
    /// </remarks>
    public static PersonalDataRecord Record(MissingPunchEscalationNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return new PersonalDataRecord(
            EscalationNoticeId(notice.OccurrenceId, notice.Channel),
            new Dictionary<string, PersonalDataValue>(StringComparer.Ordinal)
            {
                ["occurrenceId"] = PersonalDataValue.Id(notice.OccurrenceId),
                ["channel"] = PersonalDataValue.Text(notice.Channel.ToString()),
                ["missingPunchId"] = PersonalDataValue.Id(notice.MissingPunchId),
                ["workdayDate"] = PersonalDataValue.Date(LocalDate.FromDateOnly(notice.WorkdayDate)),
                ["missingType"] = PersonalDataValue.Text(notice.MissingType.ToString()),
                ["recipientCategory"] = PersonalDataValue.Text(notice.RecipientCategory.ToString()),
                ["status"] = PersonalDataValue.Text(notice.Status.ToString()),
                ["attempts"] = PersonalDataValue.WholeNumber(notice.Attempts),
                ["lastAttemptAt"] = PersonalDataValue.Instant(notice.LastAttemptAtUtc is { } attempted ? Utc(attempted) : null),
                ["deliveredAt"] = PersonalDataValue.Instant(notice.DeliveredAtUtc is { } delivered ? Utc(delivered) : null),
                ["closedReason"] = PersonalDataValue.Text(notice.ClosedReason?.ToString()),
                ["createdAt"] = PersonalDataValue.Instant(Utc(notice.CreatedAtUtc)),
                ["updatedAt"] = PersonalDataValue.Instant(notice.UpdatedAtUtc is { } updated ? Utc(updated) : null),
            });
    }

    /// <summary>The values of the in-app template: one flat object of strings, integers, booleans and nulls, or else the stored text.</summary>
    internal static PersonalDataValue Payload(string payloadJson)
    {
        try
        {
            using var document = JsonDocument.Parse(payloadJson, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return PersonalDataValue.Text(payloadJson);
            }

            var values = new Dictionary<string, PersonalDataValue>(StringComparer.Ordinal);
            foreach (var member in document.RootElement.EnumerateObject())
            {
                if (Value(member.Value) is not { } value || !IsFieldName(member.Name))
                {
                    return PersonalDataValue.Text(payloadJson);
                }

                values.Add(member.Name, value);
            }

            return PersonalDataValue.Group(values);
        }
        catch (JsonException)
        {
            return PersonalDataValue.Text(payloadJson);
        }
    }

    private static PersonalDataValue? Value(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => PersonalDataValue.Text(element.GetString()),
        JsonValueKind.Number when element.TryGetInt64(out var integer) && Math.Abs(integer) <= PersonalDataValue.MaxSafeInteger => PersonalDataValue.WholeNumber(integer),
        JsonValueKind.True => PersonalDataValue.Boolean(true),
        JsonValueKind.False => PersonalDataValue.Boolean(false),
        JsonValueKind.Null => PersonalDataValue.Null,
        _ => null,
    };

    // The name of a variable of the catalog (fecha_jornada): a member under any other name makes the payload go as its text.
    private static bool IsFieldName(string name) =>
        name.Length is > 0 and <= 64 && char.IsAsciiLetterLower(name[0]) && name.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
