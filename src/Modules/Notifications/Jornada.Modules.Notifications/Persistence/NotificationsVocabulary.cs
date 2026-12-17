using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using NodaTime;

namespace Jornada.Modules.Notifications.Persistence;

/// <summary>
/// The values the columns of <c>notif</c> admit and the check constraints of its tables (06 §3.9; BLK-F1-021 part 21b), written from the catalog and the
/// types of part 21a, so a row the domain would not write cannot be inserted either, whoever writes it.
/// </summary>
/// <remarks>
/// Each check about an event or a channel lets through a value outside its vocabulary (<c>[EventCode] NOT IN (…) OR …</c>), so that the check of the
/// vocabulary is the one that refuses it: every check refuses exactly the rows that break its own rule.
/// </remarks>
internal static class NotificationsVocabulary
{
    /// <summary>How long a notification lives (06 ENT-Notification <c>ExpiresAtUtc</c>: 90 days, R-OPS; 06 §8, category <c>Notifications</c>).</summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-021 part 21b): an operational retention of 06, not a legal parameter (01 §5), so a constant like the 7 days of an export
    /// (D39). The default of 06 §8; if the retention policy of BLK-F1-033 (<c>compl.RetentionPolicy</c>) lets a tenant change it, the check is relaxed then.
    /// </remarks>
    public const int LifetimeDays = 90;

    /// <summary><see cref="LifetimeDays"/> as a duration.</summary>
    public static Duration Lifetime { get; } = Duration.FromDays(LifetimeDays);

    /// <summary>06 <c>EventCode</c> vc(64).</summary>
    public const int EventCodeLength = 64;

    /// <summary>06 <c>TitleKey</c> vc(96).</summary>
    public const int TitleKeyLength = 96;

    /// <summary>06 <c>DeepLink</c> vc(200).</summary>
    public const int DeepLinkLength = 200;

    /// <summary><c>SubjectType</c> vc(32), as in <c>req.ApprovalStep</c> (06 gives no length).</summary>
    public const int SubjectTypeLength = 32;

    /// <summary>06 <c>Channel</c> vc(8).</summary>
    public const int ChannelLength = 8;

    /// <summary>06 <c>Status</c> vc(16).</summary>
    public const int StatusLength = 16;

    /// <summary>06 <c>ProviderMessageId</c> vc(128).</summary>
    public const int ProviderMessageIdLength = 128;

    /// <summary>06 <c>LastErrorCode</c> vc(64).</summary>
    public const int LastErrorCodeLength = 64;

    /// <summary><c>EventCode</c>: the events of the catalog (09 §7.2).</summary>
    public static IReadOnlyList<string> EventCodes { get; } = [.. NotificationCatalog.All.Select(static definition => definition.EventCode)];

    /// <summary><c>Channel</c> of a delivery: push and e-mail (in-app is the notification itself; no SMS in the MVP, RF-NOT-001).</summary>
    public static IReadOnlyList<string> DeliveryChannels { get; } = [nameof(NotificationChannel.Push), nameof(NotificationChannel.Email)];

    /// <summary><c>Status</c> of a delivery (<see cref="DeliveryStatus"/>).</summary>
    public static IReadOnlyList<string> DeliveryStatuses { get; } = Enum.GetNames<DeliveryStatus>();

    /// <summary>
    /// Why a delivery of each channel is not attempted (<see cref="ChannelFallback"/>): a push because push is off (D60) or there is no token; an e-mail
    /// because e-mail is off (D58) or there is no address.
    /// </summary>
    public static IReadOnlyDictionary<NotificationChannel, IReadOnlyList<SkipReason>> SkipReasons { get; } =
        new Dictionary<NotificationChannel, IReadOnlyList<SkipReason>>
        {
            [NotificationChannel.Push] = [SkipReason.ChannelDisabled, SkipReason.NoPushToken],
            [NotificationChannel.Email] = [SkipReason.ChannelDisabled, SkipReason.NoEmailAddress],
        };

    /// <summary><c>CK_Notification_EventCode</c>.</summary>
    public static string EventCodeCheck { get; } = $"[EventCode] IN ({Quoted(EventCodes)})";

    /// <summary>
    /// <c>CK_Notification_TitleKey</c>: the key of an in-app template of its event in the catalog (<see cref="NotificationEventDefinition.TitleKey"/>,
    /// <c>PA-021-10</c>). A new version of a template adds its key with its migration, and the earlier one stays while a notification may name it.
    /// </summary>
    public static string TitleKeyCheck { get; } =
        $"[EventCode] NOT IN ({Quoted(EventCodes)}) OR "
        + string.Join(
            " OR ",
            NotificationCatalog.All
                .GroupBy(static definition => definition.EventCode, StringComparer.Ordinal)
                .Select(static group => $"([EventCode] = '{group.Key}' AND [TitleKey] IN ({Quoted(group.Select(static definition => definition.TitleKey))}))"));

    /// <summary><c>CK_Notification_IsCritical</c>: the flag of its event (09 §7.2; none of F1 is critical).</summary>
    public static string IsCriticalCheck { get; } = $"[EventCode] NOT IN ({Quoted(EventCodes)}) OR " + CriticalOfItsEvent();

    /// <summary><c>CK_Notification_Subject</c>: the subject of its event (<see cref="NotificationSubjects.Of"/>).</summary>
    public static string SubjectCheck { get; } =
        $"[EventCode] NOT IN ({Quoted(EventCodes)}) OR "
        + string.Join(
            " OR ",
            NotificationCatalog.All
                .GroupBy(static definition => NotificationSubjects.Of(definition.Code))
                .Select(static group => $"([SubjectType] = '{group.Key}' AND [EventCode] IN ({Quoted(group.Select(static definition => definition.EventCode))}))"));

    /// <summary>
    /// <c>CK_Notification_DeepLink</c>: a path of the application, of visible ASCII characters: it starts with one <c>/</c> and has no backslash, so it is
    /// never an absolute URL nor one a browser reads as such (<c>//host</c>, <c>/\host</c>), and a push never carries a link out of the application.
    /// </summary>
    public static string DeepLinkCheck { get; } =
        @"[DeepLink] LIKE '/%' AND [DeepLink] NOT LIKE '//%' AND [DeepLink] NOT LIKE '%\%' AND [DeepLink] NOT LIKE '%[^!-~]%'";

    /// <summary><c>CK_Notification_ExpiresAtUtc</c>: 90 days after its creation (06 ENT-Notification).</summary>
    public static string ExpiresAtCheck { get; } = $"[ExpiresAtUtc] = DATEADD(DAY, {LifetimeDays}, [CreatedAtUtc])";

    /// <summary><c>CK_NotificationDelivery_Channel</c>.</summary>
    public static string ChannelCheck { get; } = $"[Channel] IN ({Quoted(DeliveryChannels)})";

    /// <summary><c>CK_NotificationDelivery_Status</c>.</summary>
    public static string StatusCheck { get; } = $"[Status] IN ({Quoted(DeliveryStatuses)})";

    /// <summary><c>CK_NotificationDelivery_Sent</c>: the instant the provider accepted it, exactly when it was sent.</summary>
    public static string SentCheck { get; } =
        $"([Status] = '{DeliveryStatus.Sent}' AND [SentAtUtc] IS NOT NULL) OR ([Status] <> '{DeliveryStatus.Sent}' AND [SentAtUtc] IS NULL)";

    /// <summary>
    /// <c>CK_NotificationDelivery_Attempted</c>: a delivery sent or failed was attempted. A skipped one may have been attempted before: a push left without
    /// tokens on a retry (<see cref="ChannelFallback.AfterPush"/>).
    /// </summary>
    public static string AttemptedCheck { get; } = $"[Status] NOT IN ('{DeliveryStatus.Sent}', '{DeliveryStatus.Failed}') OR [Attempts] >= 1";

    /// <summary>
    /// <c>CK_NotificationDelivery_Skipped</c>: a skipped delivery says why with a reason of its channel (21a <c>SUPUESTO</c>: the reason goes in
    /// <c>LastErrorCode</c>), and a reason to skip is never the error of a delivery that was not skipped. <c>IS NOT NULL</c> is explicit: a CHECK rejects only
    /// FALSE, and <c>NULL IN (…)</c> is UNKNOWN, so without it a skipped delivery without a reason would pass.
    /// </summary>
    public static string SkippedCheck { get; } =
        $"[Channel] NOT IN ({Quoted(DeliveryChannels)}) OR "
        + $"([Status] = '{DeliveryStatus.Skipped}' AND [LastErrorCode] IS NOT NULL AND ("
        + string.Join(" OR ", SkipReasons.Select(static pair => $"([Channel] = '{pair.Key}' AND [LastErrorCode] IN ({Quoted(pair.Value.Select(static reason => reason.ToString()))}))"))
        + $")) OR ([Status] <> '{DeliveryStatus.Skipped}' AND ([LastErrorCode] IS NULL OR [LastErrorCode] NOT IN ({Quoted(Enum.GetNames<SkipReason>())})))";

    /// <summary>
    /// <c>CK_NotificationDelivery_LastErrorCode</c>: a code of letters and digits (<c>NoPushToken</c>, <c>InvalidToken</c>), never a message of the provider,
    /// an address or a token (no personal data, 08 PRV-029).
    /// </summary>
    public static string LastErrorCodeCheck { get; } = "[LastErrorCode] IS NULL OR (LEN([LastErrorCode]) > 0 AND [LastErrorCode] NOT LIKE '%[^A-Za-z0-9]%')";

    /// <summary><c>CK_NotificationDelivery_ProviderMessageId</c>: the provider names a message only after an attempt, with visible ASCII characters.</summary>
    public static string ProviderMessageIdCheck { get; } =
        "[ProviderMessageId] IS NULL OR ([Attempts] >= 1 AND LEN([ProviderMessageId]) > 0 AND [ProviderMessageId] NOT LIKE '%[^!-~]%')";

    /// <summary><c>MissingPunchEscalationNotice.Channel</c> vc(8) (06 ENT-MissingPunchEscalationNotice).</summary>
    public const int NoticeChannelLength = 8;

    /// <summary><c>MissingPunchEscalationNotice.MissingType</c> vc(16).</summary>
    public const int NoticeMissingTypeLength = 16;

    /// <summary><c>MissingPunchEscalationNotice.RecipientCategory</c> vc(8).</summary>
    public const int NoticeRecipientCategoryLength = 8;

    /// <summary><c>MissingPunchEscalationNotice.Status</c> vc(16).</summary>
    public const int NoticeStatusLength = 16;

    /// <summary><c>MissingPunchEscalationNotice.ClosedReason</c> vc(24).</summary>
    public const int NoticeClosedReasonLength = 24;

    /// <summary><c>CK_MissingPunchEscalationNotice_Channel</c>: the channels of a notice (today only <c>Web</c>).</summary>
    public static string NoticeChannelCheck { get; } = $"[Channel] IN ({Quoted(Enum.GetNames<EscalationNoticeChannel>())})";

    /// <summary><c>CK_MissingPunchEscalationNotice_MissingType</c>: the types of a missing punch of the event (<c>MissingPunchKind</c>, as 06 ENT-MissingPunch stores them).</summary>
    public static string NoticeMissingTypeCheck { get; } = $"[MissingType] IN ({Quoted(Enum.GetNames<MissingPunchKind>())})";

    /// <summary><c>CK_MissingPunchEscalationNotice_RecipientCategory</c>: <c>Manager</c> or <c>Hr</c>, the category of routing of the event.</summary>
    public static string NoticeRecipientCategoryCheck { get; } = $"[RecipientCategory] IN ({Quoted(Enum.GetNames<MissingPunchRecipient>())})";

    /// <summary><c>CK_MissingPunchEscalationNotice_Status</c>.</summary>
    public static string NoticeStatusCheck { get; } = $"[Status] IN ({Quoted(Enum.GetNames<EscalationNoticeStatus>())})";

    /// <summary><c>CK_MissingPunchEscalationNotice_Attempts</c>: an attempt that decided something counted, and set when it was.</summary>
    public static string NoticeAttemptsCheck { get; } =
        $"[Attempts] >= 0 AND ([Status] = '{EscalationNoticeStatus.Pending}' OR ([Attempts] >= 1 AND [LastAttemptAtUtc] IS NOT NULL))";

    /// <summary><c>CK_MissingPunchEscalationNotice_Delivered</c>: <c>DeliveredAtUtc</c> exactly when it is delivered.</summary>
    public static string NoticeDeliveredCheck { get; } =
        $"([Status] = '{EscalationNoticeStatus.Delivered}' AND [DeliveredAtUtc] IS NOT NULL) OR ([Status] <> '{EscalationNoticeStatus.Delivered}' AND [DeliveredAtUtc] IS NULL)";

    /// <summary>
    /// <c>CK_MissingPunchEscalationNotice_Closed</c>: a reason of the catalog exactly when it is closed. <c>IS NOT NULL</c> first: <c>NULL IN (...)</c> is
    /// unknown, and a CHECK lets an unknown pass.
    /// </summary>
    public static string NoticeClosedCheck { get; } =
        $"([Status] = '{EscalationNoticeStatus.Closed}' AND [ClosedReason] IS NOT NULL AND [ClosedReason] IN ({Quoted(Enum.GetNames<EscalationClosedReason>())})) "
        + $"OR ([Status] <> '{EscalationNoticeStatus.Closed}' AND [ClosedReason] IS NULL)";

    /// <summary>The filter of <c>IX_MissingPunchEscalationNotice_Retry</c> (06: the notices the reconciliation retries).</summary>
    public static string NoticeRetryFilter { get; } =
        $"[Status] IN ('{EscalationNoticeStatus.Pending}', '{EscalationNoticeStatus.Unroutable}')";

    /// <summary>The longest checkpoint of 06 ENT-MissingPunchReconciliation: its two properties take 96 characters (<c>ReconciliationCheckpoint</c>).</summary>
    public const int CheckpointMaxLength = 128;

    /// <summary>
    /// <c>CK_MissingPunchReconciliation_{column}</c>: none, or exactly what <c>ReconciliationCheckpoint.Write</c> writes (06
    /// ENT-MissingPunchReconciliation: "solo <c>{escalatedAt, occurrenceId}</c>"): an object of 128 characters at most with an instant of ISO 8601 in
    /// <c>escalatedAt</c> and an id in <c>occurrenceId</c>, that is character by character <c>{"escalatedAt":"…","occurrenceId":"…"}</c> with those two
    /// values, so no other key, order or space fits (a check cannot count the keys: it admits no subquery, so no <c>OPENJSON</c>). The equality of SQL
    /// Server ignores the spaces at the end, so the last character is the brace.
    /// </summary>
    /// <param name="column">The column of the checkpoint.</param>
    public static string CheckpointCheck(string column) =>
        $"[{column}] IS NULL OR (LEN([{column}]) <= {CheckpointMaxLength} AND ISJSON([{column}], OBJECT) = 1 "
        + $"AND TRY_CONVERT(datetimeoffset(7), JSON_VALUE([{column}], '$.escalatedAt'), 127) IS NOT NULL "
        + $"AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([{column}], '$.occurrenceId')) IS NOT NULL "
        + $"AND [{column}] = CONCAT(N'{{\"escalatedAt\":\"', JSON_VALUE([{column}], '$.escalatedAt'), N'\",\"occurrenceId\":\"', "
        + $"JSON_VALUE([{column}], '$.occurrenceId'), N'\"}}') AND RIGHT([{column}], 1) = N'}}')";

    /// <summary><c>CK_MissingPunchReconciliation_InitialCompleted</c>: a completed initial part keeps no checkpoint.</summary>
    public static string InitialCompletedCheck { get; } = "[InitialCompletedAtUtc] IS NULL OR [InitialCheckpointJson] IS NULL";

    /// <summary><c>CK_MissingPunchReconciliation_Attempts</c>: the failed runs in a row, and a code of error exactly while there is one.</summary>
    public static string ReconciliationAttemptsCheck { get; } =
        "[Attempts] >= 0 AND (([Attempts] = 0 AND [LastErrorCode] IS NULL) OR ([Attempts] > 0 AND [LastErrorCode] IS NOT NULL))";

    private static string CriticalOfItsEvent()
    {
        var critical = NotificationCatalog.All.Where(static definition => definition.IsCritical).Select(static definition => definition.EventCode).ToList();
        return critical.Count == 0 ? "[IsCritical] = 0" : $"[IsCritical] = CASE WHEN [EventCode] IN ({Quoted(critical)}) THEN 1 ELSE 0 END";
    }

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
