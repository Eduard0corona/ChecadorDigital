using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;

namespace Jornada.Modules.Notifications.Events;

/// <summary>
/// N-25 · Convenio nuevo pendiente → each worker of the employer who must accept it (BLK-F1-021 part 21e-2; 09 §7.2, RN-189, PRV-007, RF-ADM-013 CA1). Pure:
/// which publications notify, the notification of each recipient, the screen it opens and the key that keeps one per version and worker.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c>: a version that everyone must accept notifies every worker in force at the employer (<c>Recipients.ListWorkersOfEmployerAsync</c>):
/// the first version (nobody accepted any) and every substantial one ("Todas las personas tendrán que aceptarlo de nuevo", UX-097; PRV-007;
/// <c>DocumentVersions.Pending</c> of Compliance), whether or not they accepted an earlier one. A minor version is pending only for those who never accepted
/// one, whom Notifications cannot tell apart (05 §3.4: it does not read the standings of Compliance); they were told of the version they owe while they were
/// in force. So a minor version notifies no one until the owner decides (<c>PA-021-20</c>).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (<c>PA-021-16</c>): it opens the documents of the worker, <c>/mi/documentos</c> (09 §3.2, UX-042), where the agreement waits for their
/// answer; the notification never answers it (D14: no tacit acceptance).
/// </para>
/// </remarks>
internal static class AgreementNotifications
{
    /// <summary>The screen it opens (<c>PA-021-16</c>).</summary>
    public const string DeepLink = "/mi/documentos";

    /// <summary>Whether the publication of a version asks every worker of the employer for an answer: the first one and every substantial one.</summary>
    /// <param name="published">The event.</param>
    public static bool NotifiesPublication(AgreementVersionPublishedV1 published)
    {
        ArgumentNullException.ThrowIfNull(published);
        return published.IsSubstantial || published.VersionNumber == 1;
    }

    /// <summary>N-25 for one worker, one per version and recipient: a version republished in another message finds the same id.</summary>
    /// <param name="tenant">The tenant of the event.</param>
    /// <param name="published">The event, of a publication that notifies (<see cref="NotifiesPublication"/>).</param>
    /// <param name="recipient">The user of the worker.</param>
    /// <exception cref="ArgumentException">The publication asks no one for an answer.</exception>
    public static NotificationDraft Pending(TenantId tenant, AgreementVersionPublishedV1 published, UserId recipient)
    {
        if (!NotifiesPublication(published))
        {
            throw new ArgumentException("Only a version every worker must accept notifies them (N-25).", nameof(published));
        }

        var definition = NotificationCatalog.AgreementPending;
        var payload = new NotificationPayloadBuilder(definition).ToJson();
        return NotificationDraft.Of(tenant, definition, recipient, published.AgreementVersionId, occurrence: string.Empty, payload, DeepLink);
    }
}
