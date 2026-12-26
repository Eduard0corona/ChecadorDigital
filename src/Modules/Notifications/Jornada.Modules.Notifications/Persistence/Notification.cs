using Jornada.SharedKernel;

namespace Jornada.Modules.Notifications.Persistence;

/// <summary>
/// A row of <c>notif.Notification</c> (06 ENT-Notification, RF-NOT-002, ADR-013): a notification of one recipient, which is itself the in-app channel (in
/// Mexico, D12); its push and e-mail are its <see cref="NotificationDelivery"/> rows. It lives 90 days (<see cref="ExpiresAtUtc"/>, R-OPS) and the retention
/// deletes it then (06 §8), after asking whether a legal hold keeps it (D28).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (<c>PA-021-10</c>, BLK-F1-021 part 21b): the in-app text is not stored. It is built when read, from the in-app template that
/// <see cref="TitleKey"/> names in the catalog (<c>Templates/NotificationCatalog.cs</c>) and the values of <see cref="PayloadJson"/>, so a template versioned
/// in the repository reads a notification the same for as long as it lives.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 21b): <c>Suppressible</c> in db/security, not one of the classes 06 §5.1 lists for <c>notif</c> (none): the application inserts
/// and reads a notification and only marks it read (<see cref="ReadAtUtc"/> and the <c>[C]</c> update columns). The retention role has no direct DML on it
/// since BLK-F1-033 part 33g-1f-2b: its suppression goes only by the signed boundary <c>retention.usp_SuppressNotifications</c>, which refuses it today.
/// </para>
/// </remarks>
internal sealed class Notification : ITenantOwned
{
    /// <summary>UUIDv7 of the server; the opaque id a push or an e-mail carries (<c>nid</c>, 09 §7.1; <c>PA-021-11</c>).</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The user it is for (<c>identity.User</c>); a notification is read only by its recipient (07 API-Notifications: <c>/me/notifications</c>).</summary>
    public UserId RecipientUserId { get; set; }

    /// <summary><see cref="Domain.Templating.NotificationEventCode"/>, as the catalog of 09 §7.2 names it (<see cref="Domain.Templating.NotificationEventDefinition.EventCode"/>).</summary>
    public string EventCode { get; set; } = string.Empty;

    /// <summary>Whether it ignores the disconnection window (RN-150): the flag of its event in the catalog.</summary>
    public bool IsCritical { get; set; }

    /// <summary>
    /// The key of the in-app template it is read with (<see cref="Domain.Templating.NotificationEventDefinition.TitleKey"/>: its event and the version of its
    /// template, <c>CorrectionProposed.v1</c>).
    /// </summary>
    public string TitleKey { get; set; } = string.Empty;

    /// <summary>
    /// The values of the variables of its in-app template, as a JSON object (06 <b>DP</b>: they carry the details of a person's record, such as the date of a
    /// workday). Each value keeps the classification of its variable in the catalog (<see cref="Domain.Templating.VariableClassification"/>); none of them
    /// leaves Mexico, since push and e-mail read only public variables (PRV-029, D22, D26). Each value is the raw one, by the name of its variable
    /// (<see cref="Domain.Templating.NotificationPayload"/>, BLK-F1-021 part 21c).
    /// </summary>
    public string PayloadJson { get; set; } = string.Empty;

    /// <summary>The screen it opens, as a path of the application (<c>/…</c>, never a URL): it goes in the push (05 §10.1), so it names no person.</summary>
    public string DeepLink { get; set; } = string.Empty;

    /// <summary><see cref="Domain.NotificationSubjectType"/>: the subject of its event (<see cref="Domain.NotificationSubjects.Of"/>).</summary>
    public string SubjectType { get; set; } = string.Empty;

    /// <summary>The id of its subject, as its integration event carries it.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>
    /// When it is delivered (the disconnection window, RN-150, BLK-F2-007; until then, its creation): its push and e-mail are sent, and it appears in the
    /// in-app center of its recipient (<c>SUPUESTO</c> of BLK-F1-021 part 21c, <c>Center/MyNotifications.cs</c>).
    /// </summary>
    public DateTime DeliverAfterUtc { get; set; }

    /// <summary>When its recipient read it; null while unread (RF-NOT-002 CA1).</summary>
    public DateTime? ReadAtUtc { get; set; }

    /// <summary>Its creation plus <see cref="NotificationsVocabulary.Lifetime"/> (06: 90 days, R-OPS).</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>The block <c>[C]</c> of 06 §1.4.</summary>
    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
