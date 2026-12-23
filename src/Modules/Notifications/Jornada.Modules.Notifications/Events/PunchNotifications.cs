using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// The notifications of the record of the worker (BLK-F1-021 part 21e-2; 09 §7.2): N-12 when a review validated a punch of theirs (RN-170) or a correction
/// invalidated a punch of theirs under review (RF-MAR-012 CA2; BLK-F1-027 part 27c-2), and N-14 when a workday of theirs lacks a punch (RN-025, RF-MAR-010). Pure: which events notify, the values of their in-app templates, the screen they open and the key
/// that keeps one notification per event.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (<c>PA-021-16</c>): both open the start page of the worker, <c>/mi</c> (09 §3.2, UX-010), the route the seed of 21d gives them. The web
/// does not have the history of 09 §3.2 (<c>/mi/historial</c>, UX-020 to UX-022) yet, where the day and its "¿Algo está mal?" are; the app translates the
/// route with its own navigation (BLK-F1-011). The events carry no date of the punch (N-12, <c>PA-021-5</c>), so no route of a day could be written for it.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the occurrence is the instant of the event (<see cref="Jornada.Application.IntegrationEventContext.OccurredAt"/>, written by the outbox
/// with the fact and the same in every delivery of its message). Each publication is a fact of its own: a punch validated, reopened and validated again is
/// two validations, and a missing punch filled and then opened again (its punch no longer counts) is two detections with the same row of
/// <c>att.MissingPunch</c>. The inbox keeps one delivery per message, and the id one notification per fact.
/// </para>
/// </remarks>
internal static class PunchNotifications
{
    /// <summary>The screen both open (<c>PA-021-16</c>).</summary>
    public const string DeepLink = "/mi";

    private const string WorkdayDate = "fecha_jornada";
    private const string MissingPunchType = "tipo_registro";

    /// <summary>
    /// Whether a change of status notifies the worker that a review validated it: only a punch under review that a manager or HR validated (RN-170; N-12).
    /// A validation of the system (<see cref="PunchStatusChangeReasonCode.AutoRevalidated"/>, RN-145), a review reopened or a punch sent to review by a signal
    /// notify no one; a punch under review invalidated by a correction is <see cref="NotifiesInvalidation"/>.
    /// </summary>
    /// <param name="changed">The event.</param>
    public static bool NotifiesReview(PunchStatusChangedV1 changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return changed.To == PunchStatusCode.Valid && changed.Reason == PunchStatusChangeReasonCode.ReviewValidated;
    }

    /// <summary>N-12 · Marcaje revisado, one per validation: the generic text of <c>PA-021-5</c>, without a value.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="changed">The event, of a validation by a review (<see cref="NotifiesReview"/>).</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <param name="occurredAt">When the change happened (the occurrence).</param>
    /// <exception cref="ArgumentException">The change does not notify the worker.</exception>
    public static NotificationDraft Reviewed(TenantId tenant, PunchStatusChangedV1 changed, UserId recipient, Instant occurredAt)
    {
        if (!NotifiesReview(changed))
        {
            throw new ArgumentException("Only a punch validated by a review notifies the worker (N-12).", nameof(changed));
        }

        var definition = NotificationCatalog.PunchReviewed;
        var payload = new NotificationPayloadBuilder(definition).ToJson();
        return NotificationDraft.Of(tenant, definition, recipient, changed.PunchId, Occurrence(occurredAt), payload, DeepLink);
    }

    /// <summary>
    /// Whether a change of status notifies the worker that their punch under review was invalidated (RF-MAR-012 CA2; N-12 invalidated, BLK-F1-027 part
    /// 27c-2): from <see cref="PunchStatusCode.UnderReview"/> to <see cref="PunchStatusCode.Invalidated"/> by a correction (RN-164, RN-180), accepted by the
    /// worker, approved at their request or resolved by HR.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (<c>PA-027-21</c>): a valid punch invalidated by a correction notifies no one here, because RF-MAR-012 CA2 speaks of the punch that
    /// leaves <c>UnderReview</c>, and N-12 is the result of a review; the worker already took part in its correction (N-07, or N-10 when HR resolved it).
    /// </remarks>
    /// <param name="changed">The event.</param>
    public static bool NotifiesInvalidation(PunchStatusChangedV1 changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return changed.From == PunchStatusCode.UnderReview && changed.To == PunchStatusCode.Invalidated
            && changed.Reason == PunchStatusChangeReasonCode.InvalidatedByCorrection;
    }

    /// <summary>N-12 invalidated · one per invalidation: the generic text, without a value (<c>PA-021-5</c>).</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="changed">The event, of a punch under review invalidated by a correction (<see cref="NotifiesInvalidation"/>).</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <param name="occurredAt">When the change happened (the occurrence).</param>
    /// <exception cref="ArgumentException">The change does not notify the worker.</exception>
    public static NotificationDraft Invalidated(TenantId tenant, PunchStatusChangedV1 changed, UserId recipient, Instant occurredAt)
    {
        if (!NotifiesInvalidation(changed))
        {
            throw new ArgumentException("Only a punch under review invalidated by a correction notifies the worker of its invalidation (N-12).", nameof(changed));
        }

        var definition = NotificationCatalog.PunchInvalidated;
        var payload = new NotificationPayloadBuilder(definition).ToJson();
        return NotificationDraft.Of(tenant, definition, recipient, changed.PunchId, Occurrence(occurredAt), payload, DeepLink);
    }

    /// <summary>
    /// N-14 · Falta un marcaje, one per detection: the type of the punch that is missing (<c>tipo_registro</c>, the name of its member) and the date of the
    /// workday (<c>fecha_jornada</c>, written with its weekday, <c>PA-021-6</c>). Its subject is the row of <c>att.MissingPunch</c> (the id of the event).
    /// </summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="detected">The event.</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <param name="occurredAt">When it was detected (the occurrence).</param>
    /// <exception cref="ArgumentException">
    /// The type is not one the template of N-14 names (a number no member has, or a member added after the template): no notice is written with a value the
    /// catalog does not know. The delivery of the event fails and is retried, never lost, until a version that knows it consumes it (ADR-011).
    /// </exception>
    public static NotificationDraft MissingPunch(TenantId tenant, MissingPunchDetectedV1 detected, UserId recipient, Instant occurredAt)
    {
        ArgumentNullException.ThrowIfNull(detected);
        var definition = NotificationCatalog.MissingPunchDetected;
        var payload = new NotificationPayloadBuilder(definition)
            .Choice(MissingPunchType, detected.Kind.ToString())
            .Date(WorkdayDate, detected.WorkdayDate)
            .ToJson();
        return NotificationDraft.Of(tenant, definition, recipient, detected.Id, Occurrence(occurredAt), payload, DeepLink);
    }

    private static string Occurrence(Instant occurredAt) => InstantPattern.ExtendedIso.Format(occurredAt);
}
