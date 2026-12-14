using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.SharedKernel;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// A notification as a consumer of an integration event decides it, before it is stored (05 §10.2 steps 2 to 4; BLK-F1-021 part 21e-1): its id, its event, its
/// recipient, what it is about, the values of its in-app template and the screen it opens. Pure: the consumer reads the recipient and the clock, and
/// <see cref="INotificationWriter"/> stores it with the deliveries that <see cref="PlanFor"/> gives for the channels of the environment.
/// </summary>
/// <param name="Id">The id of the notification, the same for every delivery of the event it comes from (<see cref="NotificationIds"/>).</param>
/// <param name="Definition">Its event in the catalog.</param>
/// <param name="Recipient">The user it is for.</param>
/// <param name="SubjectId">The id of its subject, as its integration event carries it.</param>
/// <param name="PayloadJson">The values of its in-app template (<see cref="NotificationPayloadBuilder"/>).</param>
/// <param name="DeepLink">The screen it opens: a path of the web (09 §3.2).</param>
internal sealed record NotificationDraft(
    Guid Id, NotificationEventDefinition Definition, UserId Recipient, Guid SubjectId, string PayloadJson, string DeepLink)
{
    /// <summary>
    /// What every recipient is taken to be reachable by when the notification is created: no push token (push and its tokens arrive with part 21h, D60) and
    /// an address, which the job of e-mail reads only when it sends (part 21f). With a channel off the plan skips it for
    /// <see cref="SkipReason.ChannelDisabled"/> before it reads the reach.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (parts 21e-1 and 21f): the tokens and the address are not read when the notification is created. With push and e-mail off (D58, D60,
    /// the default of every environment) everything arrives in-app, and the deliveries of the default channels are recorded as skipped with their reason
    /// (RF-NOT-001). With e-mail on, its delivery is pending, and the job of e-mail skips it with <see cref="SkipReason.NoEmailAddress"/> if the recipient has
    /// no confirmed address when it is due: the address is never stored in <c>notif</c>.
    /// </remarks>
    public static RecipientReach ReachAtCreation { get; } = new(ActivePushTokens: 0, HasEmailAddress: true);

    /// <summary>Its deliveries by push and e-mail with the channels of the environment turned on as <paramref name="switches"/> says.</summary>
    /// <param name="switches">The channels on (<see cref="Email.EmailDeliveryOptions.Switches"/>; <see cref="ChannelSwitches.Off"/> by default).</param>
    public DeliveryPlan PlanFor(ChannelSwitches switches) => ChannelFallback.Plan(Definition.DefaultChannels, ReachAtCreation, switches);

    /// <summary>The draft of a notification of <paramref name="definition"/> for <paramref name="recipient"/> about <paramref name="subjectId"/>.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="definition">The event in the catalog.</param>
    /// <param name="recipient">The user it is for.</param>
    /// <param name="subjectId">What it is about.</param>
    /// <param name="occurrence">
    /// What tells apart two notifications of the same event, subject and recipient (the days before the deadline of a reminder); empty when there is one.
    /// </param>
    /// <param name="payloadJson">The values of its in-app template.</param>
    /// <param name="deepLink">The screen it opens.</param>
    public static NotificationDraft Of(
        TenantId tenant, NotificationEventDefinition definition, UserId recipient, Guid subjectId, string occurrence, string payloadJson, string deepLink)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(occurrence);
        ArgumentNullException.ThrowIfNull(payloadJson);
        ArgumentNullException.ThrowIfNull(deepLink);
        if (subjectId == Guid.Empty)
        {
            throw new ArgumentException("A notification is about something: its subject has an id.", nameof(subjectId));
        }

        return new(
            NotificationIds.Of(tenant, definition.Code, subjectId, recipient, occurrence),
            definition,
            recipient,
            subjectId,
            payloadJson,
            deepLink);
    }
}

/// <summary>
/// The deterministic id of a notification born of an integration event (BLK-F1-021 part 21e-1): a UUIDv5 (RFC 9562 §5.5) of
/// <c>TenantId|EventCode|SubjectId|RecipientUserId|occurrence</c>. Each delivery of the event, and each event that repeats one already notified (a job of
/// reminders runs at least once), finds the same id, so the key of <c>notif.Notification</c> keeps one notification per event and recipient.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (<c>PA-021-17</c>): an exception to the UUIDv7 of 06 §1, as 06 itself makes for <c>att.Incident</c> and <c>att.MissingPunch</c>: the
/// inbox (ADR-011) keeps one delivery per message, but not one notification per event when the same event comes in two messages. The id is still opaque
/// (<c>PA-021-11</c>): it is a hash, and it says less than a UUIDv7, which reveals its instant.
/// </remarks>
internal static class NotificationIds
{
    /// <summary>The namespace of the ids of <c>notif.Notification</c>: fixed, so an id never changes between versions.</summary>
    public static readonly Guid Namespace = Guid.Parse("cb6cb6ec-5081-4cfa-b148-1db3c093d9e3");

    /// <summary>The id of the notification of <paramref name="code"/> about <paramref name="subjectId"/> for <paramref name="recipient"/>.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="code">The event of the catalog.</param>
    /// <param name="subjectId">What it is about.</param>
    /// <param name="recipient">The user it is for.</param>
    /// <param name="occurrence">What tells apart two notifications of the same event, subject and recipient; empty when there is one.</param>
    public static Guid Of(TenantId tenant, NotificationEventCode code, Guid subjectId, UserId recipient, string occurrence)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return V5(Namespace, $"{tenant.Value:D}|{code}|{subjectId:D}|{recipient.Value:D}|{occurrence}");
    }

    /// <summary>A UUIDv5 (RFC 9562 §5.5): the first 16 bytes of the SHA-1 of the namespace (in network order) and the name in UTF-8, with its version and variant.</summary>
    /// <remarks>The same as the ids of <c>att.MissingPunch</c> (Attendance); a module cannot reference another one's code (05 §3.4), so it is repeated here.</remarks>
    public static Guid V5(Guid nameSpace, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var input = new byte[16 + Encoding.UTF8.GetByteCount(name)];
        nameSpace.TryWriteBytes(input, bigEndian: true, out _);
        Encoding.UTF8.GetBytes(name, input.AsSpan(16));
#pragma warning disable CA5350 // SHA-1 is the hash RFC 9562 fixes for a UUIDv5; it names a row, it protects nothing.
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(input, hash);
#pragma warning restore CA5350
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }
}
