using System.Diagnostics.Metrics;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.SharedKernel.Telemetry;
using NodaTime;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// The metrics of the deliveries of the notifications (05 §10.2 step 6, §16: <c>notification.delivery.latency</c> by channel; RNF-021: "métricas de entrega
/// por evento"; TST-115; BLK-F1-021 part 21f), on the one meter of the platform.
/// </summary>
/// <remarks>
/// Two tags, both of closed values: <c>channel</c> (<c>email</c>; push arrives with part 21h) and <c>notification.event</c> (the code of the event in the
/// catalog of 09 §7.2). No tenant, no recipient, no notification: the alert of RNF-021 is per event and channel.
/// </remarks>
internal static class NotificationDeliveryMetrics
{
    /// <summary>The name of the instrument (05 §16).</summary>
    public const string LatencyName = "notification.delivery.latency";

    /// <summary>The value of <c>channel</c> for e-mail.</summary>
    public const string EmailChannel = "email";

    /// <summary>
    /// From the delivery of a notification (06 <c>DeliverAfterUtc</c>: its creation until the disconnection window of BLK-F2-007) to the moment the provider
    /// accepted it, in milliseconds (05 §10.2 step 6: "p95 entrega al proveedor").
    /// </summary>
    public static readonly Histogram<double> Latency = JornadaTelemetry.Meter.CreateHistogram<double>(
        LatencyName, unit: "ms", description: "Time from the delivery of a notification to its acceptance by the provider, by channel and event.");

    /// <summary>Records the latency of an e-mail the provider accepted.</summary>
    /// <param name="eventCode">The event of the notification (<see cref="NotificationEventDefinition.EventCode"/>).</param>
    /// <param name="deliverAfter">When the notification was delivered.</param>
    /// <param name="accepted">When the provider accepted the e-mail.</param>
    public static void RecordEmail(string eventCode, Instant deliverAfter, Instant accepted)
    {
        ArgumentException.ThrowIfNullOrEmpty(eventCode);
        Latency.Record(
            Math.Max(0, (accepted - deliverAfter).TotalMilliseconds),
            new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Channel, EmailChannel),
            new KeyValuePair<string, object?>(JornadaTelemetry.Tags.NotificationEvent, eventCode));
    }
}
