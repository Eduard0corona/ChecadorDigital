using System.Collections.Frozen;
using System.Globalization;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// Writes the e-mail of a stored notification (05 §10.1, §10.3; ADR-013 decision 3; BLK-F1-021 part 21f): the e-mail template of its event in the catalog,
/// which its <c>TitleKey</c> names, with only its link. The template reads only public variables (TST-075), so the e-mail carries nothing of the person; the
/// values of <c>PayloadJson</c> (in-app) are not read.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (<c>PA-021-11</c>): the link is the inbox of the web with the opaque id of the notification, <c>{origen}/mi/notificaciones?nid={id}</c>.
/// The id is a UUIDv5 (<see cref="NotificationIds"/>): it says nothing of the person nor of the event, and the web asks to sign in before it shows anything
/// (ADR-013 decision 3). Today the inbox lists the notification; opening it by its <c>nid</c> is for the web (<c>PA-021-22</c>).
/// </remarks>
internal static class EmailComposer
{
    /// <summary>The path of the inbox of the web that the link opens (the route <c>/mi/notificaciones</c> of the web, BLK-F1-021 part 21d).</summary>
    public const string InboxPath = "/mi/notificaciones";

    /// <summary>The name of the parameter of the link with the opaque id of the notification (09 §7.1: <c>nid</c>).</summary>
    public const string NotificationIdParameter = "nid";

    private static readonly FrozenDictionary<string, NotificationEventDefinition> ByTitleKey =
        NotificationCatalog.All.ToFrozenDictionary(static definition => definition.TitleKey, StringComparer.Ordinal);

    /// <summary>
    /// The <c>TitleKey</c> of the catalog of this version of the code: a notification written with a template of a later version (read by the code N-1,
    /// ADR-016) is left for that version, which knows its template.
    /// </summary>
    public static IReadOnlyList<string> KnownTitleKeys { get; } = [.. ByTitleKey.Keys.Order(StringComparer.Ordinal)];

    /// <summary>The link of the e-mail of a notification.</summary>
    /// <param name="webOrigin">The https origin of the web.</param>
    /// <param name="notificationId">The id of the notification.</param>
    public static Uri LinkOf(Uri webOrigin, Guid notificationId)
    {
        ArgumentNullException.ThrowIfNull(webOrigin);
        return new Uri(webOrigin, string.Create(CultureInfo.InvariantCulture, $"{InboxPath}?{NotificationIdParameter}={notificationId:D}"));
    }

    /// <summary>The e-mail of the notification <paramref name="notificationId"/>, written with the template its <paramref name="titleKey"/> names.</summary>
    /// <param name="titleKey">Its <c>TitleKey</c>, one of <see cref="KnownTitleKeys"/>.</param>
    /// <param name="notificationId">Its id.</param>
    /// <param name="webOrigin">The https origin of the web.</param>
    /// <param name="to">Who it goes to.</param>
    /// <exception cref="ArgumentException">The key names no template of the catalog, or its event has no e-mail template.</exception>
    public static OutgoingEmail Compose(string titleKey, Guid notificationId, Uri webOrigin, EmailRecipientAddress to)
    {
        ArgumentNullException.ThrowIfNull(titleKey);
        ArgumentNullException.ThrowIfNull(to);
        if (!ByTitleKey.TryGetValue(titleKey, out var definition))
        {
            throw new ArgumentException("The key names no template of the catalog of this version.", nameof(titleKey));
        }

        var message = definition.Render(NotificationChannel.Email, definition.NewValues().Url("enlace", LinkOf(webOrigin, notificationId)));
        return new OutgoingEmail(EmailOperationIds.Of(notificationId), to, message.Title, message.Body);
    }
}

/// <summary>
/// The id of the operation of the e-mail of a notification for the provider (ACS <c>Operation-Id</c>): a UUIDv5 of the id of the notification and the
/// channel, the same in every attempt of the delivery, so the record of the provider and <c>ProviderMessageId</c> name the same message. It is not a promise
/// that the provider discards a repeated one (<c>PA-021-21</c>): the job never repeats an attempt whose outcome is unknown.
/// </summary>
internal static class EmailOperationIds
{
    /// <summary>The namespace of these ids: fixed, so an id never changes between versions.</summary>
    public static readonly Guid Namespace = Guid.Parse("5d0f7a7e-7c4f-4d0b-9a59-2a4c2f0d8e11");

    /// <summary>The id of the operation of the e-mail of <paramref name="notificationId"/>.</summary>
    /// <param name="notificationId">The id of the notification.</param>
    public static Guid Of(Guid notificationId) =>
        NotificationIds.V5(Namespace, string.Create(CultureInfo.InvariantCulture, $"{notificationId:D}|{NotificationChannel.Email}"));
}
